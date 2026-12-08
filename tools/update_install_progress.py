from pathlib import Path
p=Path(r'C:/Users/Jayden Pan/Latte - Codex/launcher/LauncherWindow.cs')
s=p.read_text(encoding='utf-8-sig')
s=s.replace('var progress=new Progress<double>(n=>{if(double.IsNaN(n)){installStatus.Text="Downloading…";return;}downloadProgress.Value=n;installStatus.Text=$"Downloading Latte External… {n:0}%";});','var progress=new Progress<Installer.InstallProgress>(n=>{downloadProgress.IsIndeterminate=double.IsNaN(n.Percent);if(!double.IsNaN(n.Percent))downloadProgress.Value=n.Percent;installStatus.Text=double.IsNaN(n.Percent)?"Downloading…":$"Installing Latte · {n.Percent:0}% · {n.Stage}";});')
s=s.replace('installStatus.Text="Verifying download…";Installer.SetupLauncher();','installStatus.Text="Creating desktop shortcut…";Installer.SetupLauncher();')
s=s.replace('await Account();},true);form.Children.Add(downloadProgress);','await Account();message.Text="Installed successfully · 100% · Desktop shortcut created · Latte launched";},true);form.Children.Add(downloadProgress);')
p.write_text(s,encoding='utf-8-sig')
