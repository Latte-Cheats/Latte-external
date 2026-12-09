# Latte External

Latte is a Windows x64 C#/.NET 10 application with a WPF menu and a native click-through HUD. Gameplay modules use external Win32 process reads/writes and desktop input. The adapter accepts only Roblox client version-a6be0dc9d0dd480e.

## Build and run

From the repository root, with .NET SDK 10.0.404 installed:

    .\external\Build.ps1
    .\external\Latte.exe

The published EXE is self-contained. Release startup uses the existing license and update checks. Delete toggles the menu; End pauses/resumes gameplay and HUD features. Settings auto-save separately for each Roblox PlaceId and restore on rejoin/restart. New games begin with features off. Flight remains armed until F is pressed; held inputs and runtime latches do not auto-resume.

## Modules

- GameplayModule: state acquisition, aim hold/toggle, trigger scheduling, movement, cleanup and feature dispatch.
- HighResolutionTicker / InputEdges: coalesced gameplay updates on a dedicated STA worker, a native 4 ms clock, and buffered configured key/mouse edges. Fly suspends/restores Humanoid state and controls root velocity rather than rewriting body transforms.
- GameMemory / GameLayout: pinned fields, bounded reads/writes, instance and camera validation.
- SceneReader / SceneSampler: bounded, cancellable background acquisition of part bounds, dropped Tools and standard ProximityPrompts. Snapshots expire after 350 ms. Incomplete scans cannot establish visibility or authorize a teleport.
- SceneGeometry: oriented-box casts, conservative part-bound occlusion and landing clearance. Mesh/union bounds are not accepted as exact teleport surfaces. Terrain geometry is unsupported.
- FreeCamera / RawMouse: detached camera pose, relative mouse input, mode/transform restoration. Arm free camera, press V, move with I/K (forward/back), J/L (left/right), U/O (up/down); hold RMB to look, or use arrow keys. These bindings avoid the default WASD avatar controls.
- UtilityActions: standard prompt key/hold-duration input and a focused-window idle nudge after 60 seconds without input. Custom interaction systems are not automatically supported. Prompt key mapping currently supports letters, digits and basic control keys; unsupported enum values are skipped.
- LocalHudModule / EspDrawing: player and dropped-Tool ESP, FOV circle, crosshair, watermark, HUD FPS, configured keys and pause indicator.

Version 3.1.20 adds per-game profile persistence, single-source action keys, timed trigger input and a bounded mid-air jump controller. Version 3.1.19 included live Baseplate checks for flight ascent/hover/sideways movement and restoration, camera aim, free-camera projection, combined flight/noclip, and speed-field consistency/restoration. Actual walking speed and prevention of server kicks remain unverified. Version 3.1.21 added silent aim behind a runtime mouse-field calibration gate and, later, a magic bullet projectile redirector plus an experimental DLL-injection path (manual-mapped LatteCore.dll, a raycast VEH hook) meant to back silent aim invisibly. Time storage is measured, but rendered lighting invalidation is unresolved; its control remains disabled. See ../docs/GAMEPLAY-INTEGRATION.md for exact results and remaining limits.

Silent aim, magic bullet and the DLL-injection path (LatteCore.dll, ManualMapper, CoreBridge, the pattern tuner/feed/bridge) have been removed. Latte no longer injects into or maps any code into the Roblox process; all gameplay modules are ordinary external Win32 reads/writes.

## Standalone checks

    dotnet run --project tests/ModuleChecks/ModuleChecks.csproj
    dotnet run --project tests/GameplayChecks/GameplayChecks.csproj
    dotnet build external/Latte.csproj -c Debug
    .\external\bin\Debug\net10.0-windows\Latte.exe --smoke-test

The gameplay checks use self-owned process memory, constructed instance trees, synthetic cameras and an input test double. They do not prove target compatibility or actual Windows input delivery. GUI checks use a standalone menu and HUD. --smoke-test and --preview are Debug-only; they are not available in the published Release binary.

The local 3D avatar is a menu preview and is separate from live gameplay state.
