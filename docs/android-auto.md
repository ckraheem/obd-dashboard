# Android Auto — phase 2

## Status (implemented)

Option A below is built: `Platforms/Android/CarDashboardService.cs` provides an Android Auto screen (IoT category, `ListTemplate`) with six rows: **Speed · Engine**, **Coolant**, **Fuel** (+ range), **Economy** (+ trip average), **Battery** and **Status** (live / faults). It refreshes about once a second. It shares the phone app's connection. If you open it from the car with the phone app closed, it connects to the remembered adapter itself. `ObdForegroundService` (type *connectedDevice*) keeps reading while the phone is locked, and shows an ongoing notification.

Confirmed: the 2025 City LX in question has factory **wired Android Auto**, made wireless with an Ottocast Mini. The app sees the same Android Auto session either way.

### Two ways onto the car screen

| | **A. Car dashboard (sideload)** | **B. Car App Library screen (Play)** |
|---|---|---|
| What you see | The real dashboard: segmented gauges at full frame rate; tap to switch clean / full | Picture of the gauges or a 30 s chart, plus 4 rows, ~1 update/s |
| Install | The normal APK from Releases, no Play | Google Play internal testing (USD 25 account) |
| Requirements | Android 15+ phone; Android Auto developer setting **Unknown sources** on | Any recent Android |
| While driving | Android Auto may limit it to parked (same as AABrowser, "stationary use only") | Allowed while driving |
| Code | `Platforms/Android/CarDisplayActivity.cs` (CAR_LAUNCHER activity) | `Platforms/Android/CarDashboardService.cs` (IOT category) |
| Build | default: `CarAppRoute=sideload` (what GitHub Releases ships) | `-p:CarAppRoute=play` |

The two routes are built separately because they declare themselves to Android Auto differently.
The sideload APK mirrors AABrowser's registration: a `media` descriptor, an activity with
`CAR_LAUNCHER` + `androidx.car.app.category.NAVIGATION` + `APP_MAPS`, and no Car App Library
service. A sideloaded app that declares a Car App Library service seems to get skipped by Android
Auto altogether. The Play build swaps in the `template` descriptor and the `CarDashboardService`.

**A: try it now.** Same idea as AABrowser:
1. Install the newest APK from the Releases page (a debug build, marked Pre-release).
2. On the phone, open Android Auto settings and tap **Version and permission info** 10 times to unlock developer mode.
3. Open **⋮ → Developer settings** and turn on **Unknown sources**.
4. On the phone, open Android Auto settings → **Customize launcher** and make sure **ODB Car View** is ticked. Sideloaded apps are often unticked by default.
5. Disconnect, then reconnect to the car, wired or through the Ottocast. **ODB Car View** appears in the car's app launcher. Tap the dashboard to switch between the clean and full views.

If it doesn't appear: the phone may be below Android 15, or Android Auto may need a restart. AABrowser's README also suggests opening a non-Google-Maps navigation app first.

### Getting B onto the car screen

Android Auto only loads Car App Library apps that were **installed from Google Play**. A sideloaded APK runs on the phone but won't appear in the car's launcher. Play's private **internal testing** track is enough, and it doesn't go through review:

1. Create a Google Play Console developer account at https://play.google.com/console (one-time USD 25, identity check).
2. **Create app** → name "ODB Dashboard", app, free.
3. Build a **release AAB** signed with your own upload key. This needs a keystore stored as GitHub secrets, plus a `dotnet publish -p:AndroidPackageFormat=aab` workflow step. Not set up yet: say the word and it gets added.
4. **Testing → Internal testing → Create release**, upload the `.aab`, and add your Google account as a tester.
5. Open the tester link on your phone, accept, and install from Play. Uninstall the sideloaded build first, because the signatures differ.
6. Connect to the car (wired or Ottocast). **ODB Dashboard** appears in the Android Auto app launcher.

Testing without the car: the Desktop Head Unit (DHU) from the Android SDK runs Android Auto on a PC with the phone connected over USB. Turn on Android Auto developer mode first: Android Auto settings → tap **Version** 10 times → ⋮ → **Start head unit server**.

---

### While driving

"ODB Car View" (the sideloaded activity) is a *parked* app: Android Auto closes and greys it out as
soon as the car leaves Park. That is enforced by Android Auto for every sideloaded app, AABrowser
included, and cannot be switched off from the app.

The screen that stays up while driving needs the Car App Library, which Android Auto only shows for
apps installed from Google Play (the "Unknown sources" setting does not cover it). Two Play builds:

| Build | Car screen | Play track |
|---|---|---|
| `-p:CarAppRoute=play` | `CarDashboardService` — IOT PaneTemplate: gauge/chart picture (1 fps) + 4 rows | Any, including public release |
| `-p:CarAppRoute=play-internal` | `CarSurfaceService` — navigation category, full live gauges drawn on the car surface (10 fps), tap to switch clean/full | Internal testing / Internal app sharing only (review would reject a navigation app that does not navigate) |

# Research notes

Researched November 2026. Google changes the car-app rules often; re-check the linked pages before you build.

## Summary

There is a way to show your City's live data on the car screen, but it is narrower than "mirror the dashboard":

| Option | Shows on car screen while driving | Custom gauges | Distribution | Verdict |
|---|---|---|---|---|
| **A. Car App Library, IoT category, templates** | Yes | No — text rows / grid tiles only | Google Play **internal testing** (up to 100 testers, no full review) | **Recommended for phase 2** |
| B. Car App Library, *navigation* category, draw on the map `Surface` | Yes | Yes — our `DriveDashboardDrawable` | Internal testing only; a public listing would be rejected (it is not a nav app) | Possible personal hack, fragile |
| C. "Parked" app (full custom UI) | **No** — parked only | Yes | — | Not useful while driving |
| D. Media / messaging app trick | Media templates only | No | Sideload OK | Misuse, rejected, and pointless |
| E. Phone in a dash mount running this app | n/a (phone screen) | Yes | Already works | **Phase 1 — what we have today** |

~~Check this before anything else: confirm the LX's head unit has Android Auto.~~ Confirmed: it does (wired, plus wireless through an Ottocast Mini).

## The constraints that drive the design

1. **Apps must use the Android for Cars App Library templates.** Android Auto does not render arbitrary app UI (MAUI pages, `GraphicsView`) on the car screen. A car app provides a `CarAppService` that returns *templates* (list, grid, pane, message, map…), and the car draws them. ([Android for Cars App Library](https://developer.android.com/training/cars/apps))
2. **The app must belong to an approved category.** For the Car App Library those are navigation, point-of-interest (parking, charging…), IoT and weather. There is no "vehicle diagnostics / gauges" category. ([Other driving-related apps](https://developer.android.com/design/ui/cars/guides/app-types/other-apps))
3. **Sideloading is not enough.** Android Auto's "Unknown sources" developer option applies to media, messaging and parked apps, and Google states it **doesn't apply to apps built using the Android for Cars App Library**. To run on a real car the app has to come from Play, but **Internal App Sharing or an Internal Test Track** skips the review. ([Test Android apps for cars](https://developer.android.com/training/cars/testing))
4. **Template refreshes are rate-limited.** Each task is limited to a small number of new templates ("steps"). Refreshing the *same* template with new values counts as a refresh, not a step. So the car screen can show live numbers by re-sending the same `GridTemplate`/`PaneTemplate` with updated text. The host throttles refreshes, so plan for about one update per second, not 10 fps needles.
5. **Only the navigation category may draw custom pixels** (on the map `Surface`). That is option B. It works technically, but declaring a navigation category for a gauge app breaks the category rules. Keep it to private internal testing if you try it at all.

## Recommended path (option A)

```
┌──────────── Phone (MAUI app, already built) ────────────┐
│ ObdSession ──► TelemetrySnapshot (5–7 Hz)               │
│      │                                                  │
│      └──► CarDashboardBridge (new, Android only)        │
│               throttles to 1 Hz, picks 6–8 metrics      │
│                     │                                   │
│   CarAppService ──► DashboardSession ──► DashboardScreen│
│                                   GridTemplate / Pane   │
└─────────────────────────────────────┬───────────────────┘
                                      │ Android Auto projection
                               ┌──────▼──────┐
                               │ Head unit   │  RPM 1,950 · 119 km/h
                               │ (templates) │  Coolant 88 °C · 14.0 V
                               └─────────────┘  17.9 km/L · Range 381 km
```

### What it shows

A `GridTemplate` (6–8 tiles), or a `PaneTemplate` with rows plus one action:

- Speed and RPM (as text, 1 Hz)
- Coolant temperature, with an alert colour/icon past the profile thresholds
- Battery voltage
- Instant / trip economy (km/L)
- Fuel level and estimated range
- MIL state and trouble-code count (opens a `MessageTemplate` listing the codes when parked)

Everything comes from `TelemetrySnapshot` + `MetricCatalog`, which the phone app already produces. The car screen is just another view, so no OBD code changes.

### Build steps

1. Add the .NET binding of the Car App Library to the Android target only:
   ```xml
   <ItemGroup Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'">
     <PackageReference Include="Xamarin.AndroidX.Car.App.App" Version="1.7.0.4" />  <!-- net10.0-android36.0 -->
   </ItemGroup>
   ```
2. Declare the service and category in `Platforms/Android/AndroidManifest.xml`:
   ```xml
   <application …>
     <meta-data android:name="com.google.android.gms.car.application"
                android:resource="@xml/automotive_app_desc" />
     <meta-data android:name="androidx.car.app.minCarApiLevel" android:value="1" />
     <service android:name="com.ckraheem.odbdashboard.CarDashboardService" android:exported="true">
       <intent-filter>
         <action android:name="androidx.car.app.CarAppService" />
         <category android:name="androidx.car.app.category.IOT" />
       </intent-filter>
     </service>
   </application>
   ```
   and `Platforms/Android/Resources/xml/automotive_app_desc.xml`:
   ```xml
   <automotiveApp><uses name="template" /></automotiveApp>
   ```
3. Implement the service in C# (sketch):
   ```csharp
   [Service(Name = "com.ckraheem.odbdashboard.CarDashboardService", Exported = true)]
   public class CarDashboardService : AndroidX.Car.App.CarAppService
   {
       public override AndroidX.Car.App.Validation.HostValidator CreateHostValidator() =>
           AndroidX.Car.App.Validation.HostValidator.AllowAllHostsValidator;  // tighten before any wider release
       public override AndroidX.Car.App.Session OnCreateSession() => new DashboardSession();
   }

   class DashboardSession : AndroidX.Car.App.Session
   {
       public override AndroidX.Car.App.Screen OnCreateScreen(Android.Content.Intent intent) =>
           new DashboardScreen(CarContext, IPlatformApplication.Current!.Services.GetRequiredService<ObdSession>());
   }

   class DashboardScreen : AndroidX.Car.App.Screen
   {
       // Subscribe to ObdSession.SnapshotUpdated, keep the latest, call Invalidate() at most once a second.
       public override AndroidX.Car.App.Model.ITemplate OnGetTemplate()
       {
           var grid = new AndroidX.Car.App.Model.ItemList.Builder();
           // one GridItem per metric: title = value + unit, text = label; same item count every time
           // so the host treats each update as a refresh, not a new step.
           return new AndroidX.Car.App.Model.GridTemplate.Builder()
               .SetSingleList(grid.Build())
               .SetHeader(/* "Honda City · LIVE" */)
               .Build();
       }
   }
   ```
4. Testing:
   - **Desktop Head Unit (DHU)** from the Android SDK: run it on a PC with the phone connected over USB and Android Auto developer mode on (Android Auto settings → About → tap *Version and permission info* 10 times → *Start head unit server*). ([Test Android apps for cars](https://developer.android.com/training/cars/testing))
   - **Real car**: upload the build to a Play Console **Internal testing** track (one-time USD 25 developer account), add your Google account as a tester, and install from Play.
5. Keep `ObdSession` alive while the phone screen is off. The car app runs with the phone locked, so phase 2 also needs an Android **foreground service** (type `connectedDevice`) that holds the BLE connection. Phase 1 only keeps the screen awake.

### Option B notes (custom gauges on the car screen)

If template tiles feel too plain, a navigation-category build can implement `SurfaceCallback`. It receives an Android `Surface`, wraps it in a `Canvas`, and draws `DriveDashboardDrawable` through `Microsoft.Maui.Graphics.Platform.PlatformCanvas`. The drawable already has an Android Auto-sized layout (see `docs/screenshots/android-auto-800x480.png`). Treat this as a personal experiment: it cannot be published, and Google can change host behaviour at any time.

## Effort estimate

| Work | Size |
|---|---|
| Car App Library service + grid screen + 1 Hz bridge | 1–2 days |
| Foreground service so polling survives screen-off | 1 day |
| Play Console internal testing setup | ½ day |
| DHU testing + in-car shakedown in the City | 1 day |

## Sources

- [Android for Cars App Library — overview](https://developer.android.com/training/cars/apps)
- [Other driving-related apps — approved categories](https://developer.android.com/design/ui/cars/guides/app-types/other-apps)
- [Test Android apps for cars — unknown sources, internal testing, developer mode](https://developer.android.com/training/cars/testing)
- [Xamarin.AndroidX.Car.App.App on NuGet](https://www.nuget.org/packages/Xamarin.AndroidX.Car.App.App/)
- [Saudi dealer page on City trims and the 8-inch CarPlay/Android Auto screen](https://saudiauto.com.sa/en/honda-city-lx-sport-2025/)
