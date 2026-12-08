# Launcher checks — 2 December 2026

PASS: launcher Release compilation; Latte Release compilation (one development-preview unreachable-code warning).

PASS: rolled-back database test covers permission denial, invalid key, minute cooldown, valid redemption, key reuse rejection, seven-day device cooldown, wrong-device download rejection, concurrent session rejection, wrong lease rejection, heartbeat and revocation. No test records were committed.

PASS: live synthetic Auth signup verification code exchange, authenticated edge key redemption, two private signed download URLs, download of both parts and assembled executable SHA-256, lease start, concurrent session rejection and release. The temporary test account and key were removed. The temporary bootstrap endpoint was disabled and configured to require JWT.

PASS: local C# checks for 30-day expiry, pre-expiry retention, Windows DPAPI roundtrip, device hash format, install directory containment, untrusted HTTP download rejection and missing account-session rejection.

PASS: sign-in screen captured from WPF and visually inspected; no clipped controls in the captured default window.

NOT VERIFIED: actual email delivery, signup/recovery email templates, real-mailbox expired or reused codes, end-to-end customer UI activation, installation shortcut/scheduled-task registration, uninstall through the UI, actual 30-day scheduled execution, payment integration or code-signing reputation. SMTP is being configured by the owner. No automated billing provider is connected. Licensing keys may be issued by the administrator using backend/issue-license.sql.

Published app SHA-256: f1e08c0b9d2a6d387a69d9094ea7a66bb481fa097acc9947ad2fe492393199f9.
