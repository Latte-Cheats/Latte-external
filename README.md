# Latte External — Coffee & Copper

Launch `Latte.exe` from this folder. All source files, theme resources, build scripts, test sources, and the finished executable are included here. The previous version is preserved in `backup-v1/`.

## Normal use

1. Start `Latte.exe`. It waits quietly in the system tray; it has no taskbar or Alt+Tab window.
2. Open Roblox **Player** and bring its game window to the foreground. Studio does not activate this overlay.
3. A Latte loading card appears, followed by the menu over the Roblox client area.
4. **Delete** hides or restores the menu. The title-bar minus button hides it too. The tray menu provides an alternative if Delete is reserved by another program.
5. Switching to another app, minimizing Roblox, or closing Roblox hides the overlay. Returning to Roblox restores it unless you manually hid the menu. After Roblox closes, Latte waits for the next session.
6. Exit using the menu's **×** or **Exit Latte** in the system tray.

This is a separate transparent Windows overlay above Roblox. It is not embedded in the Roblox process. It uses public process names and window metadata to find the client area; it does not access game memory, inject code, hook graphics, or implement gameplay features. All cheat-labelled controls are cosmetic and change only local UI preferences. The character preview is a local 3D classic block avatar. Drag to rotate, scroll to zoom, or use the buttons. ESP player, box, name, health, skeleton, distance, weapon label, style and enemy-color controls update this local model preview. The sample enemy has a fixed demo health of 82 and distance of 42 m.

Use Roblox in windowed or borderless fullscreen mode. Windows compositing may not show this overlay over exclusive fullscreen. The menu scales to the Roblox client area; small game windows make the controls smaller. While the menu is open, it receives mouse input; hide it with Delete to interact with the game normally.

## Design

The native menu follows the supplied reference: coffee background, copper outlines and gradients, dashboard cards, left navigation, cup artwork, character preview, and live log. Only discrete logo/cup artwork is cropped from `reference/theme.png`; all controls and labels are native editable WPF elements. Log messages describe actual UI lifecycle events.

Figma layout study: https://www.figma.com/design/ssa1uegnO9XxcHl9QgbNaD

The editable Figma layout uses local reusable module and navigation components and copper color tokens. Figma did not offer Segoe UI, so the study uses Inter as a substitute; the Windows application uses Segoe UI. `reference/figma-layout.png` is the study export. The native application includes the detailed interactive controls and source artwork.

## Files and rebuild

- `Program.cs` — application entry point and single-instance handling.
- `MenuWindow.cs` — menu layout, cosmetic controls, loading card, profiles, artwork preview, UI verification.
- `Theme.xaml` — native WPF templates for copper buttons, toggles, sliders, checkboxes, and dropdowns.
- `OverlayHost.cs` — Roblox window detection, foreground policy, client-area tracking, tray icon, and Delete hotkey.
- `Latte.csproj`, `app.manifest`, `Build.ps1` — build configuration.
- `data/preferences.json` — automatically saved settings; `data/profile.json` — manually saved profile.
- `tests/OverlayLifecycle/` — simulated game window and integration test source.

Run `Build.ps1` with the .NET 10 SDK installed to rebuild. It publishes a self-contained Windows x64 executable and copies it to `Latte.exe` in this folder. No .NET installation is needed to run the finished executable. Close Latte before rebuilding.

## Verification

`Latte.exe --smoke-test` verifies all six pages, local toggle/slider/dropdown updates, profile roundtrip, loading/dashboard rendering, and 32 visibility policy combinations. It restores existing preferences and exits, writing `smoke-test.txt`, `preview.png`, and `loading-preview.png`.

`Latte.exe --preview` opens the menu without Roblox for design review only. Normal double-click launch uses Roblox detection.

For the lifecycle integration test, build `tests/OverlayLifecycle/OverlayLifecycle.csproj`, then run the resulting `RobloxPlayerBeta.exe` with the full path to Latte.exe as its argument. The harness is explicitly a simulated Roblox-named process. It checks invisible waiting, taskbar exclusion, detection, client-area tracking, the Delete message handler, focus loss/return, minimize/restore, and game closure. See `lifecycle-test.txt` for the result. It briefly shows test windows and closes them afterward. This verifies Windows lifecycle behavior, not compatibility with the actual Roblox Player or physical keyboard input.

Live Roblox verification remains outstanding because Roblox was not running during this build.

3D preview source: `CharacterPreview.cs`. Example screenshots: `preview-3d-clean.png`, `preview-3d-esp.png`, and `preview-3d-rotated.png`. The avatar is a locally constructed classic block model, not an imported Roblox account avatar.

The menu is centered and capped at 1100 × 644 Windows display units, shrinking further for smaller game windows. The avatar uses classic head/body meshes from the locally installed Roblox client, with a local hoodie outfit and custom hair. Mesh files are in `assets/avatar/`; Roblox retains ownership of these character assets. No online avatar login is needed at runtime.
