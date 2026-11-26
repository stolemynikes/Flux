using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Flux
{
    // Console check run by build.ps1: catalog sanity + registry backup/revert round trip on a throwaway HKCU key.
    public static class SelfTest
    {
        static int fails;
        static void Ok(bool cond, string what) { Console.WriteLine((cond ? "  ok   " : "  FAIL ") + what); if (!cond) fails++; }

        public static int Main()
        {
            Console.WriteLine("Catalog");
            var all = Catalog.All;
            Ok(all.Count >= 50, all.Count + " tweaks (>= 50)");
            Ok(all.Select(t => t.Id).Distinct().Count() == all.Count, "unique ids");
            foreach (var t in all)
            {
                if (t.Regs.Count == 0 && t.Dynamic == null && t.ApplyCmd == null) Ok(false, t.Id + " has no action");
                if (!t.Irreversible && t.Regs.Count == 0 && t.Dynamic == null && t.RevertCmd == null) Ok(false, t.Id + " cannot be reverted");
                if (!Catalog.Categories.Contains(t.Category)) Ok(false, t.Id + " bad category");
                try { t.Resolve(); } catch (Exception ex) { Ok(false, t.Id + " Resolve threw " + ex.Message); }
            }
            foreach (var c in Catalog.Categories) Console.WriteLine("       " + c + ": " + all.Count(t => t.Category == c));

            Console.WriteLine("Registry round trip");
            string tmp = Path.Combine(Path.GetTempPath(), "FluxSelfTest");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Engine.Dir = tmp;
            Engine.ResetState();
            const string Key = @"Software\FluxSelfTest";
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue("A", 5, RegistryValueKind.DWord);
                var t = new Tweak { Id = "selftest", Name = "Self test" }
                    .Dw(@"HKCU\" + Key, "A", 1, 0)
                    .Dw(@"HKCU\" + Key, "B", 0xFFFFFFFFL, null);
                Ok(!Engine.IsApplied(t), "not applied before");
                Engine.Apply(t);
                Ok(Engine.IsApplied(t), "applied after Apply");
                Ok(Engine.ReadInt(RegistryHive.CurrentUser, Key, "A") == 1, "A written");
                Ok(Engine.ReadInt(RegistryHive.CurrentUser, Key, "B") == 0xFFFFFFFFL, "0xFFFFFFFF survives");
                Engine.Apply(t); // second apply must keep the original backup (A=5)
                Engine.ResetState(); // force reload from disk
                Ok(Engine.HasBackup(t), "backup reloaded from disk");
                Ok(Engine.Revert(t) == null, "revert succeeds");
                Ok(Engine.ReadInt(RegistryHive.CurrentUser, Key, "A") == 5, "A restored to original 5");
                Ok(Engine.ReadInt(RegistryHive.CurrentUser, Key, "B") == -1, "B deleted (did not exist)");
                Ok(!Engine.HasBackup(t), "backup cleared");

                var t2 = new Tweak { Id = "selftest2", Name = "Self test 2" }.Dw(@"HKCU\" + Key, "C", 1, 7);
                using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue("C", 1, RegistryValueKind.DWord);
                Engine.Revert(t2);
                Ok(Engine.ReadInt(RegistryHive.CurrentUser, Key, "C") == 7, "revert without backup uses default");
            }
            catch (Exception ex) { Ok(false, "exception: " + ex); }
            finally { Registry.CurrentUser.DeleteSubKeyTree(Key, false); }

            Console.WriteLine("Update check");
            Ok(Engine.IsNewer("v1.2.0", "1.1.0"), "v1.2.0 newer than 1.1.0");
            Ok(Engine.IsNewer("v1.10.0", "1.9.0"), "v1.10.0 newer than 1.9.0 (numeric, not text)");
            Ok(!Engine.IsNewer("v1.1.0", "1.1.0"), "same version is not newer");
            Ok(!Engine.IsNewer("v1.0.1", "1.1.0"), "older is not newer");
            Ok(!Engine.IsNewer("<script>", "1.1.0") && !Engine.IsNewer(null, "1.1.0"), "bad or missing tag is ignored");

            Console.WriteLine("Overclocking guide");
            Func<string, string, long, long, string> oc = (c, g, run, rated) => string.Join(" | ", Hardware.OcSteps(c, g, run, rated).Select(kv => kv.Value));
            Ok(oc("AMD Ryzen 7 5800X 8-Core Processor", "NVIDIA GeForce RTX 5070", 2666, 3600).Contains("rated 3600"), "XMP step when RAM below rated");
            Ok(oc("AMD Ryzen 7 5800X 8-Core Processor", "NVIDIA", 3600, 3600).Contains("Precision Boost Overdrive"), "Ryzen gets PBO");
            Ok(oc("AMD Ryzen 7 5800X3D 8-Core Processor", "NVIDIA", 0, 0).Contains("cannot be overclocked"), "X3D is not overclocked");
            Ok(oc("13th Gen Intel(R) Core(TM) i7-13700K", "AMD Radeon RX 7800 XT", 0, 0).Contains("Unlocked K chip"), "Intel K detected");
            Ok(oc("13th Gen Intel(R) Core(TM) i5-13400F", "Intel Arc A770", 0, 0).Contains("locked"), "Intel non-K is locked");
            Ok(oc("Intel(R) Core(TM) Ultra 7 265KF", "x", 0, 0).Contains("Unlocked K chip"), "Core Ultra KF detected");

            Console.WriteLine("Hardware scan");
            var r = Hardware.Scan();
            Ok(r.Cards.Count >= 5, r.Cards.Count + " cards (>= 5)");
            foreach (var c in r.Cards)
            {
                Console.WriteLine("       [" + c.Title + "] " + c.Main);
                foreach (var kv in c.Rows) Console.WriteLine("           " + kv.Key + ": " + kv.Value);
            }
            foreach (var n in r.Notes) Console.WriteLine("       note: " + n);

            Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            return fails == 0 ? 0 : 1;
        }
    }
}
