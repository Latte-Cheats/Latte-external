# Latte project instructions

The user authorizes keeping Latte-Cheats/Latte-external on GitHub updated after each requested code change so launcher users receive verified builds. Follow this release workflow during future work on this project:

1. Inspect the existing source and preserve launcher, licensing, account, updater, and settings contracts.
2. Implement and run the relevant local checks. Record actual verification and remaining limits in docs/GAMEPLAY-INTEGRATION.md and docs/RELEASE-NOTES.md; do not claim target compatibility from synthetic checks.
3. Commit the complete source change to the repository, including module registration and all required build/test files. Exclude local account/session files, preferences, credentials, binaries, diagnostics, and scratch experiments.
4. Push to main through the authorized GitHub connection. Its release workflow selects a version newer than the latest release, tests and builds both apps, verifies draft asset hashes/sizes, and publishes the release.
5. Wait for that workflow, fix failures, then verify the Supabase update feed and downloaded asset hashes before reporting that launcher distribution is available. Failed or incomplete publication must be stated explicitly.

Supabase licensing project: jbwugolhefouvvsjdoja. Its latte-updates function reads the latest private GitHub release; no release-table edit is needed for this path. The separate fgvsdkgmwhbqticvyppm project is the website/catalog/support backend. Product feature settings are local ControlSettings preferences, not licensing database grants. Do not change accounts, entitlements, promotions, or database access merely to publish an app update.
