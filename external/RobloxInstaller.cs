using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace Latte;

// Downloads a specific Roblox Player build by hash from setup.rbxcdn.com and launches it from a side folder
// so the user's main Roblox install is untouched. Build-mismatch dialog uses this.
//
// How Roblox deployments actually work (observed, not guaranteed by Roblox):
//   https://setup.rbxcdn.com/version-{hash}-rbxPkgManifest.txt  -> newline list of .zip package names
//   https://setup.rbxcdn.com/version-{hash}-{package.zip}       -> individual packages
// Each package extracts into a known subfolder of the install root. The folder names are hard-coded by
// RobloxPlayerLauncher; the mapping below mirrors what Bloxstrap and RobloxVersionManager use.
//
// After extraction we write AppSettings.xml (required) and launch RobloxPlayerBeta.exe directly.
// Launching via the roblox-player:// URL would re-trigger Roblox's own updater and defeat the pin.
//
// None of this is verified against the live Rivals server - the pinned build may or may not be accepted.
// Failures are surfaced; nothing is silent.
public sealed class RobloxInstaller
{
 // Rivals' root/hub place, used to launch the pinned build straight into the hub rather than Roblox's generic landing page.
 public const ulong RivalsPlaceId = 17625359962UL;
 public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Latte","RobloxPinned");
 public static string VersionDir(string hash) => Path.Combine(Root,hash);
 public static string PlayerExe(string hash) => Path.Combine(VersionDir(hash),"RobloxPlayerBeta.exe");
 public static bool Installed(string hash)
 {
  var dir=VersionDir(hash);
  foreach(var file in RequiredFiles)if(!File.Exists(Path.Combine(dir,file)))return false;
  return true;
 }
 public static List<string> MissingFiles(string hash)
 {
  var dir=VersionDir(hash);var missing=new List<string>();
  foreach(var file in RequiredFiles)if(!File.Exists(Path.Combine(dir,file)))missing.Add(file);
  return missing;
 }

 // Mapping from Bloxstrap PackageMap. Missing entries extract to install root so unknown packages
 // (new ones Roblox added between our build hash and now) are not silently dropped.
 static readonly Dictionary<string,string> PackageTargets = new(StringComparer.OrdinalIgnoreCase)
 {
  {"RobloxApp.zip",""},
  {"shaders.zip","shaders/"},
  {"ssl.zip","ssl/"},
  {"WebView2.zip",""},
  {"WebView2RuntimePackages.zip","WebView2RuntimePackages/"},
  {"content-avatar.zip","content/avatar/"},
  {"content-configs.zip","content/configs/"},
  {"content-fonts.zip","content/fonts/"},
  {"content-sky.zip","content/sky/"},
  {"content-sounds.zip","content/sounds/"},
  {"content-textures2.zip","content/textures/"},
  {"content-models.zip","content/models/"},
  {"content-platform-fonts.zip","PlatformContent/pc/fonts/"},
  {"content-platform-dictionaries.zip","PlatformContent/pc/shared_compression_dictionaries/"},
  {"content-terrain.zip","PlatformContent/pc/terrain/"},
  {"content-textures3.zip","PlatformContent/pc/textures/"},
  {"extracontent-luapackages.zip","ExtraContent/LuaPackages/"},
  {"extracontent-translations.zip","ExtraContent/translations/"},
  {"extracontent-models.zip","ExtraContent/models/"},
  {"extracontent-textures.zip","ExtraContent/textures/"},
  {"extracontent-places.zip","ExtraContent/places/"},
 };
 // After an extraction run these files must all exist or the player will not open.
 static readonly string[] RequiredFiles = {
  "RobloxPlayerBeta.exe",
  "WebView2Loader.dll",
 };

 public sealed record Progress(double Percent,string Message);

 public static async Task Install(string hash,IProgress<Progress>? progress,CancellationToken cancel)
 {
  if(string.IsNullOrWhiteSpace(hash)||!hash.StartsWith("version-"))throw new Exception("Invalid build hash: "+hash);
  var dir=VersionDir(hash);
  // Wipe any prior half-install so a broken earlier run cannot poison this one.
  if(Directory.Exists(dir))try{Directory.Delete(dir,recursive:true);}catch(Exception e){throw new Exception("Cannot clear existing install folder at "+dir+": "+e.Message);}
  Directory.CreateDirectory(dir);
  using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(10)};
  http.DefaultRequestHeaders.UserAgent.ParseAdd("LatteExternalInstaller/1.0");
  progress?.Report(new(0,"Fetching package manifest"));
  var manifestUrl=$"https://setup.rbxcdn.com/{hash}-rbxPkgManifest.txt";
  var manifestText=await http.GetStringAsync(manifestUrl,cancel);
  var lines=manifestText.Split('\n',StringSplitOptions.RemoveEmptyEntries);
  var packages=new List<string>();
  foreach(var line in lines){var trimmed=line.Trim();if(trimmed.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))packages.Add(trimmed);}
  if(packages.Count==0)throw new Exception("Manifest contained no .zip packages");
  int i=0;
  foreach(var pkg in packages)
  {
   cancel.ThrowIfCancellationRequested();
   // Unknown packages extract to the install root rather than being skipped, so a Roblox-side rename
   // never leaves a required file behind.
   if(!PackageTargets.TryGetValue(pkg,out var target))target="";
   double pctStart=5+i*85.0/packages.Count;
   double pctEnd=5+(i+1)*85.0/packages.Count;
   progress?.Report(new(pctStart,$"Downloading {pkg} ({i+1}/{packages.Count})"));
   var tempZip=Path.Combine(dir,pkg+".tmp");
   try
   {
    using(var response=await http.GetAsync($"https://setup.rbxcdn.com/{hash}-{pkg}",HttpCompletionOption.ResponseHeadersRead,cancel))
    {
     if(!response.IsSuccessStatusCode)throw new Exception($"HTTP {(int)response.StatusCode} for {pkg}");
     var total=response.Content.Headers.ContentLength??-1L;
     using var input=await response.Content.ReadAsStreamAsync(cancel);
     using var output=File.Create(tempZip);
     var buffer=new byte[81920];
     long read=0;var lastReport=DateTime.UtcNow;
     while(true)
     {
      var n=await input.ReadAsync(buffer.AsMemory(0,buffer.Length),cancel);
      if(n==0)break;
      await output.WriteAsync(buffer.AsMemory(0,n),cancel);
      read+=n;
      var now=DateTime.UtcNow;
      if((now-lastReport).TotalMilliseconds>=120)
      {
       lastReport=now;
       double frac=total>0?Math.Clamp((double)read/total,0,1):0;
       double pct=pctStart+(pctEnd-pctStart)*frac*0.9;
       string mb=total>0?$"{read/1048576.0:F1}/{total/1048576.0:F1} MB":$"{read/1048576.0:F1} MB";
       progress?.Report(new(pct,$"Downloading {pkg} ({i+1}/{packages.Count}) - {mb}"));
      }
     }
    }
    var zipInfo=new FileInfo(tempZip);
    if(zipInfo.Length<16)throw new Exception($"{pkg} downloaded as {zipInfo.Length} bytes - likely a redirect or error page");
    progress?.Report(new(pctEnd-0.5,"Extracting "+pkg));
    var targetDir=string.IsNullOrEmpty(target)?dir:Path.Combine(dir,target);
    Directory.CreateDirectory(targetDir);
    ExtractSafely(tempZip,targetDir);
   }
   catch(OperationCanceledException){throw;}
   catch(Exception e){throw new Exception($"Failed on {pkg}: {e.Message}",e);}
   finally{try{if(File.Exists(tempZip))File.Delete(tempZip);}catch{}}
   i++;
  }
  progress?.Report(new(95,"Writing AppSettings.xml"));
  File.WriteAllText(Path.Combine(dir,"AppSettings.xml"),
   "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\r\n</Settings>\r\n");
  // Verify every required file is on disk. Missing one almost always means the matching package was
  // renamed in the manifest or failed to download; name which file is missing so the user can see it.
  var missing=new List<string>();
  foreach(var file in RequiredFiles)if(!File.Exists(Path.Combine(dir,file)))missing.Add(file);
  if(missing.Count>0)throw new Exception("Install finished but required files are missing from the extracted pack: "+string.Join(", ",missing)+". Roblox changed a package name for this build; delete "+dir+" and retry, or report the hash so the map can be updated.");
  progress?.Report(new(100,"Installed"));
 }

 // Custom extractor: Roblox packages ship entries with backslashes and names that .NET's
 // ZipFile.ExtractToDirectory rejects under its Zip-Slip guard. We normalize paths ourselves and
 // write each entry under targetDir, refusing only entries whose resolved path escapes targetDir.
 static void ExtractSafely(string zipPath,string targetDir)
 {
  var normalizedTarget=Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
  using var archive=ZipFile.OpenRead(zipPath);
  foreach(var entry in archive.Entries)
  {
   if(string.IsNullOrEmpty(entry.FullName))continue;
   // Normalize backslashes to forward, strip leading separators, then combine with target.
   var rel=entry.FullName.Replace('\\','/').TrimStart('/');
   if(string.IsNullOrEmpty(rel))continue;
   var dest=Path.GetFullPath(Path.Combine(targetDir,rel));
   if(!dest.StartsWith(normalizedTarget,StringComparison.OrdinalIgnoreCase))
   {
    // Resolved outside the target (path traversal). Skip; do not fail the install.
    continue;
   }
   if(entry.FullName.EndsWith("/")||entry.FullName.EndsWith("\\"))
   {
    Directory.CreateDirectory(dest);
    continue;
   }
   Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
   using var input=entry.Open();
   using var output=File.Create(dest);
   input.CopyTo(output);
  }
 }

 // Launches the pinned Roblox. placeId optional - with one it opens straight into that experience through
 // the authenticated handoff; without one it opens the Roblox home which will usually refuse the stale
 // build. Rivals users should pass the Rivals placeId.
 public static void Launch(string hash,ulong? placeId=null)
 {
  var exe=PlayerExe(hash);
  var missing=MissingFiles(hash);
  if(missing.Count>0)throw new Exception("Cannot launch: install is incomplete. Missing: "+string.Join(", ",missing)+". Reinstall to fix.");
  if(!File.Exists(exe))throw new Exception("Pinned Roblox not installed: "+exe);
  var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=VersionDir(hash)};
  if(placeId.HasValue)
  {
   info.ArgumentList.Add("--app");
   info.ArgumentList.Add("--placeId");
   info.ArgumentList.Add(placeId.Value.ToString());
  }
  Process.Start(info);
 }
}
