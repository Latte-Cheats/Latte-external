# Folder organization — 5 December 2026

- External source and existing local executable: `../external/`.
- Launcher source and existing local executable: `../launcher/`.
- Shared licensing and update code remains in `../shared/`.
- Server source and tests remain in `../backend/` and `../tests/`.
- Previous local backups and obsolete artifacts are preserved in `../archive/`.

Updated project resource paths, linked shared code, affected test paths, build output paths, and GitHub Actions project paths. The root Build.ps1 builds both applications. Desktop/Start menu shortcuts already target installed files under the user's AppData, so no shortcut change was needed.

Validation: both local Debug builds passed; local module and launcher checks passed; External GUI smoke checks passed; relocated gameplay test project compiled. The separately reconstructed GitHub snapshot passed both Release builds and its module/launcher checks. External Release has its existing unreachable Debug-only preview warning.

GitHub layout commit: bc45a467f35fc110d4f7d62f2fb78a172b8989ba. The commit preserves existing remote source and moves it; unpublished local gameplay changes were not uploaded. The commit uses [skip ci] to avoid creating an application update release for this organizational change.

This work verifies project layout and build paths, not live gameplay behavior.
