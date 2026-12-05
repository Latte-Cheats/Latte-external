# Release notes

This update adds silent aim, off by default and gated at runtime.

- Silent aim redirects the game's mouse position (MouseService.MousePosition) to the chosen target while you fire, then restores your cursor. Options: Hit Scan or Closest mode, FOV, hit chance, Head/Torso/Random bone, Wall Check, Visible Check, Prediction and Auto Shot with its own hold key (silent.key, default Mouse 2). Team check follows the Aim Assist team setting.
- The mouse-field offset comes from the supplied layout dump and was not confirmed on a live client. Nothing is written until the field is seen tracking your cursor (settled samples, constant offset, 40 px of travel). In a mouse-locked game, calibrate once with the mouse unlocked over the game window. The status line reports each gate.
- Preserves per-game profiles, camera aim, ESP, free camera, flight, trigger, licensing and update integrations.

Verification: standalone calibration and selection tests passed locally (filters, bone and mode behavior, prediction, non-finite rejection) alongside the existing module and gameplay checks. Silent aim has not been run against Roblox. Whether a given game reads this field, whether the engine rewrites it between updates, and whether a server accepts the shot are unmeasured. Wall Check cannot see Terrain or exact mesh/union geometry. Prediction uses an uncalibrated 0.06 s lead and does not model latency.

Known limits remain: rendered time-of-day changes and Terrain geometry are unresolved, and trigger weapon behavior is unverified. This release does not claim every control works in every Roblox experience.
