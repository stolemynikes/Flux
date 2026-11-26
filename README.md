<div align="center">

# Flux

**FPS and latency optimizer for Windows 10 and 11**

One portable exe. No install. Every change is backed up and can be undone.

[![Download](https://img.shields.io/github/v/release/stolemynikes/Flux?label=download&style=for-the-badge&color=e2e8f0&labelColor=1e293b)](https://github.com/stolemynikes/Flux/releases/latest)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-e2e8f0?style=for-the-badge&labelColor=1e293b)
![Tweaks](https://img.shields.io/badge/tweaks-62-e2e8f0?style=for-the-badge&labelColor=1e293b)

<img src="docs/dash.png" alt="Flux dashboard" width="900">

</div>

---

## Quick start

1. Download **`Flux.zip`** from [Releases](https://github.com/stolemynikes/Flux/releases/latest) and extract it.
2. Run **`Flux.exe`**. Click **Yes** when Windows asks for administrator rights.
3. On the Dashboard, click **Apply recommended**.
4. Restart your PC when Flux asks you to.

> [!NOTE]
> The exe is not code-signed. Windows SmartScreen may show *"Windows protected your PC"*. Click **More info**, then **Run anyway**.

---

## What it does

| | |
|---|---|
| **62 tweaks** | FPS & Latency (20), System & Registry (15), Network (6) and Debloat & Privacy (21) |
| **One click** | "Apply recommended" applies only the safe tweaks |
| **PC Scanner** | Finds problems such as slow RAM, an old BIOS or a full system drive, with update links and an overclocking guide |
| **Live usage** | Shows CPU, GPU and RAM load in real time |
| **Safe to undo** | Restore points, a backup of every value, and a one-click Revert all |
| **6 themes** | Frost, Aurora, Ocean, Sunset, Emerald and Crimson |

---

## Screenshots

### Dashboard
Your optimization score, live usage, progress per category and tips for your PC.

<img src="docs/dash.png" alt="Dashboard" width="900">

### PC Scanner
Reads your CPU, GPU, RAM, storage, motherboard, BIOS version, Windows build and monitors. Findings at the top show what to fix first. Buttons open the right page for a newer GPU driver, BIOS or chipset driver. An overclocking guide gives RAM, CPU and GPU steps for your exact hardware, and can restart you straight into the BIOS. Flux itself never flashes a BIOS or changes clocks.

<img src="docs/scan.png" alt="PC Scanner" width="900">

### FPS & Latency
Power plan, Game Mode, GPU scheduling, Game DVR, timer resolution, mouse acceleration, MPO and more.

<img src="docs/fps.png" alt="FPS and Latency tweaks" width="900">

### System & Registry
Memory, file system, menu speed, animations, Fast Startup, hibernation and search indexing.

<img src="docs/sys.png" alt="System and Registry tweaks" width="900">

### Network
Nagle's algorithm, network throttling, adapter power saving, QoS reserve and update sharing.

<img src="docs/net.png" alt="Network tweaks" width="900">

### Debloat & Privacy
Telemetry, ads, tips, Copilot, Recall, Widgets, Cortana, background apps and preinstalled bloat.

<img src="docs/deb.png" alt="Debloat and Privacy tweaks" width="900">

### Backup & Restore
Create a restore point, revert every tweak at once, and read the activity log.

<img src="docs/backup.png" alt="Backup and Restore" width="900">

### Settings
Choose one of six colour themes. Flux remembers your choice.

<img src="docs/settings.png" alt="Settings with theme picker" width="900">

---

## Safety

- Flux creates a **system restore point** before the first change in each session.
- It **backs up every registry value** before it writes it, to `%ProgramData%\Flux\backup.json`.
- To **undo one tweak**, turn its toggle off. To **undo everything**, go to Backup & Restore and click **Revert all**.
- Tweaks tagged **Advanced** or **Permanent** are never part of "Apply recommended". They ask you to confirm first.
- It **logs every action** to `%ProgramData%\Flux\log.txt`.
- Without administrator rights, Flux runs in **read-only mode**. You can scan and browse, but you cannot change anything.
- On start, Flux asks GitHub for the latest release. When a newer version exists, a **Download** button appears in the status bar. Flux never updates itself. GitHub sees your IP address. Flux sends no other data.

## Risks

> [!WARNING]
> Read these before you apply the **Advanced** tweaks.

- **Disable VBS / Memory integrity** lowers your protection against kernel malware. Some anti-cheats, such as Valorant on Windows 11, may require VBS to be on.
- **Disable dynamic tick** changes boot settings with `bcdedit`. If BitLocker is on, have your recovery key ready before you restart.
- **Ultimate Performance power plan:** reverting it switches you to Balanced, not to the plan you used before.

Flux changes system settings. You use it at your own risk.

---

## Requirements

- Windows 10 (1903 or later) or Windows 11
- .NET Framework 4.8. Windows already includes it.
- Administrator rights to apply tweaks

<details>
<summary><b>Build from source</b></summary>

<br>

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The script uses the `csc.exe` that ships with Windows, so you need no SDK and no Visual Studio. It does these steps:

1. Builds `dist\Flux.exe` and `dist\Flux.zip`.
2. Builds a test copy in `build\` that runs without administrator rights.
3. Runs the self-test. If the self-test fails, the build fails.

| Path | Contents |
|---|---|
| `src/App.cs` | Entry point and UI logic |
| `src/MainWindow.xaml` | Layout, styles and theme resources |
| `src/Catalog.cs` | All tweaks with their registry values and commands |
| `src/Engine.cs` | Apply, backup and revert logic |
| `src/Hardware.cs` | PC Scanner |
| `src/SelfTest.cs` | Self-test that runs during the build |
| `build.ps1` | Build script. It also makes the app icon. |

</details>
