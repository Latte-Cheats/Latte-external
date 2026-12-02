using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LatteLicensing;
namespace LatteLauncher;
public static class Installer
{
 public static string AppDir=>Path.Combine(LicenseClient.Home,"Application");
 public static string Exe=>Path.Combine(AppDir,"Latte.exe");
 public static string LauncherDir=>Path.Combine(LicenseClient.Home,"Launcher");
 public static string LauncherExe=>Path.Combine(LauncherDir,"LatteLauncher.exe");
 public static string Stamp=>Path.Combine(LicenseClient.Home,"last-used.txt");
 public static bool Expired(DateTime last,DateTime now)=>now-last>=TimeSpan.FromDays(30);
 public static void Cleanup(){if(File.Exists(Stamp)&&DateTime.TryParse(File.ReadAllText(Stamp),null,System.Globalization.DateTimeStyles.RoundtripKind,out var last)&&Expired(last.ToUniversalTime(),DateTime.UtcNow))Uninstall();}
 public static void Uninstall(){if(Process.GetProcessesByName("Latte").Any())throw new Exception("Close Latte before uninstalling");if(Directory.Exists(AppDir))Directory.Delete(AppDir,true);File.Delete(Stamp);}
 public static async Task Install(JsonObject release)
 {
  if(release["licensed"]?.GetValue<bool>()==false)throw new Exception("A valid license is required");
  var urls=release["urls"]!.AsArray().Select(n=>new Uri(n!.ToString())).ToArray();
  if(urls.Length==0||urls.Any(uri=>uri.Scheme!="https"||uri.Host!="jbwugolhefouvvsjdoja.supabase.co"))throw new Exception("Untrusted download host");
  Directory.CreateDirectory(AppDir);string temp=Path.Combine(AppDir,"Latte.download");
  try{
   using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(10)};
   await using(var output=File.Create(temp)){foreach(var uri in urls){using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead);response.EnsureSuccessStatusCode();await response.Content.CopyToAsync(output);}}
   await using(var input=File.OpenRead(temp)){var hash=Convert.ToHexString(await SHA256.HashDataAsync(input));if(!hash.Equals(release["sha256"]!.ToString(),StringComparison.OrdinalIgnoreCase))throw new Exception("Download integrity check failed");}
   if(Process.GetProcessesByName("Latte").Any())throw new Exception("Close Latte before installing");
   File.Move(temp,Exe,true);File.WriteAllText(Stamp,DateTime.UtcNow.ToString("O"));
  }finally{File.Delete(temp);}
 }
 public static void SetupLauncher()
 {
  Directory.CreateDirectory(LauncherDir);
  var current=Environment.ProcessPath!;
  if(!Path.GetFullPath(current).Equals(LauncherExe,StringComparison.OrdinalIgnoreCase))File.Copy(current,LauncherExe,true);
  Type shell=Type.GetTypeFromProgID("WScript.Shell")!;dynamic ws=Activator.CreateInstance(shell)!;
  dynamic shortcut=ws.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Latte.lnk"));shortcut.TargetPath=LauncherExe;shortcut.WorkingDirectory=LauncherDir;shortcut.Save();
  using var run=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");run.SetValue("Latte inactivity cleanup","\""+LauncherExe+"\" --cleanup");
  var task=new ProcessStartInfo("schtasks.exe"){UseShellExecute=false,CreateNoWindow=true};
  foreach(var arg in new[]{"/Create","/F","/SC","DAILY","/ST","12:00","/TN","Latte inactivity cleanup "+Environment.UserName,"/TR","\""+LauncherExe+"\" --cleanup"})task.ArgumentList.Add(arg);
  using var scheduled=Process.Start(task);scheduled?.WaitForExit();
 }
}
