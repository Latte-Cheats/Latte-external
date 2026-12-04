# Latte launcher visual polish

Figma: https://www.figma.com/design/0EMm9fqobqUxKntt4ZmP71

The Figma file contains editable account/update frames and shared local Button and Account Card components. Open Sans is used there as the available stand-in for Windows Segoe UI. The app retains native Segoe UI text and controls. The generated `latte-ui-reference.png` board guided the copper palette, status-card hierarchy, inset progress and visible sidebar Sign out action; it is a design reference, not the app UI.

Account settings now use native layout instead of the old raster account screenshot, removing outdated Tuesday External labels and making all account text/controls live. Sign out is visible in the account sidebar and license activation view. It uses the existing server logout and DPAPI-session removal flow. No real user account was signed out merely for testing.

The updater uses an inset app/version/progress card with a separate percentage, rounded animated progress, smaller readable labels, and retry feedback. Shared buttons, inputs, password fields and the native signup/recovery screens use the same copper styling.

Validation: both Release builds, existing password/security/update policy regression checks, and rendered previews of account, holiday account, sign-in, signup, verification, password reset and updater screens. The updater screenshot uses synthetic 63% progress and does not simulate a real update. Figma's design was inspected and its action labels corrected before delivery.
