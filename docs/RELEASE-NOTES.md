# Release notes

This update adds per-game settings and fixes action-key and jump/trigger behavior.

- Saves feature toggles, sliders and bindings automatically under data/games/<PlaceId>.json. The matching profile restores on rejoin/restart; other games retain their own settings. Initial migration preserves prior preferences. Transient flight/aim toggles and held inputs are not automatically activated.
- Uses one key-edge source while native capture is running, avoiding duplicate toggles when polling and hook notifications land in different frames. Hiding the menu returns focus to Roblox when the menu owned focus. Arming a movement feature enables its Movement parent; enabling basic ESP supplies its required player controls.
- Adds a bounded jump controller with Humanoid-state ownership and restoration. A measured mid-air test requested the second jump while falling and observed another 8.427 studs of rise.
- Holds trigger presses across game frames instead of submitting down/up in the same instant, with cancellation, physical-button ownership and failure cleanup checks.
- Preserves current camera aim, ESP, free camera, flight, licensing and update integrations.

Verification: standalone module/gameplay/profile/trigger tests and GUI profile-switch/restart smoke checks passed locally. The native hook/GameplayModule key path captured exactly three F edges with its isolated test menu hidden. A live Baseplate flight check measured 2.846 studs ascent, 0.114 studs hover drift and 1.002 studs lateral displacement, with state restored. The complete production menu-to-flight path has not been rechecked. Trigger weapon behavior is unverified in this weaponless Baseplate.

Known limits remain: silent aim is not implemented without a measured weapon shot/hit-registration path; rendered time-of-day changes and Terrain geometry remain unresolved. This release does not claim every control works in every Roblox experience.
