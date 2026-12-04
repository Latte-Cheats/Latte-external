# Christmas access — release 3.0.0

Current release notes and deployment rules: CHRISTMAS-RELEASE.md. API version 3 supersedes version 2 below.

# Latte launcher — implementation and release status

## Security update — 3 December 2026 / release 2.2.0

The production licensing API requires version 2 signed device challenges. Both the launcher and app must be updated together. Unsigned older clients are rejected by the service. DeviceIdentity.cs creates a non-exportable Windows CNG signing key, preferring the TPM provider and using Windows software key storage if TPM creation is unavailable. Supabase binds the public key to the licensed account. A copied executable/device-ID string without the registered private key cannot authorize protected API operations. This is not remote TPM attestation or a guarantee against patching local application code.

Apply backend/schema.sql for a new database, then backend/device-proof.sql. Deploy backend/index.ts together with backend/proof.ts. Never deploy backend/legacy-index.ts; it is retained only as historical source. For an existing project only the additional device-proof.sql schema is needed. It preserves issued license keys, account IDs, existing device cooldowns and preferences. First enrollment of an existing account uses the remembered device binding; subsequent changes to the registered key require the weekly cooldown.

A challenge is bound to the account, Auth session, action, device ID and proposed public key, expires in two minutes and can be consumed once. The API verifies the request signature before the transaction consumes it. Sensitive operations also verify that the Auth session still exists. Unlicensed, expired or revoked accounts cannot launch/download/renew. The app closes on renewal failure without waiting for a message-box acknowledgement.

Manual licenses remain the entitlement source by owner choice; NULL expires_at means a lifetime license. The server does not independently verify payments. Enable leaked-password protection in Supabase Auth if your plan supports it; it remained disabled at review time. No code-signing certificate or remote hardware-attestation service is configured.

Focused CNG, SQL, production API, and real download/hash/uninstall/reinstall checks passed. A direct source review was performed; the Codex Security managed scanner did not complete, and there was no independent audit or physical second-PC test. Local software is still potentially patchable. See backend/test-device-proof.sql, tests/LauncherChecks/SecurityLocal.cs and SecurityApi.cs for regression checks.

The source and self-contained Windows x64 executables are in this folder. Build Latte using Build.ps1; build the launcher using launcher/Build.ps1. The private GitHub repository holds source, never passwords or customer records.

## Account and licensing

Supabase Auth stores email/password credentials using its managed password hashing. The launcher does not store passwords. Windows DPAPI protects the refresh token for the current Windows user. Email verification and recovery screens accept six-digit Supabase codes. Usernames are display names; email remains the sign-in identifier.

Backend schema.sql and index.ts are deployed to the Latte Exeternal project. The edge function validates the bearer token with Auth and requires email confirmation. Its database RPC is callable only by service_role. All licensing tables have RLS enabled with no client policies, intentionally denying direct client access. No service key is shipped in either executable.

License keys should be generated from 32 cryptographically random bytes (256 bits); store only SHA-256 of the uppercase key in latte_licenses. Redeeming binds the key to a single account. All attempts, including failed keys, incur a server-enforced one-minute cooldown. The cooldown survives application restart. Device binding uses a hashed Windows installation ID and Windows username; this is a sharing deterrent and can be spoofed by someone controlling their computer.

Device changes have a seven-day server cooldown. A two-minute server lease blocks concurrent sessions. Latte renews every 40 seconds and closes on renewal failure. The compiled Release app requires activation even when passed preview/debug arguments. Debug builds retain development previews. Copying the executable does not copy a valid DPAPI-protected session to another Windows account or device.

## Installation

Private Supabase Storage holds the release; the authenticated API authorizes the license and device before returning a URL valid for 60 seconds. Download verification compares SHA-256 with server release metadata before replacing the installed binary. No code-signing certificate is configured yet.

Installs to %LOCALAPPDATA%/Latte/Application with a desktop shortcut targeting %LOCALAPPDATA%/Latte/Launcher/LatteLauncher.exe. These are ordinary visible application folders. The launcher registers a current-user daily cleanup task and login cleanup. Only Latte's Application folder is removed after 30 days without using Latte; account credentials, user preferences and launcher remain. A powered-off computer is cleaned at the next login or launcher start. Cleanup does not remove a running Latte process. Uninstall asks for confirmation. Scheduled task availability depends on Windows policy; login/start cleanup remains available.

## Required before public sales

1. Configure custom SMTP in Supabase Auth. The default sender cannot deliver unrestricted public signup emails.
2. Enable email confirmation, set OTP length to 6 and short expiry, and update Confirm signup and Reset password email templates to include {{ .Token }}. Require strong passwords and enable available abuse protection/rate limits. Test actual email delivery and expired/reused codes with a real mailbox.
3. Issue purchased keys manually using the template below, or connect a verified payment webhook. No payment provider or automatic subscription billing is connected. The current entitlement is an assigned valid license, not a verified payment event.
4. Configure code signing, customer support/recovery and review terms before distribution. Neither hardware binding nor client licensing makes a local desktop app impossible to modify.

Admin-only SQL template (replace placeholder; do not commit generated keys):

    insert into public.latte_licenses(key_hash,expires_at)
    values(encode(extensions.digest(upper('YOUR-256-BIT-RANDOM-KEY'),'sha256'),'hex'),null);

Revocation uses latte_licenses.revoked=true. Use evidence and review for redistribution disputes; the software does not claim to detect intent. Do not store passwords, license plaintext, SMTP credentials, refresh tokens or customer records in GitHub.

## Verification

Both Release projects compiled. backend/test.sql executes in a rolled-back transaction and exercises direct-access denial, invalid key rejection, minute cooldown, redemption, key reuse, device cooldown, wrong-device download, concurrent sessions, wrong lease, renewal and revocation. Supabase security advisor returned informational notices only for intentionally policy-free tables. launcher-preview.png is an actual WPF render of the sign-in screen. Figma access reached the Starter tool quota; a launcher canvas could not be completed there.

Live synthetic signup-code verification, authenticated activation, private multipart download/hash and session checks also passed. See LAUNCHER-TEST-RESULTS.md for tested behavior and remaining gaps. The owner will configure SMTP. Full signup-email/reset-email and install/launch/uninstall testing with a real customer remains pending email setup and license issuance. No claim of universal security or complete production readiness is made.
