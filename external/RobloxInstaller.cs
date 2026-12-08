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
 public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Latte","RobloxPinned");
 public static string VersionDir(string hash) => Path.Combine(Root,hash);
 public static string PlayerExe(string hash) => Path.Combine(VersionDir(hash),"RobloxPlayerBeta.exe");
 public static bool Installed(string hash) => File.Exists(PlayerExe(hash));

 // Hard-coded by RobloxPlayerLauncher — do not touch without checking Bloxstrap's current mapping.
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

 public sealed record Progress(double Percent,string Message);

 public static async Task Install(string hash,IProgress<Progress>? progress,CancellationToken cancel)
 {
  if(string.IsNullOrWhiteSpace(hash)||!hash.StartsWith("version-"))throw new Exception("Invalid build hash: "+hash);
  var dir=VersionDir(hash);Directory.CreateDirectory(dir);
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
   if(!PackageTargets.TryGetValue(pkg,out var target))continue;
   double pct=5+i*85.0/packages.Count;
   progress?.Report(new(pct,"Downloading "+pkg));
   var tempZip=Path.Combine(dir,pkg+".tmp");
   using(var response=await http.GetAsync($"https://setup.rbxcdn.com/{hash}-{pkg}",HttpCompletionOption.ResponseHeadersRead,cancel))
   {
    response.EnsureSuccessStatusCode();
    using var output=File.Create(tempZip);
    await response.Content.CopyToAsync(output,cancel);
   }
   progress?.Report(new(pct+1,"Extracting "+pkg));
   var targetDir=string.IsNullOrEmpty(target)?dir:Path.Combine(dir,target);
   Directory.CreateDirectory(targetDir);
   try{ZipFile.ExtractToDirectory(tempZip,targetDir,overwriteFiles:true);}
   finally{try{File.Delete(tempZip);}catch{}}
   i++;
  }
  progress?.Report(new(95,"Writing AppSettings.xml"));
  File.WriteAllText(Path.Combine(dir,"AppSettings.xml"),
   "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Settings>\n <ContentFolder>content</ContentFolder>\n <BaseUrl>http://www.roblox.com</BaseUrl>\n</Settings>\n");
  if(!File.Exists(PlayerExe(hash)))throw new Exception("Install completed but RobloxPlayerBeta.exe is missing from the extracted pack");
  progress?.Report(new(100,"Installed"));
 }

 // Launches the pinned Roblox. placeId optional - with one it opens straight into that experience through
 // the authenticated handoff; without one it opens the Roblox home which will usually refuse the stale
 // build. Rivals users should pass the Rivals placeId.
 public static void Launch(string hash,ulong? placeId=null)
 {
  var exe=PlayerExe(hash);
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
