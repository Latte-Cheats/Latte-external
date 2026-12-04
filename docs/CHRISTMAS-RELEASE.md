# Latte 3.0 — launcher and Christmas access

The launcher now uses native editable controls for the reference-based sign-in, activation, account, holiday-offer and holiday-account screens. The Christmas artwork is cropped from the supplied references. Preview mode renders synthetic examples and cannot authorize a download or account change.

Campaign: `christmas-2026`, from **1 November 2026, 00:00 Australia/Sydney** to **1 January 2027, 00:00 Australia/Sydney**. This is a fixed campaign, not two months from the claim date. Claiming again cannot extend it. Future annual campaigns require an explicit database entry.

Supabase determines eligibility and expiry. The app requires signed device challenges, a verified Auth account, a live Auth session and an active entitlement. Status, download, launch and heartbeat all reject expired promotional access. A valid paid manual license takes priority and does not trigger promotional cleanup. Revoked licenses cannot gain access through the offer.

The running app calculates its deadline from server time and an elapsed-time clock, checks for paid conversion at expiry, and closes if access has ended. The launcher cleanup helper rechecks entitlement online before removing the installed application and its shortcuts. Login/daily cleanup and opening the launcher also check for expiry. An offline or switched-off computer cannot be remotely erased: access remains blocked and cleanup runs when the computer can verify its state. Account credentials and the launcher remain so users can activate a paid license.

For a new database apply `backend/schema.sql`, `backend/device-proof.sql`, then `backend/holiday.sql`. Deploy `backend/index.ts` plus `backend/proof.ts`; API request version is now 3. Update both executables together. Release 3.0.0 is stored in the private release bucket in two parts and checked with SHA-256 before installation.

Verified 3 December 2026:

- Both Release builds succeeded (the app retains one pre-existing unreachable debug-code warning).
- SQL rollback tests: fixed Sydney deadline, repeated claim, expiry rejection for status/start/download/heartbeat, paid priority, revocation, closed campaign, and client privilege restrictions.
- Staged and production API: valid paid/device proof, nonce replay, action signature binding, copied device ID rejection, unsigned client rejection and private download authorization.
- Local: DPAPI roundtrip, stable device ID, TPM-backed non-exportable key, request signing, untrusted URL rejection and unauthenticated download rejection.
- Real private download/uninstall/reinstall: intermediate percentages increased to 100%, installed SHA matched, tampered hash preserved the installed app, shortcuts were created, and the installed app remained running after launch.
- Five WPF screenshots were rendered from the actual launcher. Preview data is synthetic. Email delivery remains dependent on the owner's SMTP configuration.

The actual January expiry has not elapsed during this test. Server expiry was simulated in a rolled-back transaction; the cleanup uses the same uninstall routine exercised above. This is not a guarantee against modifying local executable code or a completed independent security audit.
