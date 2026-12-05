# Latte applications

## External

`external/` contains Latte External source, theme, modules, model assets and local build output.

- Project: `external/Latte.csproj`
- Local executable: `external/Latte.exe`
- Build: `./external/Build.ps1`

## Launcher

`launcher/` contains the launcher source, account/installation interface and artwork. It has many source files; the EXE is the compiled application.

- Project: `launcher/LatteLauncher.csproj`
- Local executable: `launcher/LatteLauncher.exe`
- Build: `./launcher/Build.ps1`

## Common folders

- `shared/`: licensing, device identity and updater code used by both apps.
- `backend/`: server source and database scripts.
- `tests/`: existing verification projects.
- `docs/`, `design/`, `screenshots/`: documentation and visual references. Older reports describe their original build and paths.
- `tools/`: development utilities; historical one-off editing scripts are not part of a build.
- `archive/`: preserved local backups and obsolete artifacts, excluded from Git.

The projects use .NET 10 and target Windows. Run `./Build.ps1` to build both. Each app's build script writes its executable into its own folder. Installed application locations and GitHub release asset names remain unchanged.

Code changes on main use the verified release workflow to build both applications and publish the private release consumed by the launcher's Supabase update endpoint. See docs/DISTRIBUTION.md for the service map and AGENTS.md for the ongoing publication workflow. Feature verification and unresolved behavior are recorded in docs/GAMEPLAY-INTEGRATION.md.
