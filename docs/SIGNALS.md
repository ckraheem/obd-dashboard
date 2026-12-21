# Signal definitions

What the app reads from the car, how each value is decoded, and how sure we are of it.
The reference car is a **2025 Honda City LX (GCC)**, 1.5 L i-VTEC with CVT, through a Vgate
iCar Pro 2S (ELM327 v2.3) on **CAN 29-bit, 500 kbit/s** (`ATSP7`).

Everything here is a **read**. The app sends only OBD-II modes 01/02/03/06/07/09/0A and UDS
service `22` (ReadDataByIdentifier) for the identifiers listed below; the read-only guard
(`src/OdbDashboard.Core/Safety/ReadOnlyObdConnection.cs`) refuses anything else, including any
other service `22` identifier. Clearing codes (mode `04`) is only possible after the owner turns
off read-only mode in Settings.

## Addressing

| Module | Request header | Reply header | Notes |
| --- | --- | --- | --- |
| Engine (PGM-FI) | `DA10F1` | `18DAF110` | Found at connect: the module answering `01 0C` with headers on. All mode 01 reads go here only. |
| VSA (brakes) | `DA28F1` | `18DAF128` | Service 22 only. |
| Instrument cluster ("meter") | `DA60F1` | `18DAF160` | Service 22 only. |

A service 22 read switches the header (`ATSH`), sends the request and switches back to `DA10F1`,
at most two module reads per poll cycle. A read the car does not answer three times is dropped
for the rest of the connection.

## Standard OBD-II (mode 01)

The City does **not** report PIDs `05` (coolant), `0F` (intake air), `10` (MAF) or `2F` (fuel
level). Coolant, intake air and MAF come from the multi-sensor PIDs instead; fuel level from the
cluster (below).

| Value | PID | Decoding | Status on the City |
| --- | --- | --- | --- |
| Engine speed | `0C` | (A·256 + B) / 4 rpm | Verified |
| Vehicle speed | `0D` | A km/h | Verified (matches GPS / Waze within ~1 km/h) |
| Coolant temperature | `67` | sensor-present byte, then B − 40 °C | Verified (multi-sensor; `05` not supported) |
| Intake air temperature | `68` | sensor-present byte, then B − 40 °C | Verified (`0F` not supported) |
| Mass air flow | `66` | sensor-present byte, then (B·256 + C) / 32 g/s | Verified (`10` not supported) |
| Manifold pressure | `0B` | A kPa | Verified |
| Throttle (absolute) | `11` | A · 100 / 255 % | Verified |
| Accelerator pedal | `49` | A · 100 / 255 % | Verified |
| Engine load | `04` | A · 100 / 255 % | Verified |
| Timing advance | `0E` | A / 2 − 64 ° | Verified |
| Fuel trims | `06`, `07` | A · 100 / 128 − 100 % | Verified |
| Commanded lambda | `44` | (A·256 + B) · 2 / 65536 | Verified |
| Module voltage | `42` | (A·256 + B) / 1000 V | Verified |
| Barometric pressure | `33` | A kPa | Verified |
| Fuel system status | `03` | open / closed loop | Verified |

Fuel flow, km/L, range and power are worked out from these (MAF ÷ (AFR × λ), speed, the trip
log); see `src/OdbDashboard.Core/Telemetry/DerivedMetrics.cs`.

## Honda modules (UDS service 22)

Positive replies start with `62` and the two DID bytes. **Bit positions count MSB-first from the
first data byte after `62 DID DID`.** Replies are multi-frame (`039` / `03B` byte count, then
`0:`…`8:` frames with headers off).

| Value | Module | Request | Bits | Decoding | Read | Status on the City |
| --- | --- | --- | --- | --- | --- | --- |
| Fuel in tank | Cluster `60` | `22 7029` | 96, 16 bits | raw / 100 L | every 20 s | **Verified**: 22.3 L showed as just over half on the gauge; 37.6 L right after a fill-up (full bars) |
| Odometer | Cluster `60` | `22 7022` | 48, 24 bits | raw km | every 60 s | **Verified**: matches the cluster over several drives |
| Outside temperature | Cluster `60` | `22 7028` | 132, 12 bits, signed | °C; raw above 141 = not available | every 30 s | **Verified**: 28 °C on both the cluster and the app |
| Misfires, cylinders 1–4 | Engine `10` | `22 2663` | 272 / 288 / 304 / 320, 16 bits each | count | every 30 s | Read and decoded (0 on every drive so far) |
| VTEC solenoid | Engine `10` | `22 2612` | 175, 1 bit | 0 off, 1 on | every 1 s (Live tab / Full view) | Read: OFF at idle as expected; engagement under load not yet confirmed |
| A/C compressor clutch | Engine `10` | `22 2610` | 262, 1 bit | 0 off, 1 on | every 3 s (Live tab / Full view) | **Verified**: ON with the A/C running |
| Cam timing (VTC) duty | Engine `10` | `22 2662` | 224, 8 bits | raw · 100 / 255 % | every 2 s (Live tab) | Read; not cross-checked |
| Brake pressure | VSA `28` | `22 4005` | 56, 16 bits | raw − 25 bar | every 1 s (Live tab) | Read: 0 bar with the foot off the pedal |

The cluster's `7029` reply holds four 16-bit fuel values at data bytes 10, 12, 14 and 16. After a
fill-up all four are equal; while driving they differ slightly (smoothed vs. raw). The app uses
the one at byte 12, which is what the cluster's own gauge and range follow.

### Not used

| Request | Why |
| --- | --- |
| `22 2610`, bit 184 (alternator duty) | 0 in every recording and on the 2025 City with the A/C on — not decodable reliably. |
| `22 2662`, bit 80 (knock control) | Unit unknown; reads 0.5 at idle on the 2025 City. |
| `22 2660` (engine odometer / run time) | The cluster's `7022` is used instead. |
| `22 7060` (maintenance minder) | Units unknown — candidate for a future read once compared with the cluster. |
| `22 2666` (oil temperature) | Not answered by the 2023 City recordings. |

## Sources

- Honda module identifiers and bit positions: the **OBDb Honda-City signal set**
  (CC BY-SA 4.0), with its recorded replies from a 2023 City used as test cases
  (`tests/OdbDashboard.Core.Tests/HondaDidsTests.cs`, `HondaMeterTests.cs`).
- Values marked **Verified** were compared on the reference car against its own instrument
  cluster, from adapter logs recorded on real drives (November 2026).
- Decoding: `src/OdbDashboard.Core/Telemetry/HondaDids.cs` (modules) and
  `src/OdbDashboard.Core/Telemetry/MetricReaders.cs` (standard PIDs).
