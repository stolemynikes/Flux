using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Flux
{
    public enum Impact { Low, Medium, High }

    public class RegAction
    {
        public RegistryHive Hive;
        public string Path;
        public string Name;
        public RegistryValueKind Kind;
        public object Value;
        public object Default;        // written on revert when no backup exists; null = delete the value
        public bool OnlyIfKeyExists;  // services: never create a key for a service that is not installed
        public string Service;        // set for service Start values so the engine can stop/start it
    }

    public class Tweak
    {
        public string Id, Category, Name, Desc, Note;
        public Impact Impact;
        public bool Restart, Advanced, Irreversible, Recommended = true;
        public List<RegAction> Regs = new List<RegAction>();
        public Func<List<RegAction>> Dynamic;
        public string ApplyCmd, RevertCmd;
        public bool PowerShell;
        public Func<bool> Check;

        public Tweak Dw(string path, string name, long value, object def) { Regs.Add(Engine.MakeReg(path, name, RegistryValueKind.DWord, value, def)); return this; }
        public Tweak Sz(string path, string name, string value, string def) { Regs.Add(Engine.MakeReg(path, name, RegistryValueKind.String, value, def)); return this; }
        public Tweak Svc(string service, int start, int def)
        {
            var r = Engine.MakeReg(@"HKLM\SYSTEM\CurrentControlSet\Services\" + service, "Start", RegistryValueKind.DWord, start, def);
            r.OnlyIfKeyExists = true;
            r.Service = service;
            Regs.Add(r);
            return this;
        }
        public Tweak Cmd(string apply, string revert) { ApplyCmd = apply; RevertCmd = revert; return this; }
        public Tweak Ps(string apply, string revert) { Cmd(apply, revert); PowerShell = true; return this; }
        public Tweak Chk(Func<bool> f) { Check = f; return this; }
        public Tweak Dyn(Func<List<RegAction>> f) { Dynamic = f; return this; }
        public Tweak Boot() { Restart = true; return this; }
        public Tweak Opt(string note) { Recommended = false; Note = note; return this; }
        public Tweak Adv(string note) { Advanced = true; Recommended = false; Note = note; return this; }
        public Tweak Warn(string note) { Note = note; return this; }
        public Tweak Permanent(string note) { Irreversible = true; Recommended = false; Note = note; return this; }

        public List<RegAction> Resolve()
        {
            var list = new List<RegAction>(Regs);
            if (Dynamic != null) list.AddRange(Dynamic());
            return list.Where(r => !r.OnlyIfKeyExists || Engine.KeyExists(r.Hive, r.Path)).ToList();
        }
    }

    public static class Engine
    {
        public static string Dir = DataDir();

        public const string Version = "1.1.0";
        public const string ReleasesUrl = "https://github.com/stolemynikes/Flux/releases/latest";

        /// <summary>True when a release tag like "v1.2.0" is newer than this build. Bad tags are never newer.</summary>
        public static bool IsNewer(string tag, string current)
        {
            System.Version t, c;
            return tag != null && System.Version.TryParse(tag.Trim().TrimStart('v', 'V'), out t)
                && System.Version.TryParse(current, out c) && t > c;
        }

        /// <summary>Tag of the latest GitHub release, or null when offline or on any error. Sends no user data.</summary>
        public static string LatestTag()
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                using (var wc = new System.Net.WebClient())
                {
                    wc.Headers["User-Agent"] = "Flux-update-check"; // GitHub API rejects requests without one
                    wc.Headers["Accept"] = "application/vnd.github+json";
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                        wc.DownloadString("https://api.github.com/repos/stolemynikes/Flux/releases/latest"));
                    object tag;
                    return d != null && d.TryGetValue("tag_name", out tag) ? tag as string : null;
                }
            }
            catch { return null; }
        }
        static string DataDir()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string dir = System.IO.Path.Combine(root, "Flux"), old = System.IO.Path.Combine(root, "FrameForge");
            // The app was called FrameForge before; move its data so old backups can still be reverted.
            try { if (System.IO.Directory.Exists(old) && !System.IO.Directory.Exists(dir)) System.IO.Directory.Move(old, dir); } catch { }
            return dir;
        }
        public static Action<string> Log = delegate { };
        static readonly object Gate = new object();
        static State state;

        public class Saved
        {
            public string Hive { get; set; }
            public string Path { get; set; }
            public string Name { get; set; }
            public bool Existed { get; set; }
            public string Kind { get; set; }
            public string Value { get; set; }
        }

        public class State
        {
            public Dictionary<string, List<Saved>> Backups { get; set; }
            public List<string> Cmds { get; set; }
        }

        public static string BackupFile { get { return System.IO.Path.Combine(Dir, "backup.json"); } }

        public static void ResetState() { lock (Gate) state = null; }

        static State St
        {
            get
            {
                if (state != null) return state;
                if (File.Exists(BackupFile))
                {
                    try { state = new JavaScriptSerializer().Deserialize<State>(File.ReadAllText(BackupFile)); }
                    catch (Exception ex)
                    {
                        // keep the unreadable file instead of overwriting the user's only backup
                        File.Copy(BackupFile, BackupFile + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bad", true);
                        Log("Backup file was unreadable and has been set aside: " + ex.Message);
                    }
                }
                if (state == null) state = new State();
                if (state.Backups == null) state.Backups = new Dictionary<string, List<Saved>>();
                if (state.Cmds == null) state.Cmds = new List<string>();
                return state;
            }
        }

        static void Save()
        {
            Directory.CreateDirectory(Dir);
            string tmp = BackupFile + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(St), Encoding.UTF8);
            if (File.Exists(BackupFile)) File.Replace(tmp, BackupFile, null);
            else File.Move(tmp, BackupFile);
        }

        public static RegAction MakeReg(string full, string name, RegistryValueKind kind, object value, object def)
        {
            int i = full.IndexOf('\\');
            string h = full.Substring(0, i);
            RegistryHive hive;
            if (h == "HKLM") hive = RegistryHive.LocalMachine;
            else if (h == "HKCU") hive = RegistryHive.CurrentUser;
            else throw new ArgumentException("Unknown hive " + h);
            return new RegAction { Hive = hive, Path = full.Substring(i + 1), Name = name, Kind = kind, Value = value, Default = def };
        }

        static RegistryKey Base(RegistryHive h) { return RegistryKey.OpenBaseKey(h, RegistryView.Registry64); }

        public static bool KeyExists(RegistryHive h, string path)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
                return k != null;
        }

        static object ReadVal(RegistryHive h, string path, string name, out RegistryValueKind kind)
        {
            kind = RegistryValueKind.Unknown;
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
            {
                if (k == null) return null;
                object v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v != null) kind = k.GetValueKind(name);
                return v;
            }
        }

        public static long ReadInt(RegistryHive h, string path, string name)
        {
            RegistryValueKind k;
            object v = ReadVal(h, path, name, out k);
            if (v is int) return (uint)(int)v;
            if (v is long) return (long)v;
            return -1;
        }

        public static string ReadStr(RegistryHive h, string path, string name)
        {
            RegistryValueKind k;
            object v = ReadVal(h, path, name, out k);
            return v as string;
        }

        static object Norm(RegistryValueKind k, object v)
        {
            unchecked
            {
                switch (k)
                {
                    case RegistryValueKind.DWord: return (int)(uint)(Convert.ToInt64(v) & 0xFFFFFFFFL);
                    case RegistryValueKind.QWord: return Convert.ToInt64(v);
                    case RegistryValueKind.String:
                    case RegistryValueKind.ExpandString: return Convert.ToString(v, CultureInfo.InvariantCulture);
                    default: return v;
                }
            }
        }

        static string Ser(RegistryValueKind k, object v)
        {
            if (v is byte[]) return Convert.ToBase64String((byte[])v);
            if (v is string[]) return string.Join("\0", (string[])v);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static object Deser(RegistryValueKind k, string s)
        {
            switch (k)
            {
                case RegistryValueKind.DWord: return int.Parse(s, CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord: return long.Parse(s, CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary: return Convert.FromBase64String(s);
                case RegistryValueKind.MultiString: return s.Split('\0');
                default: return s;
            }
        }

        static void Write(RegistryHive h, string path, string name, RegistryValueKind kind, object value)
        {
            using (var b = Base(h))
            using (var k = b.CreateSubKey(path))
                k.SetValue(name, Norm(kind, value), kind);
        }

        static void Delete(RegistryHive h, string path, string name)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path, true))
                if (k != null) k.DeleteValue(name, false);
        }

        static bool Matches(RegAction r)
        {
            RegistryValueKind k;
            object v = ReadVal(r.Hive, r.Path, r.Name, out k);
            if (v == null) return false;
            try { return Equals(Norm(r.Kind, v), Norm(r.Kind, r.Value)); }
            catch { return false; }
        }

        public static bool IsApplied(Tweak t)
        {
            try
            {
                if (t.Check != null) return t.Check();
                var regs = t.Resolve();
                if (regs.Count > 0) return regs.All(Matches);
                lock (Gate) return St.Cmds.Contains(t.Id);
            }
            catch { return false; }
        }

        public static bool HasBackup(Tweak t)
        {
            lock (Gate) return St.Backups.ContainsKey(t.Id) || St.Cmds.Contains(t.Id);
        }

        public static void Apply(Tweak t)
        {
            lock (Gate)
            {
                var regs = t.Resolve();
                if (regs.Count > 0)
                {
                    // back up original values first; never overwrite an earlier backup of the same value
                    List<Saved> saved;
                    if (!St.Backups.TryGetValue(t.Id, out saved)) saved = new List<Saved>();
                    bool added = false;
                    foreach (var r in regs)
                    {
                        string hv = r.Hive.ToString();
                        if (saved.Any(s => s.Hive == hv && s.Path == r.Path && s.Name == r.Name)) continue;
                        RegistryValueKind k;
                        object v = ReadVal(r.Hive, r.Path, r.Name, out k);
                        saved.Add(new Saved { Hive = hv, Path = r.Path, Name = r.Name, Existed = v != null, Kind = k.ToString(), Value = v == null ? null : Ser(k, v) });
                        added = true;
                    }
                    St.Backups[t.Id] = saved;
                    if (added) Save();
                }
                foreach (var r in regs)
                {
                    Write(r.Hive, r.Path, r.Name, r.Kind, r.Value);
                    if (r.Service != null && Convert.ToInt64(r.Value) == 4) Run("sc.exe stop " + r.Service, false);
                }
                if (t.ApplyCmd != null)
                {
                    string o = Run(t.ApplyCmd, t.PowerShell);
                    if (o.Length > 0) Log(o);
                    if (!St.Cmds.Contains(t.Id)) St.Cmds.Add(t.Id);
                    Save();
                }
            }
        }

        public static string Revert(Tweak t)
        {
            lock (Gate)
            {
                if (t.Irreversible) return t.Name + " cannot be undone automatically. Reinstall the apps from the Microsoft Store if needed.";
                List<Saved> saved;
                var services = new List<string>();
                if (St.Backups.TryGetValue(t.Id, out saved))
                {
                    foreach (var s in saved)
                    {
                        var h = (RegistryHive)Enum.Parse(typeof(RegistryHive), s.Hive);
                        if (s.Existed)
                        {
                            var k = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), s.Kind);
                            Write(h, s.Path, s.Name, k, Deser(k, s.Value));
                        }
                        else Delete(h, s.Path, s.Name);
                    }
                    St.Backups.Remove(t.Id);
                }
                else
                {
                    foreach (var r in t.Resolve())
                    {
                        if (r.Default != null) Write(r.Hive, r.Path, r.Name, r.Kind, r.Default);
                        else Delete(r.Hive, r.Path, r.Name);
                    }
                }
                foreach (var r in t.Regs.Where(x => x.Service != null))
                    if (ReadInt(r.Hive, r.Path, "Start") == 2) Run("sc.exe start " + r.Service, false);
                if (t.RevertCmd != null)
                {
                    string o = Run(t.RevertCmd, t.PowerShell);
                    if (o.Length > 0) Log(o);
                }
                St.Cmds.Remove(t.Id);
                Save();
                return null;
            }
        }

        public static string Run(string cmd, bool ps)
        {
            var psi = ps
                ? new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(cmd)))
                : new ProcessStartInfo("cmd.exe", "/c " + cmd);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync();
                var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } }
                return (o.Result + e.Result).Trim();
            }
        }

        public static bool CreateRestorePoint(out string output)
        {
            // Windows allows one restore point per 24 h unless this is 0
            Write(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", RegistryValueKind.DWord, 0);
            output = Run("try { Enable-ComputerRestore -Drive \"$env:SystemDrive\\\" -ErrorAction Stop } catch {}; " +
                         "Checkpoint-Computer -Description 'Flux' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop; 'RESTORE_OK'", true);
            return output.EndsWith("RESTORE_OK");
        }
    }
}
