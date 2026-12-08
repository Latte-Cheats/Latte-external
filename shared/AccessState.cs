using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
namespace LatteLicensing;
public static class AccessState
{
 public static bool NoAccess(JsonObject state)=>state["licensed"]?.GetValue<bool>()==false;
 public static bool ExpiredPromotion(JsonObject state)=>state["cleanup_required"]?.GetValue<bool>()==true&&state["licensed"]?.GetValue<bool>()!=true;
 public static void Record(JsonObject state)=>ProtectedFile.Write(Path.Combine(LicenseClient.Home,"access-state.json"),state.ToJsonString());
 public static JsonObject? Load(){var text=ProtectedFile.Read(Path.Combine(LicenseClient.Home,"access-state.json"));if(text==null)return null;try{return JsonNode.Parse(text) as JsonObject;}catch{return null;}}
 public static void RequestCleanup(){
  var exe=Path.Combine(LicenseClient.Home,"Launcher","LatteLauncher.exe");
  if(File.Exists(exe)){var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};info.ArgumentList.Add("--cleanup-access");Process.Start(info);}
 }
}
