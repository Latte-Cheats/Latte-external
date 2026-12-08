using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
namespace LatteLicensing;
public static class AutoUpdate
{
 public record Offer(string Version,string Sha256,string Url,long Size,bool Mandatory=false);
 public record Job(int Parent,string Target,string Payload,string Sha256,string Version);
 public static bool Newer(string current,string remote)=>Version.TryParse(current,out var a)&&Version.TryParse(remote.TrimStart('v'),out var b)&&new Version(b.Major,b.Minor,Math.Max(0,b.Build),Math.Max(0,b.Revision))>new Version(a.Major,a.Minor,Math.Max(0,a.Build),Math.Max(0,a.Revision));
 public static void Verify(string path,string expected){using var file=File.OpenRead(path);if(expected.Length!=64||!Convert.ToHexString(SHA256.HashData(file)).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new Exception("Update verification failed. Your existing installation has been preserved.");}
 public static async Task<Offer?> Check(string product){
  var api=new LicenseClient();if(product=="app"){try{await api.Restore();}catch{return null;}}
  var result=await api.Request("/functions/v1/latte-updates",new{product,device=LicenseClient.Device,public_key=DeviceIdentity.PublicKey,current=Assembly.GetEntryAssembly()!.GetName().Version!.ToString()},auth:product=="app");
  if(result["configured"]?.GetValue<bool>()==false){Directory.CreateDirectory(LicenseClient.Home);File.WriteAllText(Path.Combine(LicenseClient.Home,"update-status.txt"),"Private GitHub updater requires server credential configuration.");return null;}
  var version=result["version"]?.ToString()??throw new Exception("Invalid update version");
  if(!Newer(Assembly.GetEntryAssembly()!.GetName().Version!.ToString(),version)){if(!Newer(version,Assembly.GetEntryAssembly()!.GetName().Version!.ToString())&&result["sha256"] is not null)Verify(Environment.ProcessPath!,result["sha256"]!.ToString());return null;}
  return new Offer(version,result["sha256"]!.ToString(),result["url"]!.ToString(),result["size"]!.GetValue<long>(),result["mandatory"]?.GetValue<bool>()==true);
 }
 public static bool Allowed(Uri url)=>url.Scheme=="https"&&(url.Host=="release-assets.githubusercontent.com"||url.Host=="jbwugolhefouvvsjdoja.supabase.co");
 public static async Task<string> Download(Offer offer,IProgress<double> progress){
  var uri=new Uri(offer.Url);if(!Allowed(uri)||offer.Size<1||offer.Size>400_000_000)throw new Exception("Invalid update download");
  var dir=Path.Combine(LicenseClient.Home,"Updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"update.exe");
  try{using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(10)};using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead);response.EnsureSuccessStatusCode();await using(var output=File.Create(path)){await using var input=await response.Content.ReadAsStreamAsync();var buffer=new byte[65536];long total=0;int n;while((n=await input.ReadAsync(buffer))>0){total+=n;if(total>offer.Size)throw new Exception("Invalid update size");await output.WriteAsync(buffer.AsMemory(0,n));progress.Report(total*95d/offer.Size);}if(total!=offer.Size)throw new Exception("Incomplete update download");}Verify(path,offer.Sha256);progress.Report(98);return path;}catch{File.Delete(path);throw;}
 }
 public static void Handoff(string payload,Offer offer){
  var target=Environment.ProcessPath!;var dir=Path.GetDirectoryName(payload)!;var helper=Path.Combine(dir,Path.GetFileName(target));if(helper.Equals(payload,StringComparison.OrdinalIgnoreCase))helper=Path.Combine(dir,"apply-update.exe");File.Copy(target,helper,true);
  var job=Path.Combine(dir,"job.json");File.WriteAllText(job,JsonSerializer.Serialize(new Job(Environment.ProcessId,target,payload,offer.Sha256,offer.Version)));
  var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--apply-update");start.ArgumentList.Add(job);_ = Process.Start(start)??throw new Exception("Cannot start update installer");
 }
 [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern void SHChangeNotify(uint eventId,uint flags,IntPtr item1,IntPtr item2);
 public static bool Worker(string[] args){
  if(args.Length!=2||args[0]!="--apply-update")return false;
  try{var job=JsonSerializer.Deserialize<Job>(File.ReadAllText(args[1]))!;var root=Path.GetFullPath(Path.Combine(LicenseClient.Home,"Updates"))+Path.DirectorySeparatorChar;
   if(!Path.GetFullPath(args[1]).StartsWith(root,StringComparison.OrdinalIgnoreCase)||Path.GetDirectoryName(job.Payload)!=Path.GetDirectoryName(args[1])||!new[]{"Latte.exe","LatteLauncher.exe"}.Contains(Path.GetFileName(job.Target),StringComparer.OrdinalIgnoreCase))throw new Exception("Invalid update job");
   Verify(job.Target,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Environment.ProcessPath!))));
   try{using var parent=Process.GetProcessById(job.Parent);if(!string.Equals(parent.MainModule?.FileName,job.Target,StringComparison.OrdinalIgnoreCase))throw new Exception("Update target mismatch");if(!parent.WaitForExit(60000))throw new Exception("Close Latte to finish updating");}catch(ArgumentException){}
   Verify(job.Payload,job.Sha256);Apply(job.Payload,job.Target);SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);if(Path.GetFileName(job.Target).Equals("Latte.exe",StringComparison.OrdinalIgnoreCase))File.WriteAllText(Path.Combine(Path.GetDirectoryName(job.Target)!,"version.txt"),job.Version);
   Process.Start(new ProcessStartInfo(job.Target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(job.Target)});File.Delete(args[1]);
  }catch(Exception e){Directory.CreateDirectory(LicenseClient.Home);File.WriteAllText(Path.Combine(LicenseClient.Home,"update-error.txt"),e.Message);System.Windows.MessageBox.Show(e.Message+"\nYour previous installation is retained. Reopen Latte to retry.","Latte update");}return true;
 }
 public static void Apply(string payload,string target){var replacement=target+".update";try{File.Copy(payload,replacement,true);File.Replace(replacement,target,target+".previous",true);}finally{File.Delete(replacement);}CleanLeftovers(target);}
 public static void CleanLeftovers(string target)
 {
  var dir=Path.GetDirectoryName(target);if(dir==null)return;
  foreach(var pattern in new[]{"*.previous","*.update","*.before-lead","*.before-verify","*.download"})
   foreach(var file in Directory.EnumerateFiles(dir,pattern))try{File.Delete(file);}catch{}
  var updates=Path.Combine(LicenseClient.Home,"Updates");
  if(Directory.Exists(updates))foreach(var sub in Directory.EnumerateDirectories(updates))try{Directory.Delete(sub,true);}catch{}
 }
}
