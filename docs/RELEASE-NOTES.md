# Release notes

This update replaces the earlier cosmetic-only External build with the current external gameplay modules.

- Adds live player ESP and camera aim, external movement controls, and free camera.
- Fixes fly using Humanoid state suspension/restoration, root-velocity control, and a dedicated high-resolution worker clock.
- Updates paired walk-speed fields gradually and restores them on disable. Server kick prevention is not guaranteed.
- Fixes brief action-key input capture and the startup notice that could block menu interaction.
- Repairs three corrupted PNG resources in the repository and checks all 17 PNG resources before publishing.
- Retains existing account, licensing, remembered-device, and update checks. All gameplay toggles start off.

Live Baseplate checks covered bounded flight, camera aim, free-camera rendering, combined flight/noclip, speed-field changes, and restoration. Full results and reproducible checks are attached in GAMEPLAY-INTEGRATION.md.

Known limits: silent aim is unimplemented; time-of-day rendering is unresolved; Terrain geometry is unsupported. Surface click TP, weapon firing/hit registration, actual walking speed, rendered lighting, and every game-specific behavior are not fully verified. This release does not claim that all advertised controls work in every Roblox experience.
