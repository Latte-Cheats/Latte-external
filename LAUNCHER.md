# Latte launcher — implementation and release status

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
