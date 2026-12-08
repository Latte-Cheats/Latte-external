using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace LatteLicensing;
public static class InstallBinding
{
 public static string Folder=>Path.Combine(LicenseClient.Home,"Application");
 public static bool Inactive(){var text=ProtectedFile.Read(Path.Combine(LicenseClient.Home,"last-used.txt"));return text!=null&&DateTimeOffset.TryParse(text,out var last)&&DateTimeOffset.UtcNow-last>=TimeSpan.FromDays(30);}
 public static void Touch()=>ProtectedFile.Write(Path.Combine(LicenseClient.Home,"last-used.txt"),DateTime.UtcNow.ToString("O"));
 public static bool BelongsTo(string? id,string? folder=null){var file=Path.Combine(folder??Folder,"owner.bin");if(!File.Exists(file))return true;if(string.IsNullOrWhiteSpace(id))return false;return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser))==id;}
 public static void Bind(string id,string? folder=null){folder??=Folder;if(string.IsNullOrWhiteSpace(id))throw new Exception("Sign in again to verify installation ownership");var file=Path.Combine(folder,"owner.bin");if(File.Exists(file)){var owner=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));if(owner!=id)throw new Exception("This installation belongs to another Latte account. Uninstall it before switching accounts.");return;}Directory.CreateDirectory(folder);File.WriteAllBytes(file,ProtectedData.Protect(Encoding.UTF8.GetBytes(id),null,DataProtectionScope.CurrentUser));}
 public static void RequestInactiveCleanup(){var exe=Path.Combine(LicenseClient.Home,"Launcher","LatteLauncher.exe");if(File.Exists(exe)){var start=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--cleanup-inactive");System.Diagnostics.Process.Start(start);}}
}
