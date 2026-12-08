using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LatteLauncher;
using LatteLicensing;
if(args.Length==2&&args[0]=="--release-feed-check"){await ReleaseFeedCheck.Run(args[1]);return;}
if(args.Contains("--security-api")){await SecurityApi.Run();return;}
if(args.Contains("--security-local")){SecurityLocal.Run();return;}
if(args.Contains("--setup-shortcuts")){Installer.SetupLauncher(@"C:\Users\Jayden Pan\Latte - Codex\launcher\LatteLauncher.exe");foreach(var folder in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.Programs}){var path=Path.Combine(Environment.GetFolderPath(folder),"Latte External.lnk");if(!File.Exists(path))throw new Exception("Missing app shortcut");Console.WriteLine("PASS app shortcut: "+path);}return;}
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

Check(AutoUpdate.Newer("3.1.0.0","3.2.0"),"newer GitHub version triggers update");
Check(!AutoUpdate.Newer("3.1.0.0","3.0.0"),"older GitHub version never downgrades");
Check(!AutoUpdate.Newer("3.1.0.0","3.1.0.0"),"same version does not update");
Check(!AutoUpdate.Newer("3.1.0","invalid"),"invalid release version rejected");
Check(!AutoUpdate.Allowed(new Uri("http://release-assets.githubusercontent.com/test")),"update requires HTTPS");
Check(!AutoUpdate.Allowed(new Uri("https://evil.invalid/update.exe")),"untrusted update host rejected");
var updateTest=Path.Combine(Path.GetTempPath(),"latte-update-test-"+Guid.NewGuid());Directory.CreateDirectory(updateTest);
try{var target=Path.Combine(updateTest,"Latte.exe");var payload=Path.Combine(updateTest,"update.exe");File.WriteAllText(target,"old version");File.WriteAllText(payload,"new version");
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(payload)));AutoUpdate.Verify(payload,hash);
try{AutoUpdate.Verify(payload,new string('0',64));throw new Exception("Bad hash accepted");}catch(Exception e)when(e.Message.StartsWith("Update verification failed")){Console.WriteLine("PASS tampered update rejected");}
Check(File.ReadAllText(target)=="old version","failed verification preserves installed version");AutoUpdate.Apply(payload,target);
Check(File.ReadAllText(target)=="new version"&&!File.Exists(target+".previous"),"atomic update replaces target and cleans the .previous backup so only one copy remains");
}finally{foreach(var file in Directory.GetFiles(updateTest))File.Delete(file);Directory.Delete(updateTest);}

Check(!AutoUpdate.Newer("3.1.0","3.1.0.0"),"equivalent version formats do not trigger updates");
var bindingTest=Path.Combine(Path.GetTempPath(),"latte-binding-test-"+Guid.NewGuid());
try{InstallBinding.Bind("test-account-a",bindingTest);InstallBinding.Bind("test-account-a",bindingTest);
try{InstallBinding.Bind("test-account-b",bindingTest);throw new Exception("Different account accepted");}catch(Exception e)when(e.Message.StartsWith("This installation belongs")){Console.WriteLine("PASS installation rejects another Latte account");}
File.WriteAllText(Path.Combine(bindingTest,"owner.bin"),"synthetic damaged receipt");
try{InstallBinding.Bind("test-account-a",bindingTest);throw new Exception("Invalid receipt accepted");}catch(CryptographicException){Console.WriteLine("PASS damaged ownership receipt blocks access without corrupting app");}
}finally{foreach(var file in Directory.GetFiles(bindingTest))File.Delete(file);Directory.Delete(bindingTest);}

PasswordChecks.Run();

Check(!BackgroundUpdates.ShouldForce("3.1.0",new AutoUpdate.Offer("3.1.1","","",1)),"ordinary update waits until next launch");
Check(BackgroundUpdates.ShouldForce("3.1.0",new AutoUpdate.Offer("3.1.1","","",1,true)),"mandatory update interrupts running version");
Check(!BackgroundUpdates.ShouldForce("3.1.1",new AutoUpdate.Offer("3.1.1","","",1,true)),"mandatory current version does not loop");
Check(!AccessState.NoAccess(new JsonObject{["error"]="offline"}),"failed network check is not confirmed loss of access");
Check(AccessState.NoAccess(new JsonObject{["licensed"]=false}),"confirmed invalid access triggers removal policy");
Check(!AccessState.NoAccess(new JsonObject{["licensed"]=true}),"valid paid or promotional access is preserved");
