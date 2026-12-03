using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using LatteLicensing;
public static class SecurityApi{
 public static async Task Run(){
  var api=new LicenseClient();await api.Restore();var path=Environment.GetEnvironmentVariable("LATTE_SECURITY_ENDPOINT")??"/functions/v1/latte-license-stage";var device=LicenseClient.Device;var pk=DeviceIdentity.PublicKey;
  async Task<JsonObject> Challenge(string action,string publicKey)=>await api.Request(path,new{version=2,action="challenge",for_action=action,device,public_key=publicKey},auth:true);
  async Task Reject(object body,string label){try{await api.Request(path,body,auth:true);throw new Exception("ACCEPTED "+label);}catch(Exception e)when(!e.Message.StartsWith("ACCEPTED")){Console.WriteLine("PASS "+label+": "+e.Message);}}
  var c=await Challenge("status",pk);var n=c["nonce"]!.ToString();var sig=DeviceIdentity.Sign(string.Join("\n",n,"status",device,"",""));
  var body=new{version=2,action="status",device,key="",lease=(string?)null,nonce=n,public_key=pk,signature=sig};
  var state=await api.Request(path,body,auth:true);if(state["licensed"]?.GetValue<bool>()!=true)throw new Exception("Existing license rejected");Console.WriteLine("PASS existing licensed account and registered device proof");
  await Reject(body,"single-use challenge replay rejection");
  await Reject(new{version=2,action="download",device,key="",lease=(string?)null,nonce=n,public_key=pk,signature=sig},"signature bound to action");
  using var other=RSA.Create(2048);var otherPk=Convert.ToBase64String(other.ExportSubjectPublicKeyInfo());c=await Challenge("download",otherPk);n=c["nonce"]!.ToString();sig=Convert.ToBase64String(other.SignData(Encoding.UTF8.GetBytes(string.Join("\n",n,"download",device,"","")),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
  await Reject(new{version=2,action="download",device,key="",lease=(string?)null,nonce=n,public_key=otherPk,signature=sig},"copied device ID without registered private key");
  await Reject(new{action="download",device},"legacy unsigned client rejected");
  c=await Challenge("download",pk);n=c["nonce"]!.ToString();sig=DeviceIdentity.Sign(string.Join("\n",n,"download",device,"",""));var release=await api.Request(path,new{version=2,action="download",device,key="",lease=(string?)null,nonce=n,public_key=pk,signature=sig},auth:true);
  if(release["urls"]?.AsArray().Count!=2)throw new Exception("Private download authorization failed");Console.WriteLine("PASS signed private download authorization");
 }
}
