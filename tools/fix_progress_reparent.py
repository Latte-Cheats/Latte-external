from pathlib import Path
p=Path(r'C:/Users/Jayden Pan/Latte - Codex/launcher/LauncherWindow.cs')
s=p.read_text(encoding='utf-8-sig').replace('void Page(string title){','void Page(string title){if(downloadProgress.Parent is Panel oldProgress)oldProgress.Children.Remove(downloadProgress);if(installStatus.Parent is Panel oldStatus)oldStatus.Children.Remove(installStatus);')
p.write_text(s,encoding='utf-8-sig')
