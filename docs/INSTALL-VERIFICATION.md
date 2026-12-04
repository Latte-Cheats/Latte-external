# Install/uninstall verification — 2 December 2026

Tested with the saved licensed account against the private Supabase release. Original application files were backed up before uninstalling. Preferences were restored after the successful reinstall, and Latte was left installed and running.

Passed:

- Authenticated release download authorization.
- Uninstall removes the application folder.
- Real multipart download installs Latte.exe with the expected release SHA-256.
- Intermediate byte progress samples increase to 100%, including verifying and installing stages. 100% is emitted only after the verified file is installed.
- Temporary files are removed.
- Desktop shortcut points to the installed launcher with the Latte icon.
- An intentionally incorrect hash is rejected and leaves the installed file intact.
- A second uninstall and reinstall succeed.
- Installed Latte starts, remains running without an activation dialog, and obtains a server session. Database check confirmed one active Latte session.
- Current-user daily cleanup task is registered and Ready.
- Local credential, path containment, expiry, insecure-host and missing-session checks pass.

The tests call the same installer methods used by the UI. A manual click-through test of the progress animation has not been completed. The tests do not change the seven-day device policy or issue additional licenses.

The icon uses equal outer padding within its square at all generated sizes (16–256 pixels).

## Launch feedback and Windows shortcuts

Release 2.1.1 adds an information dialog after launch stating whether Roblox is detected. When Roblox is absent it says "Roblox is not open" and explains that Latte is waiting in the tray. Launching a second copy reports that Latte is already running.

The installer now creates Latte External.lnk in both the desktop and current-user Start Menu Programs folder, targeting the installed app. Both links were created and their targets inspected. Latte Launcher also has its own Start menu link. The app shortcuts are removed on uninstall. Windows Search indexing timing has not been measured.

Release 2.1.1 was uploaded to private storage and activated for future launcher downloads. Its SHA-256 is 800d1bf4fb9f850adb0d5d4fc7c3d7271069b9a1d3674aa0445d95add97061b7. The same executable was installed locally. The new release's launch dialog was not manually dismissed during this check.
