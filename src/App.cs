using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Flux
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Window w;
            using (var s = typeof(Program).Assembly.GetManifestResourceStream("MainWindow.xaml"))
                w = (Window)XamlReader.Load(s);
            string shot = null, page = "dash";
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "--shot" && i + 1 < args.Length) { shot = args[i + 1]; if (i + 2 < args.Length) page = args[i + 2]; }
            new Ui(w, shot, page);
            return app.Run(w);
        }
    }

    class Ui
    {
        readonly Window w;
        readonly bool admin, shot;
        readonly Dictionary<string, bool> applied = new Dictionary<string, bool>();
        readonly Dictionary<string, CheckBox> toggles = new Dictionary<string, CheckBox>();
        readonly LiveMonitor monitor = new LiveMonitor();
        HwReport hw;
        string cat = Catalog.FPS;
        bool busy, restoreDone;

        static readonly Dictionary<string, string> CatGlyph = new Dictionary<string, string>
        {
            { Catalog.FPS, "" }, { Catalog.SYS, "" }, { Catalog.NET, "" }, { Catalog.DEB, "" }
        };
        static readonly Dictionary<string, string> CatSub = new Dictionary<string, string>
        {
            { Catalog.FPS, "Higher, steadier frame rates and lower input delay." },
            { Catalog.SYS, "Registry and system settings that make Windows snappier." },
            { Catalog.NET, "Lower ping and fewer network stalls in online games." },
            { Catalog.DEB, "Stop telemetry, ads and background junk eating your resources." }
        };

        T F<T>(string name) where T : class { return (T)w.FindName(name); }
        Brush Res(string k) { return (Brush)w.FindResource(k); }
        static Brush Hex(string h) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; }

        public Ui(Window window, string shotPath, string shotPage)
        {
            w = window;
            shot = shotPath != null;
            admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            Directory.CreateDirectory(Engine.Dir);
            Engine.Log = Log;

            F<Button>("BtnMin").Click += delegate { w.WindowState = WindowState.Minimized; };
            F<Button>("BtnMax").Click += delegate { w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            F<Button>("BtnClose").Click += delegate { w.Close(); };
            w.StateChanged += delegate
            {
                F<Grid>("Root").Margin = new Thickness(w.WindowState == WindowState.Maximized ? 7 : 0);
                F<Button>("BtnMax").Content = w.WindowState == WindowState.Maximized ? "" : "";
            };
            w.Closed += delegate { monitor.Stop(); };

            F<RadioButton>("NavDash").Checked += delegate { Show("DashPage"); };
            F<RadioButton>("NavScan").Checked += delegate { Show("ScanPage"); };
            F<RadioButton>("NavFps").Checked += delegate { ShowCat(Catalog.FPS); };
            F<RadioButton>("NavSys").Checked += delegate { ShowCat(Catalog.SYS); };
            F<RadioButton>("NavNet").Checked += delegate { ShowCat(Catalog.NET); };
            F<RadioButton>("NavDeb").Checked += delegate { ShowCat(Catalog.DEB); };
            F<RadioButton>("NavBackup").Checked += delegate { Show("BackupPage"); };
            F<RadioButton>("NavSettings").Checked += delegate { Show("SettingsPage"); };

            F<Button>("BtnApplyAll").Click += delegate { ApplyRecommended(Catalog.All); };
            F<Button>("BtnCatApply").Click += delegate { ApplyRecommended(Catalog.All.Where(t => t.Category == cat)); };
            F<Button>("BtnCatRevert").Click += delegate { RevertMany(Catalog.All.Where(t => t.Category == cat), "all " + cat + " tweaks"); };
            F<Button>("BtnRevertAll").Click += delegate { RevertMany(Catalog.All, "every tweak"); };
            F<Button>("BtnRestoreDash").Click += delegate { RestorePointNow(); };
            F<Button>("BtnRestorePoint").Click += delegate { RestorePointNow(); };
            F<Button>("BtnOpenFolder").Click += delegate { Process.Start("explorer.exe", "\"" + Engine.Dir + "\""); };
            F<Button>("BtnRescan").Click += delegate { Scan(); };

            int h = DateTime.Now.Hour;
            F<TextBlock>("Greeting").Text = h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening";
            F<TextBlock>("FolderSub").Text = "Backups and the activity log are stored in " + Engine.Dir;
            F<TextBlock>("FooterRight").Text = "v" + Engine.Version + "  ·  " + Catalog.All.Count + " tweaks  ·  every change backed up";
            if (!admin)
            {
                F<Ellipse>("AdminDot").Fill = Hex("#FBBF24");
                F<TextBlock>("AdminText").Text = "Read-only mode";
                F<TextBlock>("AdminSub").Text = "Run as administrator to apply tweaks";
            }
            try { F<TextBox>("LogBox").Text = File.Exists(LogFile) ? string.Join(Environment.NewLine, File.ReadAllLines(LogFile).Reverse().Take(300).Reverse()) : ""; } catch { }

            string saved = null;
            try { if (File.Exists(ThemeFile)) saved = File.ReadAllText(ThemeFile).Trim(); } catch { }
            ApplyTheme(Themes.Any(t => t[0] == saved) ? saved : "Frost", false);
            BuildThemeSwatches();

            BuildTweakCards();
            ShowCat(Catalog.FPS);
            Show("DashPage");
            SetArc("ScoreArc", 168, 14, 0);

            monitor.Sample += (c, g, r) => w.Dispatcher.BeginInvoke(new Action(() =>
            {
                SetArc("CpuArc", 104, 9, c); F<TextBlock>("CpuText").Text = Math.Round(c) + "%";
                SetArc("GpuArc", 104, 9, g); F<TextBlock>("GpuText").Text = Math.Round(g) + "%";
                SetArc("RamArc", 104, 9, r); F<TextBlock>("RamText").Text = Math.Round(r) + "%";
            }));

            w.Loaded += async delegate
            {
                monitor.Start();
                var scan = Scan();
                await Refresh();
                if (!shot) { await CheckUpdate(); return; }
                await scan;
                var pages = new Dictionary<string, string> { { "dash", "NavDash" }, { "scan", "NavScan" }, { "scan2", "NavScan" }, { "fps", "NavFps" }, { "sys", "NavSys" }, { "net", "NavNet" }, { "deb", "NavDeb" }, { "backup", "NavBackup" }, { "settings", "NavSettings" } };
                string nav;
                F<RadioButton>(pages.TryGetValue(shotPage, out nav) ? nav : "NavDash").IsChecked = true;
                if (shotPage == "scan2") { w.UpdateLayout(); F<ScrollViewer>("ScanPage").ScrollToEnd(); } // lower half: board + overclocking guide
                await Task.Delay(3500); // let the live rings get a couple of samples
                Snap(shotPath);
                w.Close();
            };
        }

        // ---------- theme ----------
        // name, bg, blob1-3, accent gradient start/end, ring1-3
        static readonly string[][] Themes = {
            new[] { "Frost",   "#0B0E14", "#64748B", "#94A3B8", "#CBD5E1", "#E2E8F0", "#94A3B8", "#E2E8F0", "#CBD5E1", "#94A3B8" },
            new[] { "Aurora",  "#0C0A1F", "#7C5CFF", "#22D3EE", "#F472B6", "#A78BFA", "#7C5CFF", "#22D3EE", "#C4B5FD", "#F9A8D4" },
            new[] { "Ocean",   "#041322", "#0EA5E9", "#14B8A6", "#6366F1", "#38BDF8", "#0EA5E9", "#5EEAD4", "#7DD3FC", "#A5B4FC" },
            new[] { "Sunset",  "#1A0A10", "#F97316", "#EC4899", "#FACC15", "#FDBA74", "#F97316", "#FDBA74", "#F9A8D4", "#FDE68A" },
            new[] { "Emerald", "#03140E", "#10B981", "#84CC16", "#0891B2", "#6EE7B7", "#10B981", "#6EE7B7", "#BEF264", "#67E8F9" },
            new[] { "Crimson", "#12060A", "#E11D48", "#7C3AED", "#F43F5E", "#FB7185", "#E11D48", "#FDA4AF", "#C4B5FD", "#FECDD3" },
        };
        static string ThemeFile { get { return System.IO.Path.Combine(Engine.Dir, "theme.txt"); } }
        static Color C(string h) { return (Color)ColorConverter.ConvertFromString(h); }

        static Brush Grad(string a, string b) { var g = new LinearGradientBrush(C(a), C(b), new Point(0, 0), new Point(1, 1)); g.Freeze(); return g; }
        static Brush Glow(string h) { var c = C(h); var g = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B)); g.Freeze(); return g; }

        void ApplyTheme(string name, bool save)
        {
            var t = Themes.First(x => x[0] == name);
            w.Resources["Bg"] = Hex(t[1]);
            w.Resources["Accent"] = Hex(t[5]);
            w.Resources["AccentGrad"] = Grad(t[5], t[6]);
            for (int i = 0; i < 3; i++)
            {
                w.Resources["Ring" + (i + 1)] = Hex(t[7 + i]);
                F<Ellipse>("Blob" + (i + 1)).Fill = Glow(t[2 + i]);
            }
            if (save) try { File.WriteAllText(ThemeFile, name); } catch { }
        }

        void BuildThemeSwatches()
        {
            string current = null;
            try { if (File.Exists(ThemeFile)) current = File.ReadAllText(ThemeFile).Trim(); } catch { }
            if (!Themes.Any(x => x[0] == current)) current = "Frost";
            foreach (var t in Themes)
            {
                var name = t[0];
                var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
                foreach (var h in new[] { t[2], t[3], t[4] })
                    dots.Children.Add(new Ellipse { Width = 26, Height = 26, Fill = Grad(h, t[6]), Margin = new Thickness(0, 0, 8, 0) });
                var sp = new StackPanel();
                sp.Children.Add(dots);
                sp.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = Brushes.White });
                sp.Children.Add(new TextBlock { Text = name == "Frost" ? "Default" : " ", Foreground = Res("Dim"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0) });
                var rb = new RadioButton { Style = (Style)w.FindResource("Swatch"), GroupName = "theme", Content = sp, IsChecked = name == current };
                rb.Checked += delegate { ApplyTheme(name, true); };
                F<UniformGrid>("ThemeGrid").Children.Add(rb);
            }
        }

        // ---------- pages ----------
        void Show(string page)
        {
            foreach (var p in new[] { "DashPage", "ScanPage", "TweakPage", "BackupPage", "SettingsPage" })
            {
                var sv = F<ScrollViewer>(p);
                sv.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
                if (p == page) sv.ScrollToTop();
            }
        }

        void ShowCat(string c)
        {
            cat = c;
            F<TextBlock>("TweakTitle").Text = c;
            foreach (var card in F<Grid>("TweakGrid").Children.OfType<FrameworkElement>())
                card.Visibility = ((Tweak)card.Tag).Category == c ? Visibility.Visible : Visibility.Collapsed;
            LayoutTweaks();
            UpdateCounts();
            Show("TweakPage");
        }

        // ---------- tweak cards ----------
        void BuildTweakCards()
        {
            var grid = F<Grid>("TweakGrid");
            var impact = new Dictionary<Impact, string> { { Impact.High, "#FF7A1A" }, { Impact.Medium, "#FBBF24" }, { Impact.Low, "#34D399" } };
            foreach (var t in Catalog.All)
            {
                var tags = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                tags.Children.Add(Tag(t.Impact + " impact", impact[t.Impact]));
                if (t.Recommended) tags.Children.Add(Tag("Recommended", "#38BDF8"));
                if (t.Restart) tags.Children.Add(Tag("Restart", "#A78BFA"));
                if (t.Advanced) tags.Children.Add(Tag("Advanced", "#F87171"));
                if (t.Irreversible) tags.Children.Add(Tag("Permanent", "#F87171"));
                if (!t.Recommended && !t.Advanced && !t.Irreversible) tags.Children.Add(Tag("Optional", "#8B94A7"));

                var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
                text.Children.Add(new TextBlock { Text = t.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                text.Children.Add(tags);
                text.Children.Add(new TextBlock { Text = t.Desc, Foreground = Res("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), LineHeight = 19 });
                if (!string.IsNullOrEmpty(t.Note))
                {
                    var note = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                    var ic = new TextBlock { Text = "", FontFamily = (FontFamily)w.FindResource("Icons"), Foreground = Hex("#FBBF24"), Margin = new Thickness(0, 2, 8, 0) };
                    DockPanel.SetDock(ic, Dock.Left);
                    note.Children.Add(ic);
                    note.Children.Add(new TextBlock { Text = t.Note, Foreground = Hex("#E9C46A"), TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                    text.Children.Add(note);
                }

                var tg = new CheckBox { Style = (Style)w.FindResource("Toggle"), VerticalAlignment = VerticalAlignment.Top, Tag = t, IsEnabled = admin || shot };
                tg.Click += Toggle_Click;
                toggles[t.Id] = tg;

                var dock = new DockPanel();
                DockPanel.SetDock(tg, Dock.Right);
                dock.Children.Add(tg);
                dock.Children.Add(text);
                var card = new Border { Style = (Style)w.FindResource("CardBox"), Padding = new Thickness(20, 18, 20, 18), Margin = new Thickness(0, 0, 0, 16), Child = dock, Tag = t };
                grid.Children.Add(card);
            }
        }

        void LayoutTweaks()
        {
            var grid = F<Grid>("TweakGrid");
            grid.RowDefinitions.Clear();
            int i = 0;
            foreach (var card in grid.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible))
            {
                if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(card, i / 2);
                Grid.SetColumn(card, (i % 2) * 2);
                i++;
            }
        }

        Border Tag(string text, string color)
        {
            var c = (Color)ColorConverter.ConvertFromString(color);
            return new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B)),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 6, 4),
                Child = new TextBlock { Text = text, Foreground = new SolidColorBrush(c), FontSize = 11, FontWeight = FontWeights.SemiBold }
            };
        }

        void Toggle_Click(object sender, RoutedEventArgs e)
        {
            var tg = (CheckBox)sender;
            var t = (Tweak)tg.Tag;
            bool on = tg.IsChecked == true;
            tg.IsChecked = !on; // UI follows the real state after the operation
            if (!admin || busy) return;
            if (on && (t.Advanced || t.Irreversible) &&
                MessageBox.Show(w, t.Name + "\n\n" + t.Note + "\n\nApply this tweak?", "Flux", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            if (!on && t.Irreversible) { MessageBox.Show(w, Engine.Revert(t), "Flux", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            RunOps(new List<Tweak> { t }, on);
        }

        // ---------- operations ----------
        void ApplyRecommended(IEnumerable<Tweak> scope)
        {
            if (!admin || busy) return;
            var list = scope.Where(t => t.Recommended && !IsOn(t)).ToList();
            if (list.Count == 0) { Status("Everything recommended here is already applied.", "#34D399"); return; }
            if (MessageBox.Show(w, "Apply " + list.Count + " recommended tweaks?\n\nA system restore point is created first, and every value is backed up so you can revert at any time.",
                "Flux", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            RunOps(list, true);
        }

        void RevertMany(IEnumerable<Tweak> scope, string what)
        {
            if (!admin || busy) return;
            var list = scope.Where(t => Engine.HasBackup(t) && !t.Irreversible).Reverse().ToList();
            if (list.Count == 0) { Status("Nothing to revert.", "#34D399"); return; }
            if (MessageBox.Show(w, "Revert " + what + "? (" + list.Count + " tweaks with a backup)", "Flux", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            RunOps(list, false);
        }

        async void RunOps(List<Tweak> list, bool apply)
        {
            if (busy) return;
            busy = true;
            SetBusy(true);
            int ok = 0, fail = 0;
            try
            {
                if (apply && !restoreDone)
                {
                    Status("Creating a system restore point...", "#FBBF24");
                    string o = null;
                    bool made = await Task.Run(() => Engine.CreateRestorePoint(out o));
                    Log(made ? "Restore point created." : "Restore point failed (continuing, registry backup still active): " + o);
                    restoreDone = true;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    var t = list[i];
                    Status((apply ? "Applying " : "Reverting ") + t.Name + "  (" + (i + 1) + "/" + list.Count + ")", "#FBBF24");
                    string err = await Task.Run(() =>
                    {
                        try { if (apply) Engine.Apply(t); else { var m = Engine.Revert(t); if (m != null) return m; } return null; }
                        catch (Exception ex) { return ex.Message; }
                    });
                    if (err == null) { ok++; Log((apply ? "Applied: " : "Reverted: ") + t.Name); }
                    else { fail++; Log("FAILED " + t.Name + ": " + err); }
                }
            }
            catch (Exception ex) { fail++; Log("FAILED: " + ex.Message); }
            await Refresh();
            busy = false;
            SetBusy(false);
            Status((apply ? "Applied " : "Reverted ") + ok + " tweak" + (ok == 1 ? "" : "s") + (fail > 0 ? ", " + fail + " failed (see Backup & Restore log)" : "."), fail > 0 ? "#F87171" : "#34D399");
            if (ok > 0 && list.Any(t => t.Restart) &&
                MessageBox.Show(w, "Some changes take effect after a restart. Restart now?", "Flux", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { CreateNoWindow = true, UseShellExecute = false });
        }

        async void RestorePointNow()
        {
            if (!admin || busy) return;
            busy = true; SetBusy(true);
            Status("Creating a system restore point...", "#FBBF24");
            string o = null;
            bool made = await Task.Run(() => Engine.CreateRestorePoint(out o));
            if (made) restoreDone = true;
            Log(made ? "Restore point created." : "Restore point failed: " + o);
            Status(made ? "Restore point created." : "Restore point failed. Is System Protection turned on for C:?", made ? "#34D399" : "#F87171");
            busy = false; SetBusy(false);
        }

        void SetBusy(bool b)
        {
            foreach (var n in new[] { "BtnApplyAll", "BtnCatApply", "BtnCatRevert", "BtnRevertAll", "BtnRestoreDash", "BtnRestorePoint" })
                F<Button>(n).IsEnabled = !b && admin;
            foreach (var tg in toggles.Values) tg.IsEnabled = !b && (admin || shot);
        }

        bool IsOn(Tweak t) { bool v; return applied.TryGetValue(t.Id, out v) && v; }

        async Task Refresh()
        {
            var res = await Task.Run(() =>
            {
                var d = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
                Parallel.ForEach(Catalog.All, new ParallelOptions { MaxDegreeOfParallelism = 8 }, t => d[t.Id] = Engine.IsApplied(t));
                return d;
            });
            foreach (var kv in res) { applied[kv.Key] = kv.Value; toggles[kv.Key].IsChecked = kv.Value; }
            UpdateCounts();
        }

        void UpdateCounts()
        {
            var rec = Catalog.All.Where(t => t.Recommended).ToList();
            int done = rec.Count(IsOn);
            double pct = rec.Count == 0 ? 0 : 100.0 * done / rec.Count;
            SetArc("ScoreArc", 168, 14, pct);
            F<TextBlock>("ScoreText").Text = Math.Round(pct) + "%";
            F<TextBlock>("ScoreTitle").Text = pct >= 99.5 ? "Your PC is fully optimized" : pct >= 50 ? "Good progress, a few left" : "Your PC is not optimized yet";
            F<TextBlock>("ScoreSub").Text = done + " of " + rec.Count + " recommended tweaks applied  ·  " + Catalog.All.Count(IsOn) + " of " + Catalog.All.Count + " total";

            var inCat = Catalog.All.Where(t => t.Category == cat).ToList();
            F<TextBlock>("TweakSub").Text = CatSub[cat] + "  " + inCat.Count(IsOn) + " of " + inCat.Count + " applied.";
            F<TextBlock>("RevertSub").Text = "Restores every value Flux changed to what it was before. " + Catalog.All.Count(Engine.HasBackup) + " tweaks have a backup.";

            var tiles = F<UniformGrid>("CatTiles");
            tiles.Children.Clear();
            var navs = new Dictionary<string, string> { { Catalog.FPS, "NavFps" }, { Catalog.SYS, "NavSys" }, { Catalog.NET, "NavNet" }, { Catalog.DEB, "NavDeb" } };
            foreach (var c in Catalog.Categories)
            {
                var all = Catalog.All.Where(t => t.Category == c).ToList();
                int on = all.Count(IsOn);
                var bar = new Grid { Height = 6, Margin = new Thickness(0, 14, 0, 0) };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(on, 0.0001), GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(all.Count - on, 0.0001), GridUnitType.Star) });
                var track = new Border { Background = Res("Track"), CornerRadius = new CornerRadius(3) };
                Grid.SetColumnSpan(track, 2);
                bar.Children.Add(track);
                if (on > 0) { var fill = new Border { CornerRadius = new CornerRadius(3) }; fill.SetResourceReference(Border.BackgroundProperty, "AccentGrad"); bar.Children.Add(fill); }

                var head = new DockPanel();
                var count = new TextBlock { Text = on + "/" + all.Count, Foreground = Res("Dim"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(count, Dock.Right);
                head.Children.Add(count);
                var glyph = new TextBlock { Text = CatGlyph[c], FontFamily = (FontFamily)w.FindResource("Icons"), FontSize = 20 };
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                head.Children.Add(glyph);
                var sp = new StackPanel();
                sp.Children.Add(head);
                sp.Children.Add(new TextBlock { Text = c, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) });
                sp.Children.Add(bar);
                var tile = new Border { Style = (Style)w.FindResource("CardBox"), Padding = new Thickness(18), Margin = new Thickness(9, 0, 9, 0), Child = sp, Cursor = Cursors.Hand };
                string nav = navs[c];
                tile.MouseLeftButtonUp += delegate { F<RadioButton>(nav).IsChecked = true; };
                tiles.Children.Add(tile);
            }
        }

        // ---------- scanner ----------
        async Task Scan()
        {
            F<TextBlock>("ScanSub").Text = "Scanning your hardware...";
            F<Button>("BtnRescan").IsEnabled = false;
            hw = await Task.Run(() => Hardware.Scan());
            F<Button>("BtnRescan").IsEnabled = true;
            F<TextBlock>("ScanSub").Text = "Detected automatically  ·  scanned " + DateTime.Now.ToString("HH:mm");

            var grid = F<Grid>("HwGrid");
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            int col = 0;
            foreach (var hc in hw.Cards)
            {
                if (hc.Wide) col = 0; // wide cards start a fresh row and span both columns
                if (col == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var card = HwCardView(hc);
                Grid.SetRow(card, grid.RowDefinitions.Count - 1);
                Grid.SetColumn(card, col * 2);
                if (hc.Wide) Grid.SetColumnSpan(card, 3);
                grid.Children.Add(card);
                col = hc.Wide ? 0 : 1 - col;
            }

            Fill(F<StackPanel>("ScanInsights"), hw.Notes);
            F<Border>("ScanInsightsBox").Visibility = hw.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Fill(F<StackPanel>("InsightList"), hw.Notes.Count > 0 ? hw.Notes.Take(5).ToList() : new List<string> { "No hardware issues found. Nice." });

            var sum = F<StackPanel>("SummaryList");
            sum.Children.Clear();
            sum.Children.Add(KeyRow("CPU", hw.CpuName));
            sum.Children.Add(KeyRow("GPU", hw.GpuName));
            sum.Children.Add(KeyRow("Memory", hw.RamText));
            sum.Children.Add(KeyRow("Windows", hw.OsText));
        }

        Border HwCardView(HwCard c)
        {
            var sp = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var icon = new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(11), Background = Hex("#14FFFFFF"), Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock { Text = c.Glyph, FontFamily = (FontFamily)w.FindResource("Icons"), FontSize = 19, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock { Text = c.Title.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Dim") });
            titles.Children.Add(new TextBlock { Text = c.Main ?? "Unknown", FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            head.Children.Add(titles);
            sp.Children.Add(head);
            foreach (var kv in c.Rows) sp.Children.Add(KeyRow(kv.Key, kv.Value));
            if (c.Links.Count > 0)
            {
                var links = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
                foreach (var l in c.Links)
                {
                    string url = l.Value;
                    var b = new Button { Content = l.Key, Style = (Style)w.FindResource("Ghost"), Margin = new Thickness(0, 0, 10, 0), ToolTip = url == "bios:" ? "Restart straight into the BIOS / UEFI setup" : url };
                    b.Click += delegate { OpenLink(url); };
                    links.Children.Add(b);
                }
                sp.Children.Add(links);
            }
            return new Border { Style = (Style)w.FindResource("CardBox"), Margin = new Thickness(0, 0, 0, 18), Child = sp };
        }

        async Task CheckUpdate()
        {
            string tag = await Task.Run(() => Engine.LatestTag());
            if (!Engine.IsNewer(tag, Engine.Version)) return;
            // show the parsed number only, never raw text from the network
            F<TextBlock>("UpdateText").Text = "Flux " + System.Version.Parse(tag.Trim().TrimStart('v', 'V')) + " is available  ·  Download";
            var b = F<Button>("BtnUpdate");
            b.Visibility = Visibility.Visible;
            b.Click += delegate { OpenLink(Engine.ReleasesUrl); };
            Log("Update available: " + tag);
        }

        void OpenLink(string url)
        {
            if (url != "bios:") { try { Process.Start(url); } catch (Exception ex) { Status("Could not open link: " + ex.Message, "#F87171"); } return; }
            if (!admin) { MessageBox.Show(w, "Run Flux as administrator to restart into the BIOS.", "Flux", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (MessageBox.Show(w, "Restart now and open the BIOS / UEFI setup?\n\nSave your work first. Open apps close without asking.", "Flux",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Log("Restart to BIOS requested");
            try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /fw /t 0") { CreateNoWindow = true, UseShellExecute = false }); }
            catch (Exception ex) { Status("Restart to BIOS failed: " + ex.Message, "#F87171"); }
        }

        FrameworkElement KeyRow(string k, string v)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = k, Foreground = Res("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0), ToolTip = k });
            var val = new TextBlock { Text = v ?? "-", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Medium };
            Grid.SetColumn(val, 1);
            g.Children.Add(val);
            return g;
        }

        void Fill(StackPanel p, List<string> notes)
        {
            p.Children.Clear();
            foreach (var n in notes)
            {
                var d = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top };
                dot.SetResourceReference(Shape.FillProperty, "AccentGrad");
                DockPanel.SetDock(dot, Dock.Left);
                d.Children.Add(dot);
                d.Children.Add(new TextBlock { Text = n, TextWrapping = TextWrapping.Wrap, LineHeight = 19 });
                p.Children.Add(d);
            }
        }

        // ---------- helpers ----------
        void SetArc(string name, double size, double th, double pct)
        {
            var p = F<System.Windows.Shapes.Path>(name);
            pct = Math.Max(0, Math.Min(99.99, pct));
            if (pct < 0.5) { p.Data = null; return; }
            double r = (size - th) / 2, c = size / 2, a = pct / 100 * 2 * Math.PI;
            var fig = new PathFigure { StartPoint = new Point(c, c - r) };
            fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, pct > 50, SweepDirection.Clockwise, true));
            var g = new PathGeometry();
            g.Figures.Add(fig);
            p.Data = g;
        }

        void Status(string text, string color)
        {
            F<TextBlock>("StatusText").Text = text;
            F<Ellipse>("StatusDot").Fill = Hex(color);
        }

        static string LogFile { get { return System.IO.Path.Combine(Engine.Dir, "log.txt"); } }

        void Log(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg;
            try { File.AppendAllText(LogFile, line + Environment.NewLine); } catch { }
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                var box = F<TextBox>("LogBox");
                box.AppendText((box.Text.Length > 0 ? Environment.NewLine : "") + line);
                box.ScrollToEnd();
            }));
        }

        void Snap(string file)
        {
            var root = F<Grid>("Root");
            var dpi = VisualTreeHelper.GetDpi(root);
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);
        }
    }
}
