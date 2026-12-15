# pxd Hardware Monitor

Live temperatures, fan speeds, clocks, loads, power and voltages for every part of the PC (CPU package and cores, graphics card, motherboard, memory, drives and battery), with the minimum, maximum and average since it opened. Above all, it answers one question: **is the CPU or graphics card slowing itself down?** If one is, it says why in plain English: too hot, at its power limit, or slower than its rated speed for some other reason.

<p align="center">
  <img src="docs/screenshots/overview.png" width="760" alt="pxd Hardware Monitor under the dark pxd title bar: overview cards (CPU 99 °C in red, GPU 68 °C, CPU fan 2,051 RPM, CPU clock 3.79 GHz against a rated 3.4 GHz, throttling YES), the verdict 'The CPU is slowing itself down because it's too hot' with the reasons, the sensor list with min, max and average, and a 10-minute graph of the CPU package temperature climbing to its limit">
</p>

## Features

- **Is it throttling?** The verdict at the top checks every second for:
  - **thermal throttling:** CPU temperature at or near its TjMax, the CPU's own PROCHOT and thermal status bits (Intel), clocks well below the rated speed while hot under load, and the graphics card's thermal slowdown (NVIDIA reports it directly; otherwise its temperature and hot spot);
  - **power-limit throttling:** CPU package power at its PL1 / PL2 limit, the CPU's own power-limit bits (Intel), and the graphics card at its power cap or power brake (NVIDIA's reasons, or its power against its limit);
  - **slower for no clear reason:** well below the rated clock under load but neither hot nor at a power limit (usually a power-saving plan or a laptop on battery).
  
  A cause counts once it shows up in 3 of the last 5 readings, so one odd reading doesn't count. It also adds up how long each chip has been slowed since the app opened.
- **Overview cards:** CPU temperature, GPU temperature, a fan, the CPU clock against its rated clock, and throttling yes / no.
- **Every sensor**, grouped per component and type, with **now / min / max / average** since the app opened (or since **Reset min / max**).
- **10-minute history graph** of the selected sensor (one point a second), with its warn and bad levels drawn in.
- **Alarm thresholds:** values turn amber (warn) or red (bad). There are built-in levels for temperatures (CPU levels follow its TjMax), battery charge, drive space and memory, and you can set your own for any sensor, including "lower is worse" sensors.
- **Log to CSV:** one row a second, one column per sensor, readable by any spreadsheet. Logs go to `%APPDATA%\pxdHardwareMonitor\Logs`.
- **Send feedback** from the status bar: report a problem, ask a question or suggest an idea without leaving the app. You get a ticket number and a page to follow it, plus an answer by email if you leave an address. Diagnostic info (app version, system, whether it runs as administrator, and its settings) is included only if you leave it ticked, and you can read it first.
- **pxd standard:** dark pxd title bar, remembers its window, one copy at a time, kept up to date like the other pxd apps.

| Power limit | Without the PawnIO driver |
| --- | --- |
| <img src="docs/screenshots/power-limit.png" width="420" alt="Both the CPU (124 W of its 125 W PL1, at 75 °C) and the graphics card (282 W of 285 W, NVIDIA power cap) held back by their power limits, with the GPU power graph"> | <img src="docs/screenshots/no-pawnio.png" width="420" alt="The banner saying the PawnIO driver isn't installed, with a Get PawnIO button; GPU, memory and drive sensors still listed, CPU judged from Windows' clock estimate"> |

## Administrator rights and the PawnIO driver

Most hardware sensors sit behind chips that normal programs can't talk to:

| Readings | Needs |
| --- | --- |
| CPU temperatures, clocks, power and voltages; motherboard (SuperIO) fans, temperatures and voltages; memory module temperatures | **PawnIO driver + administrator** |
| Drive temperatures and health (SMART) | **administrator** |
| Graphics card (NVIDIA NVAPI / NVML, AMD ADL), CPU and memory load, battery | nothing extra |
| CPU clock estimate ("Cores (Windows estimate)", Windows' own % Processor Performance) | nothing extra |

- The app **asks for administrator rights when it opens** (start it with `--no-elevate` to skip that). Say no and it still runs, with a notice and a **Restart as administrator** button.
- **[PawnIO](https://pawnio.eu/)** is a small signed driver that LibreHardwareMonitor uses (instead of the old WinRing0 driver) to read the CPU's registers and the motherboard's sensor chip. **pxd Hardware Monitor never installs or bundles it.** If it isn't installed, a banner says what's missing and **Get PawnIO** opens the official page at pawnio.eu; install it from there and restart the app. Until then everything that works without it (graphics card, memory, drives with admin rights, battery, CPU load and Windows' clock estimate) still shows, and the throttle check uses what's there.

## Supported systems

| System | Status | Notes |
| --- | --- | --- |
| Windows 11, x64 | **Tested** (without admin and without PawnIO) | The admin + PawnIO path is untested here; it's LibreHardwareMonitor's own. |
| Windows 10, x64 | Should work, untested | |

## Install

Download `pxdHardwareMonitor-<version>-win-x64.zip` from Releases, unzip it anywhere and run `pxdHardwareMonitor.exe`. It needs the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Each time it starts, it checks for a newer release and installs it into its own folder before opening; it just opens when offline. Set `PXD_NO_UPDATE=1` to turn that off.

Settings (thresholds, the selected sensor, logging on or off) are kept in `%APPDATA%\pxdHardwareMonitor`.

## Build and test

```powershell
dotnet build -c Release
# the exe's icon (optional; a fresh clone builds without it)
bin\Release\net10.0-windows\pxdHardwareMonitor.exe --write-icon Assets\pxdHardwareMonitor.ico
```

`pxdHardwareMonitor.exe --self-test <folder>` runs headless (nothing appears on screen) and writes `report.txt` and PNGs to the folder:

- throttle detection on recorded sensor traces: CPU too hot, CPU and GPU at their power limits, idle, GPU too hot, slow for no clear reason, a single hot reading (must not count), Intel PROCHOT bits and NVIDIA power brake, no sensors at all, and no driver;
- min / max / average and the 10-minute history, the built-in and your own thresholds, the CSV log (quoting, invariant numbers, missing readings);
- the graph drawn to a PNG and checked for the curve and the threshold lines;
- a real **read-only** LibreHardwareMonitor read as the current user: which sensors came back, what was left out and why, and the verdict for this PC;
- the window with each trace, the threshold editor, logging from the window, remembered placement and the single-instance hand-over.

Add `--sample` for the made-up sensor data used in the screenshots above (no real PC is read).

The sensor layer sits behind an interface (`ISensorSource`): `LhmSource` reads the real hardware, `FakeSource` plays recorded or made-up traces, and the window and the throttle check don't know the difference.

## Credits / licences

- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** 0.9.6 reads the sensors. It's used as an unmodified NuGet package under the **Mozilla Public License 2.0**; its source is at the link. It brings its own dependencies, each under its own licence (see their NuGet pages), and carries the signed **PawnIO modules** from [namazso/PawnIO.Modules](https://github.com/namazso/PawnIO.Modules) (LGPL-2.1).
- **[PawnIO](https://pawnio.eu/)** by namazso: the driver itself is not included; you install it yourself if you want CPU and motherboard sensors.
- NVIDIA's **NVML** (`nvml.dll`, part of the NVIDIA driver) is loaded from System32 at run time, read-only, for the graphics card's throttle reasons and power limit.
- [Avalonia](https://avaloniaui.net/) (MIT) for the window; [System.Diagnostics.PerformanceCounter](https://www.nuget.org/packages/System.Diagnostics.PerformanceCounter) (MIT) for Windows' clock estimate.
