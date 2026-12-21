# iPhone and CarPlay plan

Notes kept for when the iPhone version starts (decided November 2026, not started yet).

## Order of work

1. **iPhone app** — same app, iOS target already in the project. Uses the adapter's Bluetooth LE side
   (the Vgate iCar Pro 2S is dual-mode: "Android-Vlink" classic for Android, BLE for iPhone).
   Core (car reads, Honda DIDs, warnings, trips) and Graphics (every gauge and style) run unchanged.
   Not possible on iOS: reading other apps' now playing; Classic Bluetooth second screen (needs a
   BLE / Wi-Fi version — the same work the ESP32 round display needs).
2. **Live Activity** (Shiny.Mobile.LiveActivities) — lock screen, Dynamic Island, and (iOS 26+)
   the CarPlay screen, with no CarPlay entitlement. Same data as the Android live notification.
3. **Siri** — the four Shiny.AppFunctions functions (`get_fuel_status`, `get_car_status`,
   `get_engine_health`, `get_trip_summary`) become Siri / Shortcuts commands with no extra code.
4. **CarPlay app** — only with Apple's approval (see below).

Needs: Apple Developer Program ($99 / year, also for TestFlight on your own iPhone), a Mac or
GitHub's macOS runners for builds, an iPhone to test.

## CarPlay — reference

Allan Ritchie (Shiny's author), "CarPlay & Android Auto with .NET MAUI", Feb 2026:
https://allanritchie.com/blog/2026/02/maui-carplay/ — source: `shinyorg/kmlrecorder` (maps window),
`aritchie/beatthebank` (information template). Both .NET 10 / MAUI 10.

- Same pattern as our Android Auto screen: platform code under `Platforms/iOS/CarPlay` resolves the
  app's services from `IPlatformApplication.Current!.Services` (here: `ObdSession`).
- Setup: `<CustomEntitlements Include="com.apple.developer.carplay-driving-task" Type="Boolean" Value="true" />`
  in the csproj; a `UIApplicationSceneManifest` in Info.plist with a `CPTemplateApplicationSceneSessionRoleApplication`
  scene; `AppDelegate.GetConfiguration` routes `CarTemplateApplication` sessions to a
  `CarPlaySceneDelegate : CPTemplateApplicationSceneDelegate` (plus a `SceneDelegate : MauiUISceneDelegate`).
- **Driving task entitlement** → templates only. Plan: `CPInformationTemplate` (two columns) with
  Speed · Coolant · Fuel · Range · Outside, refreshed from the session on the main thread; HOT warning
  as an item / alert. Realistic to get approved.
- **carplay-maps entitlement** → `DidConnect(scene, controller, UIWindow window)` hands over a full
  window: any view, so our MAUI Graphics gauges could draw there (like the Android Auto surface).
  Apple grants it to map / navigation apps; a gauge-only dashboard is likely refused. Prototype in
  the iOS Simulator (I/O → External Displays → CarPlay) before asking.
- Even testing on a real iPhone needs the entitlement granted by Apple (no equivalent of Play's
  internal testing track).

## Related

- CarKit.Maui (early beta, LinkedIn Nov 2026): C# library for CarPlay + Android Auto templates
  (media, messaging, navigation). Helps with code, not with Apple's permission.
- ESP32 round display (Elecrow CrowPanel 2.1" / Waveshare 1.8" knob): BLE only → needs the BLE
  sender in the phone app (Shiny.BluetoothLE.Hosting).
