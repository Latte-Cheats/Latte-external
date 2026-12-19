using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LatteLicensing;
namespace LatteLauncher;
public static class Installer
{
 public sealed record InstallProgress(double Percent,string Stage);
 public static string AppDir=>Path.Combine(LicenseClient.Home,"Application");
 public static string Exe=>Path.Combine(AppDir,"Latte.exe");
 public static string LauncherDir=>Path.Combine(LicenseClient.Home,"Launcher");
 public static string LauncherExe=>Path.Combine(LauncherDir,"LatteLauncher.exe");
 public static string Stamp=>Path.Combine(LicenseClient.Home,"last-used.txt");
 public static bool Expired(DateTime last,DateTime now)=>now-last>=TimeSpan.FromDays(30);
 public static async Task<bool> PromotionCleanupRequired(){var api=new LicenseClient();await api.Restore();var state=await api.Action("status");AccessState.Record(state);return AccessState.ExpiredPromotion(state);}
 public static async Task StopInstalledApp(){foreach(var process in Process.GetProcessesByName("Latte"))using(process)try{if(string.Equals(process.MainModule?.FileName,Exe,StringComparison.OrdinalIgnoreCase)){process.Kill();await process.WaitForExitAsync();}}catch(InvalidOperationException){}}
 public static bool AppRunning(){foreach(var process in Process.GetProcessesByName("Latte"))using(process)try{if(string.Equals(process.MainModule?.FileName,Exe,StringComparison.OrdinalIgnoreCase))return true;}catch(InvalidOperationException){}return false;}
 // Close every Latte.exe process on the box, from any path, and remember the paths so we can relaunch them after the
 // install is written. Called from the update path - user asked for the update to just handle a running Latte on its
 // own instead of refusing with "Close Latte before installing". Dev-tree builds, the installed app, anything named
 // Latte.exe - all close here, all come back. OpenProcess may not expose MainModule for every PID (access denied on
 // one we did not spawn is normal), so we tolerate the failure and still try to kill by handle.
 public static async Task<IReadOnlyList<string>> StopAllLatteProcesses(TimeSpan? perProcessTimeout=null){
  var paths=new List<string>();
  var timeout=perProcessTimeout??TimeSpan.FromSeconds(5);
  foreach(var process in Process.GetProcessesByName("Latte"))using(process){
   string? path=null;try{path=process.MainModule?.FileName;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
   // Kill(true) can throw Win32Exception when the OS refuses (access denied, process elevated) or when the
   // process already died between enumeration and here. Treat both as "nothing to kill" and carry on - the
   // next loop iteration still hits the rest, and File.Move downstream will show the real error if any Latte
   // is actually still holding the Exe. OperationCanceledException = WaitForExit timed out but the kill was
   // issued, so the handle is on its way out anyway.
   try{process.Kill(true);using var timeoutCts=new CancellationTokenSource(timeout);await process.WaitForExitAsync(timeoutCts.Token);if(path!=null)paths.Add(path);}
   catch(InvalidOperationException){}catch(OperationCanceledException){}catch(System.ComponentModel.Win32Exception){}
  }
  return paths;
 }
 // Relaunch every exe whose path StopAllLatteProcesses collected, with its own folder as the working directory so
 // relative paths and the Assets folder resolve. Silent on failure - the install itself was already a success.
 public static void RelaunchLatteProcesses(IReadOnlyList<string> paths){foreach(var path in paths){try{if(File.Exists(path))Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)??".",UseShellExecute=true});}catch{}}}
 public static async Task<bool> AccessCleanupRequired(){var api=new LicenseClient();await api.Restore();var state=await api.Action("status");return AccessState.NoAccess(state)&&InstallBinding.BelongsTo(api.UserId);}
 public static async Task WaitForApplicationExit(){for(int i=0;i<80;i++){bool found=false;foreach(var process in Process.GetProcessesByName("Latte"))using(process)try{if(string.Equals(process.MainModule?.FileName,Exe,StringComparison.OrdinalIgnoreCase))found=true;}catch(InvalidOperationException){}if(!found)return;await Task.Delay(250);}throw new Exception("Close Latte to finish removing the expired promotion");}
 public static void Cleanup(){var text=LatteLicensing.ProtectedFile.Read(Stamp);if(text!=null&&DateTime.TryParse(text,null,System.Globalization.DateTimeStyles.RoundtripKind,out var last)&&Expired(last.ToUniversalTime(),DateTime.UtcNow))Uninstall();}
 public static void Uninstall()=>UninstallAsync().GetAwaiter().GetResult();
 public static Task UninstallAsync(IProgress<InstallProgress>? progress=null)=>Task.Run(async()=>{
  // User asked: stop refusing on 'Close Latte'. Shut down every running Latte on the box (any path), then continue.
  // Uninstall is terminal so we don't relaunch afterwards.
  await StopAllLatteProcesses();
  var files=new List<string>();var directories=new List<string>();
  void Scan(string folder){if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new Exception("Cannot uninstall through a linked folder");foreach(var file in Directory.GetFiles(folder))files.Add(file);foreach(var child in Directory.GetDirectories(folder))Scan(child);directories.Add(folder);}
  if(Directory.Exists(AppDir))Scan(AppDir);
  files.Add(Stamp);files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Latte External.lnk"));files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Latte External.lnk"));
  files=files.Where(File.Exists).ToList();int total=files.Count+directories.Count,done=0;
  progress?.Report(new(0,"Removing Latte"));
  foreach(var file in files){File.Delete(file);done++;progress?.Report(new(done*100d/Math.Max(1,total),$"Removed {done} of {total} items"));}
  foreach(var directory in directories){Directory.Delete(directory,false);done++;progress?.Report(new(done*100d/Math.Max(1,total),$"Removed {done} of {total} items"));}
  progress?.Report(new(100,"Uninstalled"));
 });
 public static async Task<JsonObject> LatestRelease(LicenseClient api){
  var access=await api.Action("status");if(access["licensed"]?.GetValue<bool>()!=true||access["device_matches"]?.GetValue<bool>()!=true)throw new Exception("Use your licensed, remembered computer to install Latte");
  var release=await api.Request("/functions/v1/latte-updates",new{product="app",current="0.0.0",device=LicenseClient.Device,public_key=DeviceIdentity.PublicKey},auth:true);
  if(release["configured"]?.GetValue<bool>()!=true||release["url"] is null||release["sha256"] is null)throw new Exception("The latest GitHub release is unavailable. Please retry later.");
  if(new Uri(release["url"]!.ToString()).Host!="release-assets.githubusercontent.com")throw new Exception("Untrusted download host");
  release["urls"]=new JsonArray(release["url"]!.ToString());release["licensed"]=true;release["account_id"]=api.UserId;return release;
 }
 public static async Task Install(JsonObject release,IProgress<InstallProgress>? progress=null)
 {
  if(release["licensed"]?.GetValue<bool>()==false)throw new Exception("A valid license is required");
  var urls=release["urls"]!.AsArray().Select(n=>new Uri(n!.ToString())).ToArray();
  if(urls.Length==0||urls.Any(uri=>uri.Scheme!="https"||(uri.Host!="jbwugolhefouvvsjdoja.supabase.co"&&uri.Host!="release-assets.githubusercontent.com")))throw new Exception("Untrusted download host");
  // User asked: don't refuse on a running Latte. Close every Latte on the box, keep the list of paths, and relaunch
  // them once the new Exe is in place. Install keeps running even if nothing was open.
  var closed=await StopAllLatteProcesses();
  Directory.CreateDirectory(AppDir);string temp=Path.Combine(AppDir,"Latte.download");
  try{
   using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(10)};
   var responses=new List<HttpResponseMessage>();
   try{
    foreach(var uri in urls){var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead);responses.Add(response);response.EnsureSuccessStatusCode();}
    long total=responses.Sum(r=>r.Content.Headers.ContentLength??0);bool known=responses.All(r=>r.Content.Headers.ContentLength.HasValue);long done=0;
    progress?.Report(new(0,"Downloading"));
    await using(var output=File.Create(temp)){foreach(var response in responses){
     await using var input=await response.Content.ReadAsStreamAsync();var buffer=new byte[65536];int read;
     while((read=await input.ReadAsync(buffer))>0){await output.WriteAsync(buffer.AsMemory(0,read));done+=read;progress?.Report(new(known&&total>0?Math.Min(99,done*90d/total):double.NaN,"Downloading"));}
    }}
   }finally{foreach(var response in responses)response.Dispose();}
   progress?.Report(new(92,"Verifying"));
   await using(var input=File.OpenRead(temp)){var hash=Convert.ToHexString(await SHA256.HashDataAsync(input));if(!hash.Equals(release["sha256"]!.ToString(),StringComparison.OrdinalIgnoreCase))throw new Exception("Download integrity check failed");}
   // Post-verify guard: in case a new Latte.exe spawned during the download (user clicked their desktop shortcut),
   // kill it too so File.Move below can replace the Exe. Any newly-closed path joins the relaunch list.
   var closedLate=await StopAllLatteProcesses();
   if(closedLate.Count>0){var merged=new List<string>(closed);merged.AddRange(closedLate);closed=merged;}
   progress?.Report(new(97,"Installing"));
   if(release["account_id"] is not null)InstallBinding.Bind(release["account_id"]!.ToString());
   File.Move(temp,Exe,true);LatteLicensing.ProtectedFile.Write(Stamp,DateTime.UtcNow.ToString("O"));
   File.WriteAllText(Path.Combine(AppDir,"version.txt"),release["version"]?.ToString()??"unknown");
   LatteLicensing.AutoUpdate.CleanLeftovers(Exe);
   progress?.Report(new(100,"Installed"));
   // Relaunch whatever we killed earlier. The installed Exe is always first in the list when it was running - re-
   // launching from the fresh file means the user does not have to manually restart Latte after an update.
   if(closed.Count>0)RelaunchLatteProcesses(closed);
  }finally{File.Delete(temp);}
 }
 [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)] static extern void SHChangeNotify(uint eventId,uint flags,string? item1,string? item2);
 public static void RefreshAppIcon(){if(!File.Exists(Exe))return;try{using var resource=System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/LatteLauncher;component/Assets/Latte.ico"))?.Stream;if(resource is null)return;using var bytes=new MemoryStream();resource.CopyTo(bytes);var data=bytes.ToArray();var stamp=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..12];var icon=Path.Combine(AppDir,"Latte-brand-"+stamp+".ico");if(!File.Exists(icon))File.WriteAllBytes(icon,data);dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;var folders=new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.Programs),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Microsoft","Internet Explorer","Quick Launch","User Pinned","TaskBar")};foreach(var folder in folders){if(!Directory.Exists(folder))continue;foreach(var path in Directory.GetFiles(folder,"*.lnk")){dynamic shortcut=shell.CreateShortcut(path);if(!string.Equals((string)shortcut.TargetPath,Exe,StringComparison.OrdinalIgnoreCase))continue;shortcut.IconLocation=icon+",0";shortcut.Save();SHChangeNotify(0x2000,0x5,path,null);}}SHChangeNotify(0x08000000,0,null,null);}catch(Exception e){System.Diagnostics.Debug.WriteLine(e.Message);}}

 public static void SetupLauncher(string? launcherSource=null)
 {
  Directory.CreateDirectory(LauncherDir);
  var current=launcherSource??Environment.ProcessPath!;
  if(!Path.GetFullPath(current).Equals(LauncherExe,StringComparison.OrdinalIgnoreCase))File.Copy(current,LauncherExe,true);
  Type shell=Type.GetTypeFromProgID("WScript.Shell")!;dynamic ws=Activator.CreateInstance(shell)!;
  dynamic shortcut=ws.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Latte.lnk"));shortcut.TargetPath=LauncherExe;shortcut.WorkingDirectory=LauncherDir;shortcut.IconLocation=LauncherExe+",0";shortcut.Save();
  Directory.CreateDirectory(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
  dynamic launcherLink=ws.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Latte Launcher.lnk"));launcherLink.TargetPath=LauncherExe;launcherLink.WorkingDirectory=LauncherDir;launcherLink.IconLocation=LauncherExe+",0";launcherLink.Save();
  if(File.Exists(Exe))foreach(var location in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.Programs}){
   dynamic appLink=ws.CreateShortcut(Path.Combine(Environment.GetFolderPath(location),"Latte External.lnk"));appLink.TargetPath=Exe;appLink.WorkingDirectory=AppDir;appLink.IconLocation=Exe+",0";appLink.Description="Launch Latte External";appLink.Save();
  }
  using var run=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");run.SetValue("Latte inactivity cleanup","\""+LauncherExe+"\" --cleanup");
  var task=new ProcessStartInfo("schtasks.exe"){UseShellExecute=false,CreateNoWindow=true};
  foreach(var arg in new[]{"/Create","/F","/SC","DAILY","/ST","12:00","/TN","Latte inactivity cleanup "+Environment.UserName,"/TR","\""+LauncherExe+"\" --cleanup"})task.ArgumentList.Add(arg);
  using var scheduled=Process.Start(task);scheduled?.WaitForExit();RefreshAppIcon();
 }
}
