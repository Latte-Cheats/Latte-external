using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Win32;
namespace LatteLicensing;
public sealed class LicenseClient
{
 public const string Url="https://jbwugolhefouvvsjdoja.supabase.co";
 public const string Key="sb_publishable_pif1fP5KWCrgXO_COHuiNw_lbcVEk3o";
 public static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Latte");
 public static string Device => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography","MachineGuid",null)?.ToString()??Environment.MachineName)+"|"+Environment.UserName))).ToLowerInvariant();
 readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(25)};
 public string? UserId; public string? Token; public string? Refresh; public string? Email;
 public async Task<JsonObject> Request(string path,object? body=null,HttpMethod? method=null,bool auth=false)
 {
  using var req=new HttpRequestMessage(method??HttpMethod.Post,Url+path);
  req.Headers.Add("apikey",Key);
  if(auth)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",Token??throw new Exception("Please sign in"));
  if(body!=null)req.Content=JsonContent.Create(body);
  using var response=await http.SendAsync(req);
  var data=JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject??new();
  if(!response.IsSuccessStatusCode||data["error"]!=null)throw new Exception(data["msg"]?.ToString()??data["error_description"]?.ToString()??data["error"]?.ToString()??"Service unavailable");
  return data;
 }
 public void Accept(JsonObject data){Token=data["access_token"]?.ToString();Refresh=data["refresh_token"]?.ToString();Email=data["user"]?["email"]?.ToString();UserId=data["user"]?["id"]?.ToString();}
 public async Task<JsonObject> Action(string action,string key="",string? lease=null){
  if(Token is null)throw new Exception("Please sign in");var publicKey=DeviceIdentity.PublicKey;
  var challenge=await Request("/functions/v1/latte-license",new{version=3,action="challenge",for_action=action,device=Device,public_key=publicKey},auth:true);
  var nonce=challenge["nonce"]?.ToString()??throw new Exception("Device verification unavailable");
  var signature=DeviceIdentity.Sign(string.Join("\n",nonce,action,Device,key,lease??""));
  return await Request("/functions/v1/latte-license",new{version=3,action,device=Device,key,lease,nonce,public_key=publicKey,signature},auth:true);
 }
 public void Save(){Directory.CreateDirectory(Home);var temp=Path.Combine(Home,Guid.NewGuid()+".tmp");try{File.WriteAllBytes(temp,ProtectedData.Protect(Encoding.UTF8.GetBytes(Refresh??""),null,DataProtectionScope.CurrentUser));File.Move(temp,Path.Combine(Home,"session.bin"),true);}finally{File.Delete(temp);}}
 async Task<FileStream> SessionLock(){Directory.CreateDirectory(Home);for(int attempt=0;attempt<150;attempt++){try{return new FileStream(Path.Combine(Home,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){await Task.Delay(100);}}throw new Exception("Another Latte session check is still running. Please retry.");}
 public async Task Restore(){using var guard=await SessionLock();var refresh=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(Home,"session.bin")),null,DataProtectionScope.CurrentUser));Accept(await Request("/auth/v1/token?grant_type=refresh_token",new{refresh_token=refresh}));Save();}

 public void Forget(){Token=Refresh=null;File.Delete(Path.Combine(Home,"session.bin"));}
}
