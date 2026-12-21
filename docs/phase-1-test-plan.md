# Phase 1 — first drive in the Honda City 2025 GCC LX

A checklist for the first real test with the Vgate iCar Pro 2S. The goal is to replace the guesses in the City profile with what the car actually reports.

## Before you go

- [ ] Build and install the Android app (`dotnet build src/OdbDashboard.App -f net10.0-android -t:Install` with a phone connected, or deploy from Visual Studio / Rider).
- [ ] Open **Connect → Start demo drive** once. Check the gauges move and the Sensors, Trip and Health tabs fill in. This confirms the app works before the car is involved.
- [ ] Close every other OBD app (Torque, Car Scanner, Vgate's own app). The adapter talks to one app at a time.

## In the car

1. **Find the OBD port.** Honda calls it the DLC (data link connector). It's a 16-pin socket under the dashboard on the driver's side, around knee height. Plug the iCar Pro 2S in firmly; its LED lights up.
2. **Engine on.** Ignition-only works for identity and codes, but live data needs the engine running.
3. **Connect → Adapter: Vgate iCar Pro 2S → Scan for adapters.** The 2S usually advertises as something like `IOS-Vlink`/`vLinker`/`iCar`, and gets a **LIKELY** tag. Tap it.
   - Do **not** pair it in Android Bluetooth settings for BLE. The app connects directly.
   - If nothing shows up, try again with the engine running. The adapter sleeps when the car is off.
4. The status should go: *Connecting (Vgate service)…* → *Reading what the car supports…* → *N live values*. The app remembers the working BLE layout and the protocol (auto-detected on first connect; probably **CAN 29/500** — Car Scanner reports the engine ECU as ID 10).
5. **Drive tab**: idle for a minute, then drive a normal loop with some city and some highway.
6. **Health tab → Read codes**: note the VIN, calibration ID, and the readiness list.

## What to record (send these back to update the profile)

| Check | Where | Why it matters |
|---|---|---|
| Number of live values | Connect tab status | How many PIDs the City answers |
| Which tiles appear on **Sensors** | Sensors tab | Real supported-PID list. Update `DemoVehicles.HondaCity2025Gcc.UnsupportedPids` to match |
| Is **MAF** listed? | Sensors | Decides MAF vs speed-density fuel flow |
| Fuel economy vs the instrument cluster's average | Trip tab after 20+ km | Calibrates `VolumetricEfficiency` if speed-density is used |
| Fuel level % vs the gauge | Sensors | Some Hondas report raw sender %, not the displayed value |
| Drive ratio at steady 100 km/h | Drive tab, under RPM | Sanity-checks the tyre circumference (185/60 R15 assumed) |
| Coolant at operating temperature | Drive | Should settle around 85–95 °C; adjust thresholds if it normally runs warmer |
| Voltage at idle and cruising | Drive | Honda's charging control varies it (12.4–14.6 V); tune warning bands so normal values don't flag |
| Protocol label | Status bar | Probably "CAN 29/500" |

## If something goes wrong

- **Adapter not found:** engine running? Another app connected? Toggle phone Bluetooth. In a Debug build the log shows every BLE advertisement (name, id, service UUIDs). Send that dump.
- **Connects, then "none of its known BLE services answered":** the 2S firmware uses a GATT layout not in `AdapterCatalog`. The debug log's service list shows which one; add it to `VgateICarPro2S.BleLayouts`.
- **"Adapter stopped answering — retrying":** usually the engine was switched off. The app backs off and reconnects on its own.
- **Values look stuck:** the adapter keeps BLE connected even after it stops talking to the car. The app detects 3 silent cycles and rebuilds the connection.

## Safety

- Set up the phone before driving and use a proper dash mount. Don't interact with the app while moving.
- **Clear codes** resets the emissions readiness monitors. Don't clear right before a registration inspection.
