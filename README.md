# ODB Dashboard

A live OBD-II dashboard for Android and iOS, built with .NET MAUI on [Shiny.Obd](https://github.com/shinyorg/obd). Phase 1 targets one car and one adapter:

- **Car:** 2025 Honda City, GCC spec, LX (1.5 L i-VTEC, CVT)
- **Adapter:** Vgate iCar Pro 2S (ELM327 v2.3, Bluetooth LE)

![Drive dashboard, landscape](docs/screenshots/drive-landscape.png)

<sub>Rendered from a simulated drive by `tools/OdbDashboard.Preview`. Same drawables, same poller, same ELM327 client stack as the app. Demo values come from the emulator's model, not a real car.</sub>

![Live real-time charts](docs/screenshots/live-charts.png)

| Phone, portrait | Live charts, phone | All sensors | Check-engine state |
|---|---|---|---|
| <img src="docs/screenshots/drive-portrait.png" width="200"> | <img src="docs/screenshots/live-charts-phone.png" width="200"> | <img src="docs/screenshots/all-sensors.png" width="300"> | <img src="docs/screenshots/drive-landscape-fault.png" width="300"> |

## What it shows

**Drive**: tachometer with drive ratio, speedometer with trip distance, economy hero (km/L, L/100 km, L/h) with a scrolling 30-second speed/RPM chart, and vital tiles (coolant, intake air, voltage, fuel + range, long-term trim, ignition timing) with sparklines. It adapts to landscape (dash mount, Android Auto-sized) and portrait.

**Live**: real-time scrolling charts: engine & road speed, driver input (pedal/throttle/load), fuel (flow and km/L), fuel trims around a zero line, temperatures, air & ignition, oxygen sensors and electrical. Smooth gradient lines on a true time axis ending at "now", dual axes where units differ, a glowing live marker, live values in the legend, and gaps where data stopped. Tap the window button for 30 s / 60 s / 2 min. Below the charts, every value your car actually answers is shown as a tile with a sparkline. The car decides what's listed. Unsupported values are left out, never shown as 0.

| Group | Values |
|---|---|
| Engine | RPM, calculated & absolute load, relative/absolute throttle, accelerator pedal, ignition timing, run time, torque & power (if reported) |
| Motion | Speed, overall drive ratio (live CVT ratio × final drive) |
| Air | Manifold pressure, manifold vacuum, barometric pressure, mass air flow |
| Fuel | Fuel level, short/long-term trims, commanded λ, fuel-system loop state, fuel flow, instant L/100 km and km/L, range |
| Temperatures | Coolant, intake air, outside air, oil, catalyst |
| Electrical | ECU supply voltage |
| Emissions | Upstream wide-band λ (B1S1), downstream O₂ (B1S2), EVAP purge |
| Counters | Distance & warm-ups since codes cleared, odometer (if reported) |

**Trip**: distance, driving time, fuel used, average consumption and speed, top speed, highest rpm, idle share, best 0–100 km/h, hottest coolant.

**Health**: confirmed, pending and permanent trouble codes with plain-language descriptions, emissions readiness monitors, freeze frame, VIN / calibration ID / CVN, and an optional *clear codes*. It's off unless enabled in Settings, then asks for confirmation that explains the readiness reset.

**Connect**: scan (BLE everywhere, plus classic Bluetooth on Android), remembered adapter with auto-connect on launch, vehicle and adapter profile pickers, keep-screen-on, and a **demo drive** that runs a built-in emulator through the real stack, so you can try everything without the car.

## Read-only by design

The app only **reads** from the car. Every screen talks through `ReadOnlyObdConnection`, which lets through only read services:

| Allowed | What it reads |
|---|---|
| 01 | Live data (RPM, speed, temperatures…) |
| 02 | Freeze frame |
| 03 / 07 / 0A | Stored / pending / permanent trouble codes |
| 06 | On-board monitor test results |
| 09 | VIN, calibration IDs |
| 22 | A fixed list of Honda values (fuel level, odometer and others in [SIGNALS.md](docs/SIGNALS.md)); any other identifier is refused |
| `AT…` / `ST…` | Adapter settings. These stay inside the Vgate adapter and never reach the car |

Anything else is refused before it reaches the adapter: mode 08 actuator tests, ECU resets, security access, write-by-identifier, routine control and all other manufacturer/UDS services. Mode 04 (clear trouble codes) is the one standard command that changes the car: it also resets emissions readiness. It's blocked and its button is hidden unless you switch on **Connect → Settings → Allow clearing trouble codes**. That setting is off by default. `ReadOnlyTests` drives a full connect, discovery, every poll tier and a health report through the guard, records every command that reaches the car, and asserts each one is a read.

## How it works

```
┌──────────────────────── OdbDashboard.App (MAUI) ───────────────────────┐
│  Drive · Sensors · Trip · Health · Connect                             │
│        ▲ DashboardState                         │ commands             │
│  ┌─────┴────────────────────────────────────────▼──────────────────┐   │
│  │ ObdSession  — connect · discover · poll · reconnect · exclusive │   │
│  └─────┬───────────────────────────────────────────────────────────┘   │
└────────┼───────────────────────────────────────────────────────────────┘
         │
┌────────▼──────── OdbDashboard.Core ───────────┐  ┌── OdbDashboard.Graphics ──┐
│ TelemetryPoller   tiered polling (fast/med/slow)│  │ DriveDashboardDrawable    │
│ MetricReaders     metric → Shiny.Obd command    │  │ SensorGridDrawable        │
│ DerivedMetrics    fuel flow, km/L, ratio, range │  │ GaugePainter (arcs, tiles)│
│ TripComputer      integrates speed & fuel       │  │ LiveChartsDrawable        │
│ DiagnosticsService codes, readiness, freeze frm │  │ RealtimeChartPainter      │
│                                                 │  └───────────────────────────┘
│ VehicleProfile / AdapterProfile catalogs        │
└────────┬───────────────────────────────────────┘
         │ IObdConnection.Execute(StandardCommands.*)
┌────────▼──────────────── Shiny.Obd ────────────────────────────┐
│ ObdConnection: ATI probe, ELM327 init, protocol pin, parsing  │
│ BleObdTransport (iCar Pro 2S) · BluetoothObdTransport (SPP)   │
│ WifiObdTransport (demo → in-process Shiny.Obd.Emulator)       │
└────────────────────────────────────────────────────────────────┘
```

Things that make it work on a real car:

- **Supported-PID discovery first.** Only PIDs the car reports are polled. Each one costs a full adapter round trip, about 50–80 ms over BLE.
- **Tiered polling.** RPM, speed, pedal, throttle, load and MAP every cycle; temperatures, trims and sensors every 3rd; fuel level, baro and counters every 15th.
- **Fuel flow without PID 5E.** Honda ECUs usually don't report fuel rate, so it falls back to MAF ÷ (AFR × λ), then to speed-density (MAP, RPM, IAT, displacement, VE). Decel fuel cut reads 0.
- **Protocol pinning.** CAN 29-bit/500k (`ATSP7`) is pinned from the profile, then from what the car reported, so reconnects skip the ELM protocol search.
- **Liveness by data, not by flag.** A BLE adapter says "connected" long after it stops talking to the car. Three silent cycles trigger a rebuild with back-off.
- **BLE layout probing.** The iCar Pro 2S's GATT layout isn't published, so the Vgate service is tried first, then the common FFF0/FFE0 layouts. Whichever works is remembered.

## Repository layout

| Path | What |
|---|---|
| `src/OdbDashboard.Core` | Profiles, metric catalog, poller, derived values, trip computer, diagnostics (net10.0) |
| `src/OdbDashboard.Graphics` | Dashboard drawables on Microsoft.Maui.Graphics. Used by the app, the preview tool, and later Android Auto |
| `src/OdbDashboard.Simulation` | In-process Shiny.Obd emulator playing the City, plus GCC driving scenarios |
| `src/OdbDashboard.App` | .NET MAUI app (Android; iOS when built on a Mac) |
| `tests/OdbDashboard.Core.Tests` | 120 xUnit tests: poller, diagnostics and trip against the emulator, plus the derived-value maths |
| `tools/OdbDashboard.Preview` | Renders dashboard PNGs from a simulated drive (`docs/screenshots`) |
| `tools/AppCompileCheck` | Compiles the app's C#/XAML without Android/iOS SDKs (CI-friendly) |
| `docs/` | [Phase 1 test plan](docs/phase-1-test-plan.md) · [Android Auto research](docs/android-auto.md) |

## Build and run

Requirements: .NET 10 SDK, `dotnet workload install maui-android`, and the Android SDK (Visual Studio / Rider install it, or `dotnet build -t:InstallAndroidDependencies`). For iOS: a Mac with Xcode.

```bash
dotnet test tests/OdbDashboard.Core.Tests                          # 120 tests, no hardware
dotnet run --project tools/OdbDashboard.Preview -- docs/screenshots  # re-render screenshots (install the fonts in Resources/Fonts first)
dotnet build src/OdbDashboard.App -f net10.0-android -t:Install    # phone over USB
```

## Adding another car (phase 2+)

Add a `VehicleProfile` to `VehicleProfileCatalog`: displacement, redline, tank size, tyre circumference, protocol and thresholds. Nothing else in the app is car-specific. Which values appear is decided at connect time from the car's supported-PID bitmask. Optionally add a matching `EmulatedVehicle` in `DemoVehicles` for a demo.

## Status

- ✅ Core, graphics, simulation and tests build and pass on Linux (`dotnet test`: 120/120).
- ✅ App C#/XAML compiles: `tools/AppCompileCheck` covers the shared code and, with `-p:CheckAndroidPaths=true`, the Android-only classic-Bluetooth paths.
- ✅ CI builds the Android APK (`.github/workflows/android.yml`). Follow the [phase 1 test plan](docs/phase-1-test-plan.md) for a first drive.
- ✅ The values marked "Verified" in [SIGNALS.md](docs/SIGNALS.md) were checked on a real 2025 Honda City LX. The demo drive is simulated.

## How it was built

Built by Mohammed Raheem with Claude Code as the AI coding agent, on top of [Shiny.Obd](https://github.com/shinyorg/obd).

## License

[MIT](LICENSE) for the code in this repository. The bundled fonts keep their own licenses, which are next to them in
`src/OdbDashboard.App/Resources/Fonts`. This project is not affiliated with Honda or Vgate.
