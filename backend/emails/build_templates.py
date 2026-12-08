from pathlib import Path
from html import escape

HERE = Path(__file__).parent
DESIGNS = [
    ('confirm-signup', 'Verify your Latte account', 'ACCOUNT VERIFICATION',
     'Your space.<br><span style="color:#efb16e;">Almost ready.</span>',
     'A fresh start, perfectly brewed.',
     'Welcome to Latte. Enter the verification code below in Latte Launcher to confirm your email address and finish creating your account.',
     'Your verification code', 'Confirm your email in the launcher',
     'Once your email is verified, you can activate your license and manage your installation.',
     'If you didn’t create a Latte account, you can safely ignore this email.'),
    ('reset-password', 'Reset your Latte password', 'PASSWORD RECOVERY',
     'Back to your<br><span style="color:#efb16e;">perfect brew.</span>',
     'Let’s get you back in.',
     'We received a request to reset the password for your Latte account. Enter the code below in Latte Launcher, then choose a new password.',
     'Your password reset code', 'Return to the password reset screen',
     'After the code is verified, the launcher will let you set your new password. Your existing password stays the same until you complete that step.',
     'Didn’t request a password reset? Ignore this email. Never share this code with anyone, including anyone claiming to be Latte support.')
]

def render(d):
    slug, subject, label, hero, subtitle, intro, code_label, step, detail, warning = d
    return '''<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="dark"><meta name="supported-color-schemes" content="dark"><title>SUBJECT</title>
<style>
@media only screen and (max-width:620px){.outer{padding:18px 10px!important}.pad{padding-left:24px!important;padding-right:24px!important}.hero{font-size:34px!important;line-height:40px!important}.code{font-size:30px!important;letter-spacing:6px!important}.top{padding:22px 24px!important}}
</style></head>
<body style="margin:0;padding:0;background-color:#100d0b;color:#f7ecde;font-family:Arial,Helvetica,sans-serif;-webkit-text-size-adjust:100%;">
<div style="display:none;font-size:1px;color:#100d0b;line-height:1px;max-height:0;max-width:0;opacity:0;overflow:hidden;mso-hide:all;">SUBTITLE Use your one-time code in Latte Launcher.</div>
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" bgcolor="#100d0b"><tr><td align="center" class="outer" style="padding:40px 16px;">
<!--[if mso]><table role="presentation" width="600" cellspacing="0" cellpadding="0" border="0"><tr><td><![endif]-->
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="max-width:600px;border:1px solid #725034;border-radius:20px;overflow:hidden;background-color:#1b140f;">
<tr><td class="top" style="padding:24px 38px;background-color:#261a12;border-bottom:1px solid #58402b;">
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"><tr><td style="font-size:24px;line-height:30px;font-weight:700;letter-spacing:4px;color:#f5c38a;">LATTE</td><td align="right" style="font-size:10px;line-height:16px;letter-spacing:2px;color:#c9a581;">COFFEE &amp; COPPER</td></tr></table>
</td></tr>
<tr><td height="4" bgcolor="#b87841" style="height:4px;line-height:4px;font-size:1px;background:linear-gradient(90deg,#67401f,#ffc781,#82502a);">&nbsp;</td></tr>
<tr><td class="pad" style="padding:36px 38px 0;">
<p style="margin:0 0 20px;color:#ddb184;font-size:11px;line-height:18px;font-weight:700;letter-spacing:3px;">LABEL</p>
<h1 class="hero" style="margin:0 0 16px;color:#fff1df;font-size:42px;line-height:48px;font-weight:700;letter-spacing:-1px;">HERO</h1>
<p style="margin:0 0 12px;color:#efb16e;font-size:17px;line-height:26px;">SUBTITLE</p>
<p style="margin:0 0 28px;color:#d4c3b1;font-size:15px;line-height:25px;">INTRO</p>
</td></tr>
<tr><td class="pad" style="padding:0 38px;">
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="background-color:#302015;border:1px solid #b97d45;border-radius:14px;">
<tr><td align="center" style="padding:24px 14px 12px;color:#e9c6a1;font-size:12px;line-height:20px;">CODELABEL</td></tr>
<tr><td align="center" class="code" dir="ltr" style="padding:0 8px 20px;color:#ffce91;font-family:'Courier New',Courier,monospace;font-size:40px;line-height:50px;font-weight:700;letter-spacing:9px;white-space:nowrap;">{{ .Token }}</td></tr>
<tr><td align="center" style="padding:14px 16px;background-color:#241a12;border-top:1px solid #765132;border-radius:0 0 14px 14px;color:#c8b39c;font-size:12px;line-height:19px;">One-time code &bull; Keep it private</td></tr>
</table>
</td></tr>
<tr><td class="pad" style="padding:26px 38px 0;">
<p style="margin:0 0 9px;color:#fff0dd;font-size:15px;line-height:23px;font-weight:700;">STEP</p>
<p style="margin:0 0 20px;color:#cbb7a1;font-size:14px;line-height:23px;">DETAIL</p>
<p style="margin:0 0 24px;color:#bda48a;font-size:12px;line-height:20px;">This code expires shortly. If it no longer works, request a new code in the launcher.</p>
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"><tr><td style="border-left:3px solid #be8046;padding:12px 16px;background-color:#231a13;color:#cdb8a1;font-size:12px;line-height:21px;">WARNING</td></tr></table>
</td></tr>
<tr><td class="pad" style="padding:28px 38px 32px;">
<p style="margin:0 0 20px;color:#a48d75;font-size:12px;line-height:20px;overflow-wrap:anywhere;">Sent to <span style="color:#d4b697;">{{ .Email }}</span> for your Latte account.</p>
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"><tr><td style="border-top:1px solid #513b29;padding-top:20px;color:#e3ac72;font-size:11px;line-height:18px;letter-spacing:2px;">LATTE EXTERNAL</td></tr></table>
<p style="margin:6px 0 0;color:#a48d75;font-size:11px;line-height:18px;">Your space. Perfectly brewed.</p>
</td></tr></table>
<!--[if mso]></td></tr></table><![endif]-->
<p style="margin:20px 0 0;color:#977e66;font-size:11px;line-height:18px;">Automated account email &bull; Please do not reply</p>
</td></tr></table></body></html>'''.replace('SUBJECT',escape(subject)).replace('SUBTITLE',escape(subtitle)).replace('LABEL',escape(label)).replace('HERO',hero).replace('INTRO',escape(intro)).replace('CODELABEL',escape(code_label)).replace('STEP',escape(step)).replace('DETAIL',escape(detail)).replace('WARNING',escape(warning))

for d in DESIGNS:
    html = render(d)
    # CODELABEL contains LABEL: replace the label marker without substring collisions.
    html = html.replace('CODE'+escape(d[2]),escape(d[6]))
    (HERE/(d[0]+'.html')).write_text(html,encoding='utf-8')
    (HERE/(d[0]+'.preview.html')).write_text(html.replace('{{ .Token }}','482915').replace('{{ .Email }}','jayden@example.com'),encoding='utf-8')
