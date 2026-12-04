# Current interface

## Latest changes

The sidebar's version/overlay-mode line and Config About card have been removed. Misc now places Movement at the top left, HUD & Utilities at the top right, and Capture privacy directly below Movement using independent columns.

**Misc → Capture privacy → Stream proof** requests Windows `WDA_EXCLUDEFROMCAPTURE` for Latte's own window. The preference is saved locally and reapplied when the window starts or a profile loads. If Windows rejects it, the switch returns to off and the app reports that capture exclusion is unavailable.

The smoke test verifies native enable/readback/disable with `SetWindowDisplayAffinity` and `GetWindowDisplayAffinity`, then restores the previous setting. No specific OBS or streaming application was tested. Support depends on the recording app and capture path. [Microsoft API documentation](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity).

`preview-misc.png` and `preview-config.png` show the updated pages. Stream proof is off by default.

The menu now uses responsive WPF layout with native text sizes. It no longer scales an entire fixed canvas down, and the floating copper strip has been removed from the top bar.

- Drag the title bar to move the menu.
- Drag any edge or corner to resize its width and height independently.
- The minus button minimizes to the system tray. Delete restores the menu while Roblox is active.
- The square button fits the available Roblox window; click it again to restore the chosen dimensions.
- Position and size are saved in `data/window.json`. The menu remains within the Roblox client area.
- At smaller sizes, the center scrolls to preserve readable text. The Delete key and cosmetic ESP controls remain available.

The avatar now uses the user-supplied `roblox-bacon-hair.glb`, copied to `assets/preview/`. Its original meshes, skin pose, UVs, and diffuse texture are imported together. `tools/import_preview_glb.py` generates the local WPF mesh data, using numpy installed in `tools/python-deps/`. The original file is preserved. See `assets/preview/ATTRIBUTION.md` for the model's embedded credits and license.

Earlier catalogue assets and preparation scripts remain in the source folder for history, but the executable uses the supplied GLB-derived model. Runtime uses only packaged local resources and does not require avatar sign-in. Rotation, zoom, and cosmetic ESP options continue to apply to the preview.

The current implementation lives in `MenuWindow.cs`, `CharacterPreview.cs`, `Theme.xaml`, and `OverlayHost.cs`. Build using `Build.ps1`. The executable and all source remain in this folder.

The smoke test checks the pages, cosmetic control state, profile loading, and renders the character with and without ESP. It also exports `preview-compact.png` and `preview-wide.png` to review different window dimensions. Native drag and edge resizing use Windows window operations; physical mouse gestures have not been independently exercised in this build.
