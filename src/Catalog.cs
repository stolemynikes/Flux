using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Flux
{
    public static class Catalog
    {
        public const string FPS = "FPS & Latency", SYS = "System & Registry", NET = "Network", DEB = "Debloat & Privacy";
        public static readonly string[] Categories = { FPS, SYS, NET, DEB };

        const string PlanGuid = "f2a3e5d1-7c4b-4e8a-9b1f-0c5e2d7a6b31";
        const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        const string MM = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string CDM = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string GCS = @"HKCU\System\GameConfigStore";
        const string ADV = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string USB = "2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

        static readonly string[] Tasks =
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
        };

        static readonly string[] Bloat =
        {
            "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp", "Microsoft.Getstarted",
            "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People", "Microsoft.PowerAutomateDesktop",
            "Microsoft.Todos", "Microsoft.WindowsFeedbackHub", "Clipchamp.Clipchamp", "Microsoft.MicrosoftOfficeHub",
            "Microsoft.549981C3F5F10", "Microsoft.WindowsMaps",
        };

        public static readonly List<Tweak> All = Build();

        static List<Tweak> list;
        static Tweak T(string cat, string id, string name, Impact imp, string desc)
        {
            var t = new Tweak { Category = cat, Id = id, Name = name, Impact = imp, Desc = desc };
            list.Add(t);
            return t;
        }

        static string Tasks_(string verb) { return string.Join(" & ", Tasks.Select(x => "schtasks /Change /TN \"" + x + "\" /" + verb)); }
        static string BloatFilter() { return "@(" + string.Join(",", Bloat.Select(b => "'" + b + "'")) + ")"; }

        static List<Tweak> Build()
        {
            list = new List<Tweak>();

            // ---------------- FPS & Latency ----------------
            T(FPS, "ultimate-plan", "Ultimate Performance power plan", Impact.High,
                "Adds and activates a high-performance plan that keeps CPU cores out of deep idle states for faster frame delivery.")
                .Cmd("powercfg /duplicatescheme " + Ultimate + " " + PlanGuid + " & powercfg /changename " + PlanGuid + " \"Flux Ultimate\" & powercfg /setactive " + PlanGuid,
                     "powercfg /setactive " + Balanced)
                .Chk(() => Engine.Run("powercfg /getactivescheme", false).IndexOf(PlanGuid, StringComparison.OrdinalIgnoreCase) >= 0)
                .Warn("Laptops: uses more battery. Revert switches back to Balanced.");
            T(FPS, "game-dvr", "Disable Game DVR background recording", Impact.High,
                "Stops Xbox background capture, which records gameplay in the background and costs FPS.")
                .Dw(GCS, "GameDVR_Enabled", 0, 1)
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0, null);
            T(FPS, "game-mode", "Enable Game Mode", Impact.Medium,
                "Lets Windows prioritise the game and pause Windows Update installs while you play.")
                .Dw(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, null)
                .Dw(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", 1, null);
            T(FPS, "hags", "Hardware-accelerated GPU scheduling", Impact.Medium,
                "Lets the GPU manage its own memory queue. Lowers latency on GTX 10-series / RX 5000 and newer.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, 1).Boot();
            T(FPS, "fso", "Disable fullscreen optimizations", Impact.Medium,
                "Forces true exclusive fullscreen for older DirectX 9/11 games. Can cut input lag in those titles.")
                .Dw(GCS, "GameDVR_FSEBehaviorMode", 2, 0).Dw(GCS, "GameDVR_HonorUserFSEBehaviorMode", 1, 0)
                .Dw(GCS, "GameDVR_FSEBehavior", 2, null).Dw(GCS, "GameDVR_DXGIHonorFSEWindowsCompatible", 1, 0)
                .Opt("Can make alt-tab slower. Modern DX12 games do not need it.");
            T(FPS, "game-bar", "Disable Game Bar overlay", Impact.Low,
                "Turns off the Win+G overlay and its startup tips so it does not hook into games.")
                .Dw(@"HKCU\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, 1)
                .Dw(@"HKCU\Software\Microsoft\GameBar", "ShowStartupPanel", 0, 1);
            T(FPS, "sys-responsiveness", "Reserve less CPU for background tasks", Impact.Medium,
                "Lowers the multimedia scheduler's background reservation from 20% to 10%.")
                .Dw(MM, "SystemResponsiveness", 10, 20);
            T(FPS, "games-priority", "Raise game scheduling priority", Impact.High,
                "Gives the multimedia 'Games' task high CPU, GPU and I/O priority.")
                .Dw(MM + @"\Tasks\Games", "GPU Priority", 8, 8).Dw(MM + @"\Tasks\Games", "Priority", 6, 2)
                .Sz(MM + @"\Tasks\Games", "Scheduling Category", "High", "Medium")
                .Sz(MM + @"\Tasks\Games", "SFIO Priority", "High", "Normal");
            T(FPS, "priority-sep", "Foreground priority boost", Impact.Medium,
                "Short, variable quantum with a 3x boost for the focused window (Win32PrioritySeparation 0x26).")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26, 2);
            T(FPS, "mouse-accel", "Disable mouse acceleration", Impact.Medium,
                "Turns off 'Enhance pointer precision' for 1:1 raw aim.")
                .Sz(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0", "1")
                .Sz(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0", "6")
                .Sz(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0", "10");
            T(FPS, "keyboard", "Fastest keyboard repeat", Impact.Low,
                "Shortest repeat delay and fastest repeat rate.")
                .Sz(@"HKCU\Control Panel\Keyboard", "KeyboardDelay", "0", "1")
                .Sz(@"HKCU\Control Panel\Keyboard", "KeyboardSpeed", "31", "31");
            T(FPS, "sticky-keys", "Disable Sticky/Toggle/Filter Keys shortcuts", Impact.Low,
                "Stops the Shift x5 popup from kicking you out of a game.")
                .Sz(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "506", "510")
                .Sz(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62")
                .Sz(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126");
            T(FPS, "power-throttling", "Disable power throttling", Impact.Medium,
                "Stops Windows from parking background game threads on efficiency mode.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, null).Boot();
            T(FPS, "timer-res", "Global timer resolution", Impact.Medium,
                "Lets a game's high timer resolution request apply system-wide again (Windows 11 behaviour change). Smoother frame pacing.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, null).Boot();
            T(FPS, "dynamic-tick", "Disable dynamic tick", Impact.Low,
                "Keeps the system timer ticking at a fixed rate for steadier latency.")
                .Cmd("bcdedit /set disabledynamictick yes", "bcdedit /deletevalue disabledynamictick")
                .Chk(() => Regex.IsMatch(Engine.Run("bcdedit /enum {current}", false), @"disabledynamictick\s+Yes", RegexOptions.IgnoreCase))
                .Boot().Adv("Edits boot config. If BitLocker is on, have your recovery key ready.");
            T(FPS, "gpu-msi", "GPU message-signaled interrupts", Impact.Medium,
                "Switches the graphics card to MSI interrupt mode for lower interrupt latency.")
                .Dyn(GpuMsi).Boot();
            T(FPS, "usb-suspend", "Disable USB selective suspend", Impact.Low,
                "Stops Windows from putting your mouse/keyboard USB ports to sleep, removing wake-up lag.")
                .Cmd("powercfg /setacvalueindex SCHEME_CURRENT " + USB + " 0 & powercfg /setactive SCHEME_CURRENT",
                     "powercfg /setacvalueindex SCHEME_CURRENT " + USB + " 1 & powercfg /setactive SCHEME_CURRENT")
                .Chk(() =>
                {
                    var m = Regex.Match(Engine.Run("powercfg /query SCHEME_CURRENT " + USB, false), @"AC Power Setting Index:\s*0x([0-9a-fA-F]+)");
                    return m.Success && Convert.ToInt32(m.Groups[1].Value, 16) == 0;
                });
            T(FPS, "vbs", "Disable VBS / Memory integrity", Impact.High,
                "Turns off virtualization-based security, which can cost 5-15% FPS in some games.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0, null)
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0, null)
                .Boot().Adv("Lowers protection against kernel malware. Some anti-cheats (e.g. Valorant on Win11) may require it.");
            T(FPS, "mpo", "Disable multiplane overlay (MPO)", Impact.Low,
                "Fixes flicker and stutter on some NVIDIA/AMD setups with multiple monitors.")
                .Dw(@"HKLM\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null)
                .Opt("Only helps if you see flicker or stutter in borderless games.");
            T(FPS, "windowed-opt", "Optimizations for windowed games", Impact.Medium,
                "Uses the flip presentation model for borderless/windowed DX10/11 games: lower latency, VRR support.")
                .Dyn(WindowedOpt);

            // ---------------- System & Registry ----------------
            const string MEM = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            T(SYS, "paging-exec", "Keep kernel in RAM", Impact.Low,
                "Stops Windows paging kernel and driver code to disk.")
                .Dw(MEM, "DisablePagingExecutive", 1, 0).Boot();
            T(SYS, "mem-compression", "Disable memory compression", Impact.Medium,
                "Saves CPU time spent compressing RAM pages.")
                .Ps("Disable-MMAgent -MemoryCompression", "Enable-MMAgent -MemoryCompression")
                .Chk(() => Engine.Run("(Get-MMAgent).MemoryCompression", true).Trim() == "False")
                .Boot().Opt("Only with 16 GB RAM or more. With less RAM it can increase stutter.");
            T(SYS, "last-access", "Disable NTFS last-access timestamps", Impact.Low,
                "Stops a disk write every time a file is read.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", 0x80000001L, 0x80000002L);
            T(SYS, "8dot3", "Disable 8.3 short filenames", Impact.Low,
                "Stops NTFS creating legacy DOS names for every new file.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 1, 2);
            T(SYS, "menu-delay", "Instant menus", Impact.Low,
                "Removes the 400 ms delay before menus open.")
                .Sz(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0", "400");
            T(SYS, "startup-delay", "Remove startup app delay", Impact.Low,
                "Starts your startup apps immediately after sign-in.")
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null)
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", 0, null);
            T(SYS, "shutdown-fast", "Faster shutdown", Impact.Low,
                "Waits 2 s instead of 5 s for hung apps and services on shutdown.")
                .Sz(@"HKLM\SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "2000", "5000")
                .Sz(@"HKCU\Control Panel\Desktop", "HungAppTimeout", "2000", null)
                .Sz(@"HKCU\Control Panel\Desktop", "WaitToKillAppTimeout", "2000", null);
            T(SYS, "transparency", "Disable transparency effects", Impact.Low,
                "Removes acrylic blur from taskbar and menus to save GPU time.")
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1)
                .Opt("Visual only. Small gain on low-end GPUs.");
            T(SYS, "animations", "Disable window animations", Impact.Low,
                "Turns off minimise/maximise, taskbar and Aero Peek animations for a snappier desktop.")
                .Sz(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1")
                .Dw(ADV, "TaskbarAnimations", 0, 1)
                .Dw(@"HKCU\Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, 1);
            T(SYS, "fast-startup", "Disable Fast Startup", Impact.Low,
                "Makes shutdown a full shutdown so drivers and RAM start clean.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1);
            T(SYS, "hibernate", "Disable hibernation", Impact.Low,
                "Deletes hiberfil.sys and frees several GB on your C: drive.")
                .Cmd("powercfg /h off", "powercfg /h on")
                .Chk(() => Engine.ReadInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") == 0)
                .Warn("Laptops lose the Hibernate option.");
            T(SYS, "search-index", "Disable Windows Search indexing", Impact.Medium,
                "Stops the indexer from scanning disks in the background.")
                .Svc("WSearch", 4, 2).Opt("Start-menu and Explorer file search get slower.");
            T(SYS, "wer", "Disable Windows Error Reporting", Impact.Low,
                "Stops crash dumps from being collected and uploaded in the background.")
                .Dw(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, null);
            T(SYS, "remote-assist", "Disable Remote Assistance", Impact.Low,
                "Closes an unused remote-help feature.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0, 1);
            T(SYS, "folder-type", "Stop Explorer folder-type sniffing", Impact.Low,
                "Explorer stops scanning folder contents to guess a layout. Big folders open faster.")
                .Sz(@"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell", "FolderType", "NotSpecified", null);

            // ---------------- Network ----------------
            T(NET, "nagle", "Disable Nagle's algorithm", Impact.High,
                "Sends small game packets immediately instead of batching them. Lower ping jitter in TCP games.")
                .Dyn(Nagle);
            T(NET, "net-throttling", "Disable network throttling", Impact.Medium,
                "Removes the packet-rate cap Windows applies while multimedia is playing.")
                .Dw(MM, "NetworkThrottlingIndex", 0xFFFFFFFFL, 10);
            T(NET, "nic-power", "Disable network adapter power saving", Impact.Medium,
                "Stops Windows from turning off the network card to save power.")
                .Dyn(NicPower).Boot();
            T(NET, "dns-priority", "Faster name resolution order", Impact.Low,
                "Checks local cache and hosts file before DNS and NetBIOS.")
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\ServiceProvider", "LocalPriority", 4, 499)
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\ServiceProvider", "HostsPriority", 5, 500)
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\ServiceProvider", "DnsPriority", 6, 2000)
                .Dw(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\ServiceProvider", "NetbtPriority", 7, 2001)
                .Boot();
            T(NET, "qos-reserve", "Remove QoS bandwidth reserve", Impact.Low,
                "Sets the reservable bandwidth limit for QoS packets to 0%.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", 0, null);
            T(NET, "delivery-opt", "Disable peer-to-peer update sharing", Impact.Medium,
                "Stops Windows uploading updates to other PCs over your connection.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null);

            // ---------------- Debloat & Privacy ----------------
            T(DEB, "telemetry", "Disable telemetry", Impact.Medium,
                "Sets diagnostic data to minimum and disables the telemetry services.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null)
                .Dw(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0, null)
                .Svc("DiagTrack", 4, 2).Svc("dmwappushservice", 4, 3);
            T(DEB, "telemetry-tasks", "Disable telemetry scheduled tasks", Impact.Medium,
                "Turns off 8 data-collection tasks (compatibility appraiser, CEIP, disk diagnostics, feedback).")
                .Cmd(Tasks_("Disable"), Tasks_("Enable"));
            T(DEB, "ad-id", "Disable advertising ID", Impact.Low,
                "Stops apps from tracking you with a per-user ad ID.")
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1, null);
            T(DEB, "tailored", "Disable tailored experiences", Impact.Low,
                "Stops Microsoft using diagnostic data for personalised tips and ads.")
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1);
            T(DEB, "tips", "Disable tips and suggestions", Impact.Low,
                "Removes 'Get even more out of Windows' and Settings/Start suggestions.")
                .Dw(CDM, "SubscribedContent-338389Enabled", 0, 1).Dw(CDM, "SubscribedContent-310093Enabled", 0, 1)
                .Dw(CDM, "SubscribedContent-353698Enabled", 0, 1).Dw(CDM, "SoftLandingEnabled", 0, 1)
                .Dw(CDM, "SystemPaneSuggestionsEnabled", 0, 1)
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, null);
            T(DEB, "silent-apps", "Block automatic app installs", Impact.Medium,
                "Stops Windows silently installing sponsored apps (Candy Crush etc).")
                .Dw(CDM, "SilentInstalledAppsEnabled", 0, 1).Dw(CDM, "PreInstalledAppsEnabled", 0, 1)
                .Dw(CDM, "OemPreInstalledAppsEnabled", 0, 1)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1, null);
            T(DEB, "lockscreen-ads", "Disable lock-screen ads", Impact.Low,
                "Removes 'fun facts' and promotions from the lock screen.")
                .Dw(CDM, "RotatingLockScreenEnabled", 0, 1).Dw(CDM, "RotatingLockScreenOverlayEnabled", 0, 1)
                .Dw(CDM, "SubscribedContent-338387Enabled", 0, 1);
            T(DEB, "bing-search", "Disable Bing web results in Start", Impact.Medium,
                "Start-menu search stays local and stops sending keystrokes to Bing.")
                .Dw(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null);
            T(DEB, "copilot", "Disable Copilot", Impact.Low,
                "Turns off Windows Copilot via policy.")
                .Dw(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null);
            T(DEB, "recall", "Disable Recall snapshots", Impact.Medium,
                "Stops Windows AI from taking periodic screenshots of your screen.")
                .Dw(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, null);
            T(DEB, "widgets", "Disable Widgets", Impact.Medium,
                "Removes the news/weather widgets board and its background web process.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null);
            T(DEB, "background-apps", "Disable background Store apps", Impact.Medium,
                "Stops Store apps running in the background.")
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0)
                .Dw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0, 1)
                .Opt("Store apps (Mail, Phone Link) will not notify you until opened.");
            T(DEB, "activity", "Disable activity history", Impact.Low,
                "Stops Windows recording and uploading the apps and files you open.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null);
            T(DEB, "feedback", "Disable feedback prompts", Impact.Low,
                "No more 'How likely are you to recommend Windows' popups.")
                .Dw(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1, null);
            T(DEB, "cortana", "Disable Cortana", Impact.Low,
                "Turns off Cortana via policy.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0, null);
            T(DEB, "edge-bg", "Stop Edge running in background", Impact.Medium,
                "Disables Edge Startup Boost and background mode, which keep Edge loaded at all times.")
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0, null)
                .Dw(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0, null);
            T(DEB, "track-progs", "Stop app launch tracking", Impact.Low,
                "Windows stops tracking which apps you launch.")
                .Dw(ADV, "Start_TrackProgs", 0, 1);
            T(DEB, "typing", "Disable typing and inking data collection", Impact.Low,
                "Stops sending typing and handwriting samples to Microsoft.")
                .Dw(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0)
                .Dw(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0)
                .Dw(@"HKCU\Software\Microsoft\Input\TIPC", "Enabled", 0, null);
            T(DEB, "unused-services", "Disable unused services", Impact.Low,
                "Disables Fax, Retail Demo and Downloaded Maps Manager.")
                .Svc("Fax", 4, 3).Svc("RetailDemo", 4, 3).Svc("MapsBroker", 4, 2);
            T(DEB, "start-recs", "Remove Start menu recommendations", Impact.Low,
                "Hides promoted apps and tips in Start's Recommended section.")
                .Dw(ADV, "Start_IrisRecommendations", 0, 1);
            T(DEB, "bloat-apps", "Remove preinstalled bloat apps", Impact.Medium,
                "Uninstalls News, Weather, Get Help, Tips, Solitaire, People, Power Automate, To Do, Feedback Hub, Clipchamp, Office Hub, Cortana and Maps.")
                .Ps("$n=" + BloatFilter() + "; foreach($x in $n){ Get-AppxPackage -AllUsers -Name $x | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; " +
                    "Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq $x | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null }", null)
                .Chk(() => Engine.Run("$n=" + BloatFilter() + "; @(Get-AppxPackage | Where-Object { $n -contains $_.Name }).Count", true).Trim() == "0")
                .Permanent("Cannot be undone automatically. Reinstall from the Microsoft Store if needed.");

            return list;
        }

        // ---------------- dynamic registry targets ----------------
        static RegistryKey HKLM() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        static List<RegAction> GpuMsi()
        {
            var r = new List<RegAction>();
            using (var s = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController"))
                foreach (ManagementObject o in s.Get())
                {
                    string id = o["PNPDeviceID"] as string;
                    if (id == null || !id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;
                    string dp = @"SYSTEM\CurrentControlSet\Enum\" + id + @"\Device Parameters";
                    if (!Engine.KeyExists(RegistryHive.LocalMachine, dp)) continue;
                    r.Add(Engine.MakeReg(@"HKLM\" + dp + @"\Interrupt Management\MessageSignaledInterruptProperties", "MSISupported", RegistryValueKind.DWord, 1, null));
                }
            return r;
        }

        const string Swap = "SwapEffectUpgradeEnable=1;";
        static List<RegAction> WindowedOpt()
        {
            const string p = @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences";
            string cur = Engine.ReadStr(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") ?? "";
            string val = cur.Contains(Swap) ? cur : Regex.Replace(cur, @"SwapEffectUpgradeEnable=\d;", "") + Swap;
            string def = cur.Replace(Swap, "");
            return new List<RegAction> { Engine.MakeReg(p, "DirectXUserGlobalSettings", RegistryValueKind.String, val, def.Length == 0 ? null : def) };
        }

        static List<RegAction> Nagle()
        {
            var r = new List<RegAction>();
            const string root = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
            using (var b = HKLM())
            using (var k = b.OpenSubKey(root))
            {
                if (k == null) return r;
                foreach (var n in k.GetSubKeyNames())
                    using (var i = k.OpenSubKey(n))
                    {
                        if (i == null) continue;
                        string dhcp = i.GetValue("DhcpIPAddress") as string;
                        var ip = i.GetValue("IPAddress") as string[];
                        bool has = (!string.IsNullOrEmpty(dhcp) && dhcp != "0.0.0.0") || (ip != null && ip.Any(x => x.Length > 0 && x != "0.0.0.0"));
                        if (!has) continue;
                        r.Add(Engine.MakeReg(@"HKLM\" + root + @"\" + n, "TcpAckFrequency", RegistryValueKind.DWord, 1, null));
                        r.Add(Engine.MakeReg(@"HKLM\" + root + @"\" + n, "TCPNoDelay", RegistryValueKind.DWord, 1, null));
                    }
            }
            return r;
        }

        static List<RegAction> NicPower()
        {
            var r = new List<RegAction>();
            const string root = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
            using (var b = HKLM())
            using (var k = b.OpenSubKey(root))
            {
                if (k == null) return r;
                foreach (var n in k.GetSubKeyNames())
                {
                    int dummy;
                    if (!int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out dummy)) continue;
                    try
                    {
                        using (var a = k.OpenSubKey(n))
                        {
                            if (a == null) continue;
                            object c = a.GetValue("Characteristics");
                            if (c == null || (Convert.ToInt64(c) & 0x4) == 0) continue; // NCF_PHYSICAL only
                            r.Add(Engine.MakeReg(@"HKLM\" + root + @"\" + n, "PnPCapabilities", RegistryValueKind.DWord, 24, null));
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
            return r;
        }
    }
}
