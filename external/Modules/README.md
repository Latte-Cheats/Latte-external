# External module integration

Put C# source in `C:\Users\Jayden Pan\Latte - Codex\Modules\YourModule.cs`.
This project compiles that folder automatically. It does not execute loose scripts,
Luau, Python, downloaded DLLs, or files dropped beside the installed EXE.

1. Copy `ExampleModule.cs` and give the class a unique name.
2. Implement `IExternalModule` in namespace `Latte.Modules`.
3. In `ModuleRegistration.Create()`, add `yield return new YourModule();` before `yield break;`.
4. Build with `powershell -File Build.ps1`. The rebuilt executable is `Latte.exe` in the project root.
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

## Variables, schema version 1

All 57 current controls are defined in `ControlSettings.cs`, including defaults,
types, choices, and numeric bounds. `Toggle(key)` reads bool values, `Number(key)`
reads doubles, and `Text(key)` reads choices or keybind names. `Values` exposes
the complete read-only string map. Old snapshots do not change after later edits.

| Group | Key suffixes (prepend the group and a dot) |
| --- | --- |
| `aim` | `enabled`, `type`, `fov`, `smooth`, `bone`, `key`, `team`, `visible`, `circle`, `sticky`, `toggle` |
| `silent` | `enabled`, `mode`, `fov`, `chance`, `bone`, `wall`, `visible`, `predict`, `auto` |
| `trigger` | `enabled`, `delay`, `burst`, `key` |
| `move` | `enabled`, `fly`, `jump`, `tp`, `speed` |
| `esp` | `enabled`, `players`, `box`, `names`, `health`, `weapons`, `skeleton`, `distance`, `items`, `style`, `range`, `enemy`, `team` |
| `world` | `bright`, `fog`, `shadow`, `fov`, `time`, `free` |
| `misc` | `cross`, `watermark`, `fps`, `keys`, `interact`, `afk`, `size`, `key` |
| `ui` | `streamproof` |

Numeric units match the GUI: aim/silent FOV in pixels, smoothing/chance in percent,
trigger delay in milliseconds, burst in shots, movement speed as a multiplier,
ESP range in displayed meters, camera FOV in degrees, time in hours, crosshair size
in pixels. GUI keybinds are **configuration strings**, not automatic input dispatch.
`move.fly`, `move.jump`, `move.tp`, and `world.free` are keybind values, not booleans.
`Delete` remains owned by the menu for show/hide. Mouse names are normalized to
`Mouse 1` through `Mouse 5`; keyboard names use WPF `Key` names.

Profile loads normalize values, clamp numeric bounds, reject non-finite numbers,
restore missing defaults, and discard unknown keys. Settings are preferences only;
modules cannot grant entitlement or bypass startup license checks. The existing
stream-proof control still manages capture affinity and the local avatar still
responds to preview settings.

No gameplay integration, input dispatch, process-memory access, injection, remote
script execution, or arbitrary plugin loader is supplied by this contract.
New settings require adding a catalog definition and a matching GUI control;
registered modules then receive changes through the same contract.

## Checks

`dotnet run --project tests/ModuleChecks/ModuleChecks.csproj` checks validation,
snapshot isolation, defaults, failure isolation, cancellation, and disposal.
The Debug application's `--smoke-test` checks GUI changes and profile/reset events.
Release builds retain normal authentication and update checks.
