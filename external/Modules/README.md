# External module integration

Put C# source in `external/Modules/YourModule.cs`.
This project compiles that folder automatically. It does not execute loose scripts,
Luau, Python, downloaded DLLs, or files dropped beside the installed EXE.

1. Copy `ExampleModule.cs` and give the class a unique name.
2. Implement `IExternalModule` in namespace `Latte.Modules`.
3. In `ModuleRegistration.Create()`, add `yield return new YourModule();` before `yield break;`.
4. From the repository root, build with `powershell -File external/Build.ps1`. The rebuilt executable is `external/Latte.exe`.
5. Test a module locally before publishing a release.

## Required contract

| Member | Purpose |
| --- | --- |
| `string Name` | Stable display name for module logs. |
| `Initialize(ModuleContext context)` | Runs once after the menu is built. Read `InitialSettings` immediately, even if the user never opens a settings page. |
| `ApplySettings(SettingsChange change)` | Receives a complete read-only settings snapshot, the changed key IDs, and reason `control`, `profile`, or `reset`. No notification for unchanged values. |
| `Dispose()` | Stop owned jobs, unsubscribe events, and release resources. Called on normal app shutdown and when the module throws. |

`ModuleContext.Username` is the signed-in Latte account's display name.
`ModuleContext.Log(message)` writes to the menu's live log. `Lifetime` is cancelled
on host shutdown. Module callbacks run on WPF's UI thread and must return promptly.
Use cancellation-aware background tasks for lengthy work; do not access WPF controls
from worker threads. Own and stop those tasks in `Dispose()`.
An exception in initialization or a settings callback disables that module and logs
a short message; other modules continue. Async task failures must be handled by the module.

```csharp
public void ApplySettings(SettingsChange change)
{
    bool enabled = change.Settings.Toggle("esp.enabled");
    double range = change.Settings.Number("esp.range");
    string style = change.Settings.Text("esp.style");
    // Apply these values to your own implementation's state.
}
```

## Variables, schema version 2

All 67 current controls are defined in `ControlSettings.cs`, including defaults,
types, choices, and numeric bounds. `Toggle(key)` reads bool values, `Number(key)`
reads doubles, and `Text(key)` reads choices or keybind names. `Values` exposes
the complete read-only string map. Old snapshots do not change after later edits.

| Group | Key suffixes (prepend the group and a dot) |
| --- | --- |
| `aim` | `enabled`, `type`, `fov`, `smooth`, `bone`, `key`, `team`, `visible`, `circle`, `sticky`, `toggle` |
| `silent` | `enabled`, `mode`, `fov`, `chance`, `bone`, `wall`, `visible`, `predict`, `auto` |
| `trigger` | `enabled`, `delay`, `burst`, `key`, `visible` |
| `move` | `enabled`, `fly`, `jump`, `tp`, `speed`, `flight`, `flight.speed`, `noclip`, `teleport`, `infinitejump`, `speed.enabled` |
| `esp` | `enabled`, `players`, `box`, `names`, `health`, `weapons`, `skeleton`, `distance`, `items`, `style`, `range`, `enemy`, `team` |
| `world` | `bright`, `fog`, `shadow`, `camera.enabled`, `fov`, `time`, `free`, `free.enabled`, `free.speed` |
| `misc` | `cross`, `watermark`, `fps`, `keys`, `interact`, `afk`, `size`, `key` |
| `ui` | `streamproof` |

Numeric units match the GUI: aim/silent FOV in pixels, smoothing/chance in percent,
trigger delay in milliseconds, burst in shots, movement speed as a multiplier,
ESP range in displayed meters, camera FOV in degrees, time in hours, crosshair size
in pixels. Keybinds are configuration strings interpreted explicitly by GameplayModule.
`move.fly`, `move.jump`, `move.tp`, and `world.free` are keybind values, not booleans.
`Delete` remains owned by the menu for show/hide. Mouse names are normalized to
`Mouse 1` through `Mouse 5`; keyboard names use WPF `Key` names.

Profile loads normalize values, clamp numeric bounds, reject non-finite numbers,
restore missing defaults, and discard unknown keys. Settings are preferences only;
modules cannot grant entitlement or bypass startup license checks. The existing
stream-proof control still manages capture affinity and the local avatar still
responds to preview settings.

`LocalHudModule` is registered by default and implements the crosshair, account
watermark, configured key list, and HUD render FPS. The native HUD window is
click-through and does not activate or appear in the taskbar. It tracks the public
Roblox client rectangle, stays present when Delete hides the menu, and hides when
Roblox loses focus, minimizes, or closes. Capture exclusion follows stream-proof.
HUD render FPS measures Latte's own composition events, not Roblox FPS. The key
list displays assigned keys; it does not claim the corresponding gameplay features work.

`IOverlayModule.SetViewport(OverlayViewport viewport)` optionally receives physical
screen bounds and visibility from the window host. It runs on the UI thread. A
viewport failure disables and cleans up the failing module, as settings failures do.

The experimental gameplay adapter and its current limits are documented in
`../../docs/GAMEPLAY-INTEGRATION.md`. It uses ordinary external process
reads/writes for a pinned client. No injection, remote script execution, or arbitrary
plugin loader is supplied by this contract.
New settings require adding a catalog definition and a matching GUI control;
registered modules then receive changes through the same contract.

## Checks

`dotnet run --project tests/ModuleChecks/ModuleChecks.csproj` checks validation,
snapshot isolation, defaults, failure isolation, cancellation, and disposal.
The Debug application's `--smoke-test` checks GUI changes, profile/reset events,
native HUD flags, crosshair pixels, disabled HUD transparency, visibility/restore,
and sampling cleanup, and writes `hud-preview.png`.
Release builds retain normal authentication and update checks.

All toggles start off on every application launch, including when the preferences
file contains old enabled values. Slider values and keybinds are retained. An
explicitly loaded named profile can enable controls for that session. The first
reset keeps a local backup in `data/preferences.before-all-off-v2.json`.




## Per-game profile lifecycle (3.1.20)

MenuWindow now uses GameProfiles and a read-only GameContextMonitor to save/load complete settings by PlaceId. New games default off; known games restore their saved settings. SettingsChange carries an optional PlaceId so GameplayModule can reject actions against another game during transitions. Earlier all-off startup instructions are superseded for known game profiles. Runtime flight/aim latches and held input are not persisted.
