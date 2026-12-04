# Coordinated startup checks and mandatory updates

Both apps check the latest GitHub release at startup. The launcher restores a saved session, verifies server entitlement and reconciles the installed External before showing its account page. If the signed-in installation owner has no valid paid or promotional entitlement, it stops only the installed External process and removes its files/shortcuts. A different account's installation is not removed. Missing credentials, malformed receipts and network/service failures never count as confirmed loss of entitlement. A signed-out user must sign in before the launcher can verify access.

If External is not running, the launcher installs a newer release with progress. If it is running, ordinary updates wait until its next launch. The running External performs its own mandatory-update checks, so the launcher does not race a second installer against its executable. Each app checks in the background every 10 minutes while open. No extra always-running Windows service was installed.

Default releases are ordinary updates. Classify a big/security release by including `[mandatory]` in its GitHub release notes, or enable the `mandatory` checkbox when manually running the Publish private Latte update workflow. The server returns that flag from the current latest published release. Do not mark a release mandatory until its assets have been published and verified. A subsequent ordinary release does not carry the old mandatory flag automatically.

When a newer mandatory release is found, External hides its menu, stops heartbeats and releases its single-session lease, displays the update screen and restarts. Closing that required-update screen exits the old app. Download errors show Retry and preserve the existing executable. Background network errors retain the current running app; normal server licensing checks still apply. The launcher waits until an installation/account action is idle before updating itself.

The update window uses a custom coffee/copper title bar. Sign-up requires a 3–24 character username using letters, digits or underscores and stores it as the Supabase display name. Sign-in remains email-based; this display name is not an authorization credential or globally unique username.

Session refresh is serialized across local processes to avoid background checks racing refresh-token rotation. Access cleanup rechecks entitlement online before removal.

Validation: both Release builds; mandatory-versus-ordinary policy tests; no repeated update for the current version; missing/failed status does not trigger removal; valid access is preserved; password/binding/integrity tests retained. Updater screenshot is a design preview with synthetic progress. No real customer entitlement was revoked and no mandatory release was pushed solely to test forced removal/update.
