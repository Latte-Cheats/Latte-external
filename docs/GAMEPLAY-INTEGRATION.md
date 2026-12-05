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

Silent aim: see the Silent aim section below. Camera aim is a separate feature.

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

## 3.1.20 update: per-game profiles, action keys, jump and trigger

Per-game settings are now saved atomically in data/games/<PlaceId>.json. A read-only background context monitor obtains PlaceId even while all gameplay features are off. The menu saves the outgoing game, restores the incoming game's normalized profile, and prevents gameplay writes against a different bound PlaceId. New games use disabled-feature defaults; first migration imports the user's prior preferences. Toggle states, sliders, choices and binds persist. Runtime key holds, active flight/aim latches, and in-progress input pulses do not auto-resume. Malformed profiles are backed up and fail closed.

Current prior preferences had move.flight=true while move.enabled=false. First migration enables that required parent, and newly arming movement features automatically enables Movement. ESP arming likewise supplies required player rendering controls. This fixes a configuration route where an armed feature produced no action.

F processing now uses native hook edges exclusively when capture is healthy, retaining polling only as a startup-failure fallback. Previously a delayed hook notification and an earlier asynchronous polling edge could toggle the same press twice. Hiding the menu explicitly returns focus to the game when the menu owned focus. A configured press logs its on/off result, or explains that Movement is disabled.

Infinite jump now owns and restores Jump, PlatformStand and EvaluateStateMachine across the airborne interval, briefly reapplies the requested upward velocity, and releases state on landing stability, timeout, disable, focus loss or shutdown. The measured Baseplate check requested a second jump 5.667 studs above start while falling at -24.663 studs/s, then observed 3.698 additional studs of rise, with a 9.365-stud peak. Earlier velocity-only and state-ID probes failed; no state-ID write remains in the feature.

Trigger now uses a 25 ms owned press rather than sending both button edges in one SendInput batch. Standalone tests verify three complete burst presses, minimum hold duration, early cancellation, physical mouse ownership, and cleanup after blocked input. Actual weapon firing remains unverified.

GUI smoke now covers movement/ESP parent activation, game switching, isolated settings and simulated restart. Profile storage tests cover restart, disabled-state persistence, bindings, numeric values, corruption backup and atomic temporary-file cleanup. After the user restored the desktop, the isolated native-hook test passed: captureRunning=True, menuHidden=True, keyEdges=3, with three separately submitted F presses through the actual GameplayModule.Pressed path. This verifies the hidden-menu hook path, not the full production overlay-to-flight integration. A new bounded live flight check passed: ascent=2.846, hover drift=0.114, sideways displacement=1.002, samples=710; original Humanoid state and root velocity restored. A repeat bounded jump check passed: second request 7.899 studs above start while falling at -17.035 studs/s, added rise=8.427, peak rise=16.326, all owned state restored.

Silent aim is implemented behind a runtime gate but has no live result; see below. Time-of-day renderer invalidation and the previously listed target-specific limits remain unresolved. Publication is of the implemented, tested changes with these limits stated.

## Silent aim (3.1.21)

Mechanism: while the user holds physical Mouse 1 (or Auto Shot's own 25 ms click pulse is down), the module writes the projected screen position of the chosen target into MouseService.MousePosition, so a game that aims from the cursor leaves toward the target. On release it writes the physical cursor back. Games that aim from the camera look vector, or validate on the server from other state, are not affected by this write. No weapon or hit-registration path was measured.

Layout source: MouseService.MousePosition = 188 (0xBC) from reference/memory-layout-a6be0dc9d0dd480e.json, a composed dump; not verified live. Class is found by name among DataModel children. InputObject (232/248) and Player.Mouse (4912) are listed in the dump but unused; InputObject has no Position field in the dump.

Gate: nothing is written until MouseCalibration sees the field track the desktop cursor: settled samples (12 ticks), a constant stored-minus-cursor offset within 1.5 px (x within 4 px, y within 0 to 80 px for a top-bar inset), and at least 40 px of travel. The measured offset is applied to writes. A constant or wild field never calibrates; 60 consecutive mismatches return it to gated. In a mouse-locked game the cursor does not move, so calibration needs one pass with the mouse unlocked (Esc menu) over the game window.

Controls: existing silent.* keys plus new silent.key (Auto Shot hold key, default Mouse 2). Team check reuses aim.team. FOV is measured from the client centre. Hit Scan falls back through head, torso, lower torso and root until the filters pass; Closest tests only the chosen bone. Wall Check needs a complete scene snapshot and cannot see Terrain or exact mesh/union geometry. Visible Check requires the aim point inside the client area. Hit chance is rolled once per hold. Prediction adds root velocity times 0.06 s, an uncalibrated constant; latency and interpolation are not modelled.

Verified by standalone tests only (tests/GameplayChecks/SilentChecks.cs): calibration accept/reject cases, selection, filters, bone and mode behaviour, prediction, non-finite rejection. Built clean with SDK 10.0.404. Not run against Roblox. Unknown until measured in a target game: whether its scripts read this field, whether the engine rewrites it between ticks, and whether the server accepts the shot.

To measure on a build: open a target game, enable only Silent Aim, move the cursor until the status line reports a calibrated offset, fire at a stationary avatar inside the FOV, and read the hit result in the game. If the field calibrates but shots do not follow, the game aims from another source; xref the weapon script's raycast origin and direction inputs (Mouse.Hit, GetMouseLocation, or camera look vector) in ReClass/Dumper-7 and record the measured path here.
