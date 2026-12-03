# Automatic GitHub updates

Both executables check the `latte-updates` server function at normal startup, before their main UI opens. The server reads the latest non-prerelease GitHub Release from the private `Latte-Cheats/Latte-external` repository. It returns a temporary GitHub release-asset URL and GitHub's SHA-256 asset digest. It never returns its GitHub token. External downloads require a verified account, live Auth session and valid paid/promotional entitlement; the external still enforces its separate device proof at launch.

One server setup step is required: in Supabase project Latte Exeternal, Edge Functions → Secrets, add `GITHUB_RELEASE_TOKEN`, using a fine-grained GitHub token restricted to Latte-Cheats/Latte-external with Contents: Read. Do not paste this token into chat or the client. Until set, the endpoint returns configured:false and the apps continue normally; this is recorded in LocalAppData/Latte/update-status.txt. Private GitHub checks/downloads are not active until that credential is configured.

The private release workflow builds and publishes both executables on relevant main-branch pushes or manual dispatch. Versions are 3.1.<workflow run number>. A source commit alone is not downloaded: only a successfully published release is offered. Both Latte.exe and LatteLauncher.exe must exist in that release with SHA-256 digests.

When newer, the Latte update screen shows download percentage, verifies hash/size, then uses a temporary copy of the current executable to wait for shutdown, atomically replace the file, retain a .previous backup and restart. No downgrade is performed. HTTP, untrusted hosts, wrong sizes and wrong hashes are rejected. Failed checks allow retry or closing; they do not silently bypass an available update. A missing server credential is an explicit provisioning exception, not evidence that GitHub was checked.

Verified locally: version comparison/no downgrade, same-version behavior, HTTPS/host restrictions, digest rejection with old-file preservation, atomic replacement and backup; both Release builds. Live private-GitHub download/restart remains unverified pending server credential and a published release. No code-signing certificate is configured.

Default reference-screen sizes are now approximately 906×651 for sign-in/activation and 1133×821 for account screens, constrained to the display work area. Native recovery forms retain themed scrolling.
