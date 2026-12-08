from pathlib import Path
p=Path(r'C:/Users/Jayden Pan/Latte - Codex/launcher/LauncherTheme.xaml')
s=p.read_text();i=s.index('TargetType="TextBox"')
p.write_text(s[:i]+s[i:].replace('Padding="{TemplateBinding Padding}"','Padding="0"'))
