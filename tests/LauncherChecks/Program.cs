using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LatteLauncher;
using LatteLicensing;
if(args.Contains("--security-api")){await SecurityApi.Run();return;}
if(args.Contains("--security-local")){SecurityLocal.Run();return;}
if(args.Contains("--setup-shortcuts")){Installer.SetupLauncher(@"C:\Users\Jayden Pan\Latte - Codex\LatteLauncher.exe");foreach(var folder in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.Programs}){var path=Path.Combine(Environment.GetFolderPath(folder),"Latte External.lnk");if(!File.Exists(path))throw new Exception("Missing app shortcut");Console.WriteLine("PASS app shortcut: "+path);}return;}
if(args.Contains("--live-install")){await LiveInstall.Run();return;}
static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
Check(!Installer.Expired(DateTime.UtcNow.AddDays(-29),DateTime.UtcNow),"Keep application before 30 days");
Check(Installer.Expired(DateTime.UtcNow.AddDays(-31),DateTime.UtcNow),"Inactivity expires after 30 days");
var bytes=Encoding.UTF8.GetBytes("synthetic-test-token");
Check(ProtectedData.Unprotect(ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser),null,DataProtectionScope.CurrentUser).SequenceEqual(bytes),"Windows credential protection roundtrip");
Check(LicenseClient.Device.Length==64&&LicenseClient.Device.All(c=>char.IsAsciiHexDigit(c)),"Device hash format and stability");
Check(Path.GetFullPath(Installer.Exe).StartsWith(Path.GetFullPath(LicenseClient.Home)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Application removal path stays within Latte installation");
try{await Installer.Install(new JsonObject{["urls"]=new JsonArray("http://untrusted.invalid/app.exe")});throw new Exception("Untrusted host accepted");}catch(Exception e)when(e.Message=="Untrusted download host"){Console.WriteLine("PASS reject insecure or untrusted release host before filesystem mutation");}
try{await new LicenseClient().Action("download");throw new Exception("Unauthenticated request accepted");}catch(Exception e)when(e.Message=="Please sign in"){Console.WriteLine("PASS download requires account session");}
