# Latte External 3.1.19 — verification

Updated 5 December 2026. This report supersedes earlier reports. The project was modified in place; no public release was published. The feature set is not completely verified.

## Fly

Replaced repeated whole-body position writes with root-velocity control and a persistent position anchor. Flight saves and suspends Humanoid EvaluateStateMachine, sets PlatformStand, and restores both on disable, pause, focus loss, shutdown, or a supported identity transition. Excessive anchor divergence stops writes. Movement is camera-relative; diagonal input is normalized.

A dedicated STA worker and a 4 ms high-resolution waitable timer keep gameplay independent of WPF rendering. Pending ticks are coalesced. The native timer is stopped when unused and joined/disposed on shutdown. The API is documented at https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw .

Observed in live Roblox Baseplate, place 123974602339071:

- Final five-second feature-path check: ascent 2.849 studs; hover drift 0.188 studs; sideways displacement 0.941 studs; 700 controller samples. Original Humanoid state and root velocity restored.
- Running application: F activated flight; Space and W pulses changed height and forward position. Forty hover readings across four seconds spanned 0.1951 studs. Sampled update intervals were approximately 4–9 ms.
- F disabled flight. Subsequent live reads showed EvaluateStateMachine=1, PlatformStand=0, near-zero root velocity, and normal ground height.

Earlier whole-body translation and velocity-only attempts failed and are not the final flight implementation. These bounded checks do not certify every speed, obstacle, game script, or server.

## Speed

The supplied Humanoid layout contains WalkSpeed at object-relative 0x1c8 and a second speed field at 0x39c. Both read 16 in the named client. The feature now validates their initial consistency, ramps toward the requested multiplier at 8 studs/s per second, updates both, and restores both. If the game changes the primary value unexpectedly, the feature stops rather than repeatedly overwriting that change.

The live feature-path check reached 17.600/17.600 from 16/16 at 1.1x and restored the originals. Actual walking speed and prevention of server kicks remain unverified. No universal kick-prevention claim is made.

## ESP and camera aim

The actual native HUD was observed over live avatars: boxes, names, health bars, skeletons, and distance labels. Local avatar exclusion, viewport following, and a 90-degree FOV projection were observed. Missing weapon information is shown as Unknown.

Camera aim's Instant mode was tested against a live avatar: rendered head projection remained within 10 pixels of the crosshair in 119/119 measured samples, best error 0.000 pixels. No shots were fired. Hold/toggle input, smoothing modes, team/sticky filtering, and conservative part-bound visibility are implemented; custom game teams/health/hitboxes are not automatically resolved.

## Other live checks

- Free camera: 2.000-stud peak camera displacement and 24.839-pixel change in rendered local-avatar projection. Original camera pose/type restored. In the running application V/I input was acquired.
- Flight plus noclip: local-body collision bits cleared; controlled downward motion penetrated a block floor by 0.614 studs. Collision bits, original root position, and Humanoid state were restored. Noclip alone did not make the standing Humanoid fall through its floor; walking through walls remains separately unverified.
- Fullbright, fog, shadows, and FOV: property readbacks and restoration passed. FOV rendering was observed. The separate lighting-preview attempt encountered Roblox's idle-disconnect dialog, so rendered lighting changes remain unverified.
- Scene scan: complete, 289 parts, 102 exact blocks, zero dropped Tools, zero standard prompts, Terrain present; 5 ms in that sample. Earlier maps had different counts.
- Input capture: an own-window test recorded keyboardEvents=1 and mouseEvents=1 while pollingEdges=0 for the same short pulses. Dedicated passive input capture now preserves configured action edges and forwards all input.
- Startup no longer blocks the menu behind a modal ready notice. Release licensing/updater remain enabled. Version is visible in the menu.

Roblox later displayed an idle timeout (error 278), explicitly stating 20 minutes idle. This was not reported as a movement enforcement kick. The controller's Reconnect click did not activate it; a manual reconnect was requested. Anti-AFK was not enabled in the test profile.

## Implemented but incompletely verified

Surface click TP casts the current cursor ray against a fresh complete scene, accepts supported exact block surfaces, checks slope/clearance and identity, and performs one bounded root-motion write. It no longer rewrites all body transforms. End-to-end cursor-to-destination behavior and server acceptance remain unverified.

Trigger input, infinite jump, standard ProximityPrompt auto-interact, dropped-Tool ESP, Anti-AFK, capture exclusion, profiles, and HUD controls are implemented. Standalone coverage is not proof that every game consumes the generated input. Infinite jump is suppressed during flight to avoid conflicting velocity commands. This Baseplate had no standard prompts or dropped Tools in the observed scan and no weapon for hit-registration tests.

Terrain and exact mesh/union geometry are unsupported. Incomplete/stale scenes cannot authorize visibility or teleport actions. Custom game interaction/loot/weapon systems require their own integration.

## Unfinished features

Silent aim is not implemented. No measured RIVALS/Hypershot shot-direction or hit-registration path is available. Its toggle remains disabled. Camera aim is a separate feature.

Time of day remains disabled. The supplied Lighting+0xb0 value is an integer number of microseconds since midnight, not a float/double: 50,400,000,000 represented 14 h. A controlled 22 h write read back 79,200,000,000 but left the measured sun vector and visible lighting unchanged; renderer invalidation remains unresolved. The original value was restored. No guessed renderer flag was written.

## Pinned target and architecture

- External C#/.NET 10 WPF/Win32, Windows x64; ordinary process memory reads/writes and desktop input, no injected module.
- SDK 10.0.404 via global.json.
- Roblox folder build version-a6be0dc9d0dd480e; client file version 0.749.0.7491426; PE image size 156057600 bytes. Startup validates these values.
- Build-dependent values are centralized in GameLayout and checked against external/reference/memory-layout-a6be0dc9d0dd480e.json. Source agreement alone does not validate runtime semantics.
- Scene acquisition uses a separate cancellable reader: 16384 instances, 8192 parts, 250 ms capture budget, 350 ms freshness limit.

## Reproduce

From the repository root, using PowerShell:

    .\external\Build.ps1
    dotnet run --project tests/ModuleChecks -c Release
    dotnet run --project tests/GameplayChecks -c Release

Explicit live checks write to the local avatar/camera and must run one at a time with Latte closed, the named Baseplate joined, and the avatar stationary:

    dotnet run --project tests/GameplayChecks -c Release -- --live-flight --place 123974602339071
    dotnet run --project tests/GameplayChecks -c Release -- --live-speed --place 123974602339071
    dotnet run --project tests/GameplayChecks -c Release -- --live-noclip --place 123974602339071
    dotnet run --project tests/GameplayChecks -c Release -- --live-aim --place 123974602339071
    dotnet run --project tests/GameplayChecks -c Release -- --live-camera --place 123974602339071

Read-only checks: --live-read, --live-scene, --live-benchmark, --physics-graph. Diagnostic mutation probes are not feature compatibility tests. Failed historical experiments were archived in the chat's work directory.

Normal controls: Delete menu, End pause/resume, F flight after arming, Space/Ctrl vertical flight, WASD horizontal flight, Mouse 3 surface TP, Q aim toggle, Mouse 5 aim hold, Mouse 4 trigger hold. Free camera: arm, V toggle, IJKL/UO move, arrows or RMB look. All feature toggles start off; explicitly loading a saved profile may enable its settings.
