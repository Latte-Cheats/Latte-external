# Latte account email templates

In the Latte Exeternal Supabase project, open Authentication → Email Templates.

| Template | Subject | Body file |
| --- | --- | --- |
| Confirm sign up | Verify your Latte account | confirm-signup.html |
| Reset password | Reset your Latte password | reset-password.html |

Paste the entire matching HTML file into the template body. Save each template. The .preview.html files contain fictional sample data for local viewing; do not paste those versions into Supabase.

The live templates use {{ .Token }} for the one-time code and {{ .Email }} for the recipient. They intentionally direct customers back to the launcher, where signup and recovery codes are verified. The reset email does not change a password by itself.

Enable email confirmation for signups. Configure email OTP length to 6 to match the launcher, and set the OTP expiry in Supabase (for example, 600 seconds). The email uses generic expiry wording so it stays accurate if you change that setting. Configure your SMTP sender separately; these files are email message bodies, not SMTP server settings.

Layouts use presentation tables, inline styles, solid fallback colors, system fonts and no remote images. Rounded corners, the small gradient accent and responsive adjustments vary by email client. Test real signup and recovery messages in the email clients you intend to support after SMTP is configured.

Documentation: https://supabase.com/docs/guides/auth/auth-email-templates
