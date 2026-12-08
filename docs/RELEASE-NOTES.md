# Release notes


This update fixes the launcher account form and shows progress while it waits.

- Account form errors (for example a password under 12 characters) were added below the card, out of sight, so Send verification code looked dead. Errors now show in bold and scroll into view.
- A request slower than a quarter second shows a loading overlay with a spinner. The request timeout drops from 25 to 15 seconds, with plain messages for timeouts and no connection. Server-side email delay is unchanged.
- Not run against the live signup service.

## Unreleased: Rage verified strikes

Rage Teleport Strike now checks that each shot really left and really landed instead of clicking on a timer.

- Fires only when the weapon is ready (cooldown, reload and magazine read from the HUD), stays until the magazine counter proves the shot left and the enemy's health proves it landed (up to Verify Stay, default 1200 ms), and clicks again if the weapon did not fire. Strikes are scored only when they leave, so a slow server reply is no longer counted as a miss and a target is only rested when shots actually left and did nothing.
- Auto Reach keeps your eye 2 studs off the head (a ray that starts inside a hitbox does not register it) and tries other standoffs when shots keep leaving without damage. New menu settings: Verified Strikes, Auto Reach, Verify Stay.
- The rage log rolls over at 400 KB to rage-diagnostics.old.log instead of being erased.

Verification: builds and the standalone checks pass locally, including a closed-loop simulation. Not run against Roblox; see docs/GAMEPLAY-INTEGRATION.md for what stays unverified.

## 3.1.22

This update fixes a stall that stopped every feature and smooths camera aim.

- A single failed game-memory read (for example while flight is running, or around a respawn) used to block all gameplay features until a setting was changed. Access now retries after one second on its own. Flight does not resume by itself; press the flight key again. The log says so.
- Camera aim skips errors under about 0.1 degrees so it stops jittering on target, and smoothed modes cap turn speed at about 860 degrees per second so a stale frame or a target swap cannot snap the view. Instant mode is unchanged. The cap is an uncalibrated constant, not tuned in a game.
- Aim Assist has a new Method control, default Mouse. Mouse sends small relative mouse moves toward the target and lets the game turn its own camera, so it no longer fights a game that resets the camera every frame. It paces one correction per game frame, caps each step at 120 counts and learns pixels per count from the observed response, starting from a cautious guess. Camera keeps the old direct camera write. The step rate and gain learning are uncalibrated; they have not been tuned in a game.
- Silent aim is unchanged from 3.1.21 and is still gated on mouse-field calibration. Not run against Roblox.

Verification: builds and the standalone checks pass locally. None of this has been run against Roblox.

## 3.1.21

This update adds silent aim, off by default and gated at runtime.

- Silent aim redirects the game's mouse position (MouseService.MousePosition) to the chosen target while you fire, then restores your cursor. Options: Hit Scan or Closest mode, FOV, hit chance, Head/Torso/Random bone, Wall Check, Visible Check, Prediction and Auto Shot with its own hold key (silent.key, default Mouse 2). Team check follows the Aim Assist team setting.
- The mouse-field offset comes from the supplied layout dump and was not confirmed on a live client. Nothing is written until the field is seen tracking your cursor (settled samples, constant offset, 40 px of travel). In a mouse-locked game, calibrate once with the mouse unlocked over the game window. The status line reports each gate.
- Preserves per-game profiles, camera aim, ESP, free camera, flight, trigger, licensing and update integrations.

Verification: standalone calibration and selection tests passed locally (filters, bone and mode behavior, prediction, non-finite rejection) alongside the existing module and gameplay checks. Silent aim has not been run against Roblox. Whether a given game reads this field, whether the engine rewrites it between updates, and whether a server accepts the shot are unmeasured. Wall Check cannot see Terrain or exact mesh/union geometry. Prediction uses an uncalibrated 0.06 s lead and does not model latency.

Known limits remain: rendered time-of-day changes and Terrain geometry are unresolved, and trigger weapon behavior is unverified. This release does not claim every control works in every Roblox experience.
