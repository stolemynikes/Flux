using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Flux
{
    public class HwCard
    {
        public string Title, Glyph, Main;
        public List<KeyValuePair<string, string>> Rows = new List<KeyValuePair<string, string>>();
        public List<KeyValuePair<string, string>> Links = new List<KeyValuePair<string, string>>(); // button label, url ("bios:" = restart to firmware)
        public bool Wide;
        public HwCard Link(string label, string url) { Links.Add(new KeyValuePair<string, string>(label, url)); return this; }
        public HwCard Row(string k, string v) { if (!string.IsNullOrEmpty(v)) Rows.Add(new KeyValuePair<string, string>(k, v)); return this; }
    }

    public class HwReport
    {
        public List<HwCard> Cards = new List<HwCard>();
        public List<string> Notes = new List<string>();
        public string CpuName = "CPU", GpuName = "GPU", RamText = "RAM", OsText = "Windows";
        public long RamRunning, RamRated;
    }

    public static class Hardware
    {
        static IEnumerable<ManagementObject> Q(string wql, string scope)
        {
            var list = new List<ManagementObject>();
            try
            {
                using (var s = scope == null ? new ManagementObjectSearcher(wql) : new ManagementObjectSearcher(scope, wql))
                    foreach (ManagementObject o in s.Get()) list.Add(o);
            }
            catch { }
            return list;
        }
        static IEnumerable<ManagementObject> Q(string wql) { return Q(wql, null); }

        static string S(ManagementObject o, string p)
        {
            try { var v = o[p]; return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); }
            catch { return null; }
        }
        static long L(ManagementObject o, string p)
        {
            try { var v = o[p]; return v == null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }
        static string GB(double bytes) { return (bytes / 1073741824.0).ToString(bytes >= 10737418240.0 ? "0" : "0.#", CultureInfo.InvariantCulture) + " GB"; }

        static void Safe(Action a, HwReport r, string what)
        {
            try { a(); } catch (Exception ex) { r.Notes.Add(what + " could not be read: " + ex.Message); }
        }

        public static HwReport Scan()
        {
            var r = new HwReport();
            Safe(() => Cpu(r), r, "CPU");
            Safe(() => Gpu(r), r, "GPU");
            Safe(() => Ram(r), r, "Memory");
            Safe(() => Disks(r), r, "Storage");
            Safe(() => Board(r), r, "Motherboard");
            Safe(() => Os(r), r, "Windows");
            Safe(() => Display(r), r, "Display");
            Safe(() => Overclock(r), r, "Overclocking guide");
            return r;
        }

        static void Cpu(HwReport r)
        {
            foreach (var o in Q("SELECT Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,L2CacheSize,L3CacheSize,SocketDesignation,Manufacturer FROM Win32_Processor").Take(1))
            {
                r.CpuName = S(o, "Name");
                var c = new HwCard { Title = "Processor", Glyph = "\uE9D9", Main = r.CpuName };
                c.Row("Cores / Threads", L(o, "NumberOfCores") + " / " + L(o, "NumberOfLogicalProcessors"))
                 .Row("Base clock", (L(o, "MaxClockSpeed") / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " GHz")
                 .Row("L2 / L3 cache", (L(o, "L2CacheSize") / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB / " + (L(o, "L3CacheSize") / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB")
                 .Row("Socket", S(o, "SocketDesignation"));
                r.Cards.Add(c);
            }
        }

        static long VramFromRegistry(string name)
        {
            // Win32_VideoController.AdapterRAM is 32-bit and caps at 4 GB; the driver key has the real size
            using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = b.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            {
                if (k == null) return 0;
                foreach (var n in k.GetSubKeyNames())
                {
                    try
                    {
                        using (var a = k.OpenSubKey(n))
                        {
                            if (a == null || !string.Equals(a.GetValue("DriverDesc") as string, name, StringComparison.OrdinalIgnoreCase)) continue;
                            object q = a.GetValue("HardwareInformation.qwMemorySize");
                            if (q != null) return Convert.ToInt64(q);
                            object m = a.GetValue("HardwareInformation.MemorySize");
                            if (m is byte[] && ((byte[])m).Length >= 4) return BitConverter.ToUInt32((byte[])m, 0);
                            if (m != null) return Convert.ToInt64(m);
                        }
                    }
                    catch { }
                }
            }
            return 0;
        }

        static void Gpu(HwReport r)
        {
            bool first = true;
            foreach (var o in Q("SELECT Name,AdapterRAM,DriverVersion,DriverDate,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate,PNPDeviceID FROM Win32_VideoController"))
            {
                string name = S(o, "Name");
                string pnp = S(o, "PNPDeviceID") ?? "";
                if (name == null || pnp.StartsWith("ROOT", StringComparison.OrdinalIgnoreCase)) continue; // virtual/remote adapters
                long vram = VramFromRegistry(name);
                if (vram <= 0) vram = (uint)L(o, "AdapterRAM");
                string drv = S(o, "DriverVersion") ?? "";
                string shown = drv;
                if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string digits = drv.Replace(".", "");
                    if (digits.Length >= 5) { string t = digits.Substring(digits.Length - 5); shown = t.Substring(0, 3) + "." + t.Substring(3) + "  (" + drv + ")"; }
                }
                DateTime date = DateTime.MinValue;
                string ds = S(o, "DriverDate");
                if (ds != null && ds.Length >= 8) DateTime.TryParseExact(ds.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

                if (first) { r.GpuName = name; first = false; }
                var c = new HwCard { Title = "Graphics", Glyph = "\uE7F4", Main = name };
                c.Row("VRAM", vram > 0 ? GB(vram) : null)
                 .Row("Driver", shown)
                 .Row("Driver date", date == DateTime.MinValue ? null : date.ToString("yyyy-MM-dd"));
                string drvUrl = DriverUrl(name);
                if (drvUrl != null) c.Link("Get latest driver", drvUrl);
                if (L(o, "CurrentHorizontalResolution") > 0)
                    c.Row("Output", L(o, "CurrentHorizontalResolution") + " x " + L(o, "CurrentVerticalResolution") + " @ " + L(o, "CurrentRefreshRate") + " Hz");
                r.Cards.Add(c);
                if (date != DateTime.MinValue && (DateTime.Now - date).TotalDays > 180)
                    r.Notes.Add(name + " driver is from " + date.ToString("MMM yyyy", CultureInfo.InvariantCulture) + ". Update it for better game performance.");
            }
        }

        static readonly Dictionary<long, string> MemTypes = new Dictionary<long, string> { { 20, "DDR" }, { 21, "DDR2" }, { 24, "DDR3" }, { 26, "DDR4" }, { 34, "DDR5" }, { 35, "LPDDR5" } };

        static void Ram(HwReport r)
        {
            var sticks = Q("SELECT Capacity,Speed,ConfiguredClockSpeed,Manufacturer,PartNumber,SMBIOSMemoryType,DeviceLocator FROM Win32_PhysicalMemory").ToList();
            long total = sticks.Sum(s => L(s, "Capacity"));
            long speed = sticks.Count > 0 ? sticks.Max(s => L(s, "Speed")) : 0;
            long conf = sticks.Count > 0 ? sticks.Max(s => L(s, "ConfiguredClockSpeed")) : 0;
            string type = null;
            if (sticks.Count > 0) MemTypes.TryGetValue(L(sticks[0], "SMBIOSMemoryType"), out type);
            long slots = Q("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(a => L(a, "MemoryDevices"));
            r.RamText = GB(total) + (type != null ? " " + type : "") + (conf > 0 ? " @ " + conf + " MT/s" : "");
            var c = new HwCard { Title = "Memory", Glyph = "\uE964", Main = r.RamText };
            c.Row("Modules", sticks.Count + (slots > 0 ? " of " + slots + " slots" : ""))
             .Row("Rated / running", speed > 0 ? speed + " / " + conf + " MT/s" : null);
            int n = 0;
            long kit = 0;
            foreach (var s in sticks)
            {
                string maker = S(s, "Manufacturer"), part = S(s, "PartNumber") ?? "";
                if (maker == "Unknown") maker = null;
                c.Row("Stick " + (++n), GB(L(s, "Capacity")) + "  " + ((maker ?? "") + " " + part).Trim());
                // most kits encode their XMP speed in the part number, e.g. CMK32GX4M2Z3600C18 or F4-3600C16D
                var m = System.Text.RegularExpressions.Regex.Match(part, @"(\d{4})C\d{2}");
                long v;
                if (m.Success && long.TryParse(m.Groups[1].Value, out v) && v >= 2400 && v <= 9000) kit = Math.Max(kit, v);
            }
            r.Cards.Add(c);
            r.RamRunning = conf;
            r.RamRated = Math.Max(kit, speed);

            if (conf > 0 && kit > conf)
                r.Notes.Add("RAM runs at " + conf + " MT/s, but your kit is rated " + kit + " MT/s. Enable XMP/EXPO/DOCP in the BIOS for free FPS.");
            else if (conf > 0 && speed > conf)
                r.Notes.Add("RAM runs at " + conf + " MT/s but is rated " + speed + ". Enable XMP/EXPO/DOCP in the BIOS for free FPS.");
            else if (type == "DDR4" && conf > 0 && conf <= 2933)
                r.Notes.Add("RAM runs at " + conf + " MT/s. If your kit supports 3200+, enable XMP/DOCP in the BIOS. Gaming FPS scales with RAM speed.");
            if (sticks.Count == 1)
                r.Notes.Add("Only one RAM stick is installed (single channel). A second matching stick can add 10-30% FPS in CPU-bound games.");
        }

        static void Disks(HwReport r)
        {
            var c = new HwCard { Title = "Storage", Glyph = "\uEDA2" };
            var disks = Q("SELECT FriendlyName,MediaType,BusType,Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage").ToList();
            bool hdd = false;
            var names = new List<string>();
            foreach (var d in disks)
            {
                long bus = L(d, "BusType"), media = L(d, "MediaType");
                string kind = bus == 17 ? "NVMe SSD" : media == 4 ? "SATA SSD" : media == 3 ? "HDD" : bus == 7 ? "USB" : "Disk";
                if (media == 3) hdd = true;
                names.Add(kind);
                c.Row(S(d, "FriendlyName"), kind + "  " + GB(L(d, "Size")));
            }
            c.Main = disks.Count + (disks.Count == 1 ? " drive" : " drives") + (names.Count > 0 ? "  -  " + string.Join(", ", names.Distinct()) : "");
            foreach (var v in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
            {
                double free = v.TotalFreeSpace, size = v.TotalSize;
                c.Row("Volume " + v.Name.TrimEnd('\\'), GB(free) + " free of " + GB(size));
                if (v.Name.StartsWith(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) && free / size < 0.15)
                    r.Notes.Add("System drive " + v.Name + " is " + (int)(100 - free / size * 100) + "% full. Free space to avoid stutter from paging.");
            }
            if (hdd) r.Notes.Add("A hard disk (HDD) is installed. Keep games on an SSD/NVMe drive for faster loading and less stutter.");
            r.Cards.Add(c);
        }

        static void Board(HwReport r)
        {
            var c = new HwCard { Title = "Motherboard", Glyph = "\uE950" };
            foreach (var b in Q("SELECT Manufacturer,Product FROM Win32_BaseBoard").Take(1))
                c.Main = ((S(b, "Manufacturer") ?? "") + " " + (S(b, "Product") ?? "")).Trim();
            foreach (var b in Q("SELECT SMBIOSBIOSVersion,ReleaseDate,Manufacturer FROM Win32_BIOS").Take(1))
            {
                string d = S(b, "ReleaseDate");
                DateTime date = DateTime.MinValue;
                bool hasDate = d != null && d.Length >= 8 && DateTime.TryParseExact(d.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
                c.Row("BIOS", S(b, "SMBIOSBIOSVersion"))
                 .Row("BIOS date", hasDate ? date.ToString("yyyy-MM-dd") : null)
                 .Row("BIOS vendor", S(b, "Manufacturer"));
                if (hasDate && (DateTime.Now - date).TotalDays > 730)
                    r.Notes.Add("Your BIOS is from " + date.ToString("MMM yyyy", CultureInfo.InvariantCulture) + ". Newer versions often improve RAM stability, CPU boost and security. Check for an update.");
            }
            if (string.IsNullOrEmpty(c.Main)) c.Main = "Unknown";
            else c.Link("Find BIOS update", Search(c.Main + " BIOS download"));
            if (Has(r.CpuName, "AMD")) c.Link("Chipset driver", "https://www.amd.com/en/support/download/drivers.html");
            else if (Has(r.CpuName, "Intel")) c.Link("Chipset driver", "https://www.intel.com/content/www/us/en/support/detect.html");
            r.Cards.Add(c);
        }

        static void Os(HwReport r)
        {
            var c = new HwCard { Title = "Windows", Glyph = "\uE770" };
            string disp = null, ubr = null;
            using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                if (k != null) { disp = k.GetValue("DisplayVersion") as string; var u = k.GetValue("UBR"); ubr = u == null ? null : u.ToString(); }
            foreach (var o in Q("SELECT Caption,BuildNumber,OSArchitecture,LastBootUpTime FROM Win32_OperatingSystem").Take(1))
            {
                string cap = (S(o, "Caption") ?? "Windows").Replace("Microsoft ", "");
                r.OsText = cap + (disp != null ? " " + disp : "");
                c.Main = r.OsText;
                c.Row("Build", S(o, "BuildNumber") + (ubr != null ? "." + ubr : ""))
                 .Row("Architecture", S(o, "OSArchitecture"));
                try
                {
                    var up = DateTime.Now - ManagementDateTimeConverter.ToDateTime(S(o, "LastBootUpTime"));
                    c.Row("Uptime", (int)up.TotalDays + "d " + up.Hours + "h " + up.Minutes + "m");
                    if (up.TotalDays > 7) r.Notes.Add("PC has been running " + (int)up.TotalDays + " days without a restart. Restart before long gaming sessions.");
                }
                catch { }
            }
            c.Row("User", Environment.UserName);
            c.Link("Windows Update", "ms-settings:windowsupdate");
            r.Cards.Add(c);
        }

        // shortcut: a web search, not a vendor API; board vendors have no public "latest BIOS" API
        static string Search(string q) { return "https://www.google.com/search?q=" + Uri.EscapeDataString(q); }

        static bool Has(string s, string part) { return s != null && s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

        public static string DriverUrl(string gpu)
        {
            if (Has(gpu, "NVIDIA")) return "https://www.nvidia.com/en-us/geforce/drivers/";
            if (Has(gpu, "AMD") || Has(gpu, "Radeon")) return "https://www.amd.com/en/support/download/drivers.html";
            if (Has(gpu, "Intel")) return "https://www.intel.com/content/www/us/en/support/detect.html";
            return null;
        }

        /// <summary>Overclocking steps for this CPU, GPU and RAM. Advice only: Flux never changes clocks or voltages.</summary>
        public static List<KeyValuePair<string, string>> OcSteps(string cpu, string gpu, long ramRunning, long ramRated)
        {
            var s = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => s.Add(new KeyValuePair<string, string>(k, v));

            if (ramRunning > 0 && ramRated > ramRunning)
                add("1. RAM", "Biggest win. Your RAM runs at " + ramRunning + " MT/s but is rated " + ramRated + ". In the BIOS, enable XMP (Intel), EXPO or DOCP (AMD). Save and restart.");
            else if (ramRunning > 0)
                add("1. RAM", "Runs at its rated " + ramRunning + " MT/s. More speed needs manual timing tuning (experts only).");

            if (Has(cpu, "Ryzen") && Has(cpu, "X3D"))
                add("2. CPU", "X3D chips cannot be overclocked. If your board offers Curve Optimizer, set All Cores, Negative, 10 to 20 for lower temperatures and steadier boost.");
            else if (Has(cpu, "Ryzen"))
                add("2. CPU", "In the BIOS, enable Precision Boost Overdrive. Set Curve Optimizer to All Cores, Negative, 10 to 15. Test with OCCT or Cinebench. If it crashes, lower the value by 5.");
            else if (Has(cpu, "Intel") && System.Text.RegularExpressions.Regex.IsMatch(cpu, @"\d{3,5}K[FS]?\b"))
                add("2. CPU", "Unlocked K chip. In the BIOS, raise the P-core multiplier 1 to 2 steps. Keep voltage on Auto or Adaptive. Test with OCCT and keep temperatures under 90 \u00B0C.");
            else if (Has(cpu, "Intel"))
                add("2. CPU", "This CPU is locked and cannot be overclocked. Good cooling and the FPS tweaks help most here.");

            if (Has(gpu, "NVIDIA"))
                add("3. GPU", "Use MSI Afterburner. Easy: power limit to max, core +100 to +150 MHz, memory +500 MHz. Better: undervolt with the curve editor (Ctrl+F) for the same speed with less heat and noise.");
            else if (Has(gpu, "AMD") || Has(gpu, "Radeon"))
                add("3. GPU", "Open AMD Software > Performance > Tuning. Start with the Undervolt GPU preset, then raise the power limit.");
            else if (Has(gpu, "Intel"))
                add("3. GPU", "Open Intel Graphics Software > Performance. Raise the power limit and test in a game.");

            add("Safety", "Change one thing at a time and test before the next. Overclocking can cause crashes and may void your warranty. If the PC does not boot, clear CMOS (see your board manual).");
            return s;
        }

        static void Overclock(HwReport r)
        {
            var c = new HwCard { Title = "Overclocking guide", Glyph = "\uE945", Main = "Steps for your PC. Flux does not change clocks or voltages itself.", Wide = true };
            foreach (var kv in OcSteps(r.CpuName, r.GpuName, r.RamRunning, r.RamRated)) c.Row(kv.Key, kv.Value);
            c.Link("Restart to BIOS", "bios:");
            if (Has(r.GpuName, "NVIDIA")) c.Link("MSI Afterburner", "https://www.msi.com/Landing/afterburner/graphics-cards");
            c.Link("OCCT stability test", "https://www.ocbase.com/");
            r.Cards.Add(c);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);

        static void Display(HwReport r)
        {
            var c = new HwCard { Title = "Display", Glyph = "\uE7F8" };
            var screens = System.Windows.Forms.Screen.AllScreens;
            c.Main = screens.Length + (screens.Length == 1 ? " monitor" : " monitors");
            foreach (var s in screens)
            {
                var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (!EnumDisplaySettings(s.DeviceName, -1, ref dm)) continue; // ENUM_CURRENT_SETTINGS
                int cur = dm.dmDisplayFrequency, max = cur;
                var m = new DEVMODE(); m.dmSize = dm.dmSize;
                for (int i = 0; EnumDisplaySettings(s.DeviceName, i, ref m); i++)
                    if (m.dmPelsWidth == dm.dmPelsWidth && m.dmPelsHeight == dm.dmPelsHeight && m.dmDisplayFrequency > max) max = m.dmDisplayFrequency;
                string label = s.DeviceName.Replace(@"\\.\", "") + (s.Primary ? " (primary)" : "");
                c.Row(label, dm.dmPelsWidth + " x " + dm.dmPelsHeight + " @ " + cur + " Hz" + (max > cur ? "  (max " + max + ")" : ""));
                if (max > cur + 1)
                    r.Notes.Add(label + " runs at " + cur + " Hz but supports " + max + " Hz. Set it in Settings > Display > Advanced display.");
            }
            r.Cards.Add(c);
        }
    }

    /// <summary>Samples CPU, GPU and RAM load on a background thread.</summary>
    public class LiveMonitor
    {
        public event Action<double, double, double> Sample; // cpu %, gpu %, ram %
        volatile bool stop;

        [StructLayout(LayoutKind.Sequential)]
        class MEMSTAT
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMSTAT));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMSTAT m);

        public static double RamPercent()
        {
            var m = new MEMSTAT();
            return GlobalMemoryStatusEx(m) ? m.dwMemoryLoad : 0;
        }

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "LiveMonitor" };
            t.Start();
        }
        public void Stop() { stop = true; }

        void Loop()
        {
            PerformanceCounter cpu = null;
            try { cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total"); cpu.NextValue(); }
            catch { try { cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); cpu.NextValue(); } catch { cpu = null; } }
            var gpu = new List<PerformanceCounter>();
            int tick = 0;
            while (!stop)
            {
                if (tick % 6 == 0)
                {
                    // GPU engine instances come and go with processes; re-enumerate regularly
                    foreach (var g in gpu) g.Dispose();
                    gpu.Clear();
                    try
                    {
                        var cat = new PerformanceCounterCategory("GPU Engine");
                        foreach (var n in cat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D")))
                        {
                            var pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", n);
                            try { pc.NextValue(); gpu.Add(pc); } catch { pc.Dispose(); }
                        }
                    }
                    catch { }
                }
                Thread.Sleep(1500);
                double c = 0, g2 = 0;
                try { if (cpu != null) c = Math.Min(100, cpu.NextValue()); } catch { }
                foreach (var g in gpu) { try { g2 += g.NextValue(); } catch { } }
                var h = Sample;
                if (h != null) h(c, Math.Min(100, g2), RamPercent());
                tick++;
            }
        }
    }
}
