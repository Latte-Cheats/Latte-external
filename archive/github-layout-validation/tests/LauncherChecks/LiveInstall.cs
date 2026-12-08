using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using LatteLicensing;
using LatteLauncher;
public static class LiveInstall
{
 public static async Task Run()
 {
  void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
  var api=new LicenseClient();await api.Restore();var release=await Installer.LatestRelease(api);
  Check(release["urls"] is not null,"licensed account authorized private release download");
  var home=Path.GetFullPath(LicenseClient.Home)+Path.DirectorySeparatorChar;
  Check(Path.GetFullPath(Installer.AppDir).StartsWith(home,StringComparison.OrdinalIgnoreCase),"verified uninstall target inside Latte folder");
  var backup=Path.Combine(AppContext.BaseDirectory,"install-backup-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
  if(Directory.Exists(Installer.AppDir))foreach(var file in Directory.GetFiles(Installer.AppDir,"*",SearchOption.AllDirectories)){var target=Path.Combine(backup,Path.GetRelativePath(Installer.AppDir,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);}
  var stages=new List<Installer.InstallProgress>();var progress=new ImmediateProgress(n=>stages.Add(n));
  Installer.Uninstall();Check(!Directory.Exists(Installer.AppDir),"uninstall removes application directory");
  try{
   await Installer.Install(release,progress);
   Check(File.Exists(Installer.Exe),"install writes Latte.exe");
   using(var file=File.OpenRead(Installer.Exe))Check(Convert.ToHexString(await SHA256.HashDataAsync(file)).Equals(release["sha256"]!.ToString(),StringComparison.OrdinalIgnoreCase),"installed executable SHA-256 matches private release");
   Check(stages.Count>10&&stages.Any(p=>p.Percent>0&&p.Percent<90),"live byte transfer reports intermediate percentages");
   Check(stages.Zip(stages.Skip(1)).All(p=>p.First.Percent<=p.Second.Percent)&&stages.Last().Percent==100,"installation progress increases monotonically to 100 percent");
   Check(stages.Any(p=>p.Stage=="Verifying")&&stages.Any(p=>p.Stage=="Installing"),"verification and installation stages reported");
   Check(!File.Exists(Path.Combine(Installer.AppDir,"Latte.download")),"temporary download removed");
   var root=@"C:\Users\Jayden Pan\Latte - Codex";
   Installer.SetupLauncher(Path.Combine(root,"launcher","LatteLauncher.exe"));
   var shortcutPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Latte.lnk");
   dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;dynamic shortcut=shell.CreateShortcut(shortcutPath);
   Check(File.Exists(shortcutPath)&&((string)shortcut.TargetPath).Equals(Installer.LauncherExe,StringComparison.OrdinalIgnoreCase),"desktop shortcut targets installed launcher");
   var bad=release.DeepClone().AsObject();bad["sha256"]=new string('0',64);
   try{await Installer.Install(bad);throw new Exception("Bad hash accepted");}catch(Exception e)when(e.Message=="Download integrity check failed"){Console.WriteLine("PASS tampered release rejected while preserving installed executable");}
   Check(File.Exists(Installer.Exe)&&!File.Exists(Path.Combine(Installer.AppDir,"Latte.download")),"failed installation preserves application and cleans partial download");
   Installer.Uninstall();Check(!File.Exists(Installer.Exe),"second uninstall succeeds");
   release=await Installer.LatestRelease(api);await Installer.Install(release);Check(File.Exists(Installer.Exe),"reinstall after uninstall succeeds");
   // Restore the user's app settings after the tested uninstall/reinstall cycle.
   if(Directory.Exists(backup))foreach(var file in Directory.GetFiles(backup,"*",SearchOption.AllDirectories)){var relative=Path.GetRelativePath(backup,file);if(relative.Equals("Latte.exe",StringComparison.OrdinalIgnoreCase)||relative.Equals("version.txt",StringComparison.OrdinalIgnoreCase))continue;var target=Path.Combine(Installer.AppDir,relative);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,true);}
   using var process=Process.Start(new ProcessStartInfo(Installer.Exe){WorkingDirectory=Installer.AppDir,UseShellExecute=true})!;await Task.Delay(7000);
   Check(!process.HasExited,"installed Latte process starts and remains running");
   Console.WriteLine("Progress samples: "+string.Join(", ",stages.Where((p,i)=>i%100==0).Select(p=>$"{p.Percent:0.0}%")));
   Console.WriteLine("Backup retained at "+backup);
  }catch{
   if(Directory.Exists(backup))foreach(var file in Directory.GetFiles(backup,"*",SearchOption.AllDirectories)){var target=Path.Combine(Installer.AppDir,Path.GetRelativePath(backup,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,true);}
   throw;
  }
 }
 sealed class ImmediateProgress(Action<Installer.InstallProgress> report):IProgress<Installer.InstallProgress>{public void Report(Installer.InstallProgress value)=>report(value);}
}
