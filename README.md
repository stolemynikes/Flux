<p align="center">
  <img src="docs/dashboard.png" alt="Flux dashboard" width="860">
</p>

<h1 align="center">Flux</h1>

<p align="center">
  FPS and latency optimizer for Windows 10 and 11.<br>
  One portable exe. No install. Every change is backed up and can be reverted.
</p>

<p align="center">
  <a href="https://github.com/stolemynikes/Flux/releases/latest"><b>Download the latest release</b></a>
</p>

---

## Features

- **62 tweaks** in four groups: FPS & Latency (20), System & Registry (15), Network (6) and Debloat & Privacy (21).
- **One-click recommended set.** "Apply recommended" applies only the safe tweaks. Advanced and permanent tweaks are left out.
- **PC Scanner.** It reads your CPU, GPU, RAM, storage, motherboard, Windows build and displays. It flags real problems, for example:
  - RAM running below its rated speed (XMP/EXPO is off)
  - a system drive that is almost full
  - games on a hard disk instead of an SSD
  - an old GPU driver
- **Live usage.** CPU, GPU and RAM load are shown in real time.
- **Backup & Restore.** It creates restore points, reverts single tweaks or all of them, and keeps an activity log.
- **Themes.** Glass design with six colour themes: Frost (default), Aurora, Ocean, Sunset, Emerald and Crimson. Change it in **Settings**.

<p align="center">
  <img src="docs/settings.png" alt="Flux settings with theme picker" width="700">
</p>

## Install

1. Download `Flux.zip` from [Releases](https://github.com/stolemynikes/Flux/releases/latest) and extract it.
2. Run `Flux.exe`. It asks for administrator rights, because the tweaks write to HKLM and change services.

The app needs .NET Framework 4.8, which ships with Windows 10 (1903 and later) and Windows 11.

> **Windows SmartScreen:** the exe is not code-signed. Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**. You can also build the exe yourself from this source (see [Build](#build)).

## Use

1. Open **PC Scanner** and read the Findings list.
2. On the **Dashboard**, click **Apply recommended**. You can also turn single tweaks on or off on each category page.
3. Restart when the app asks you to.

Without administrator rights, Flux runs in read-only mode. You can browse and scan, but you cannot apply tweaks.

## Safety

- A system restore point is created before the first change in each session.
- Each registry value is backed up to `%ProgramData%\Flux\backup.json` before it is written.
- To undo a tweak, turn its toggle off. **Backup & Restore → Revert all** restores every changed value.
- Tweaks tagged **Advanced** or **Permanent** are never part of "Apply recommended". They ask you to confirm first.
- Everything the app does is logged to `%ProgramData%\Flux\log.txt`.

## Risks

Read these before you apply the Advanced tweaks.

- **Disable VBS / Memory integrity** (Advanced) lowers your protection against kernel malware. Some anti-cheats, such as Valorant on Windows 11, may require VBS to be on.
- **Disable dynamic tick** (Advanced) changes boot settings with `bcdedit`. If BitLocker is on, have your recovery key ready before you restart.
- **Ultimate Performance power plan:** reverting it switches you to Balanced, not to the plan you used before.

Use Flux at your own risk. It changes system settings. Create a restore point first, and do not apply tweaks you do not understand.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The script uses the `csc.exe` that ships with Windows (.NET Framework 4.8), so you need no SDK and no Visual Studio. It does these things:

1. Builds `dist\Flux.exe` and `dist\Flux.zip`.
2. Builds a test copy in `build\`. This copy runs without administrator rights.
3. Runs the self-test. The build fails if the self-test fails.

### Project layout

| Path | Contents |
|---|---|
| `src/App.cs` | Entry point and UI logic |
| `src/MainWindow.xaml` | Window layout, styles and theme resources |
| `src/Catalog.cs` | All tweaks with their registry values and commands |
| `src/Engine.cs` | Apply, backup and revert logic |
| `src/Hardware.cs` | PC Scanner |
| `src/SelfTest.cs` | Self-test that runs during the build |
| `build.ps1` | Build script, which also generates the app icon |
