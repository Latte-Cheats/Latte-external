using System.Security.Cryptography;
using System.Text;
using LatteLicensing;
public static class SecurityLocal{
 public static void Run(){
  var publicKey=DeviceIdentity.PublicKey;using var rsa=RSA.Create();rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);
  var text="nonce\nstart\ndevice\n\n";var signature=Convert.FromBase64String(DeviceIdentity.Sign(text));
  if(!rsa.VerifyData(Encoding.UTF8.GetBytes(text),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new Exception("Signature failed");
  if(rsa.VerifyData(Encoding.UTF8.GetBytes(text+"tampered"),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new Exception("Tampering accepted");
  Console.WriteLine("PASS device signature and tampered request rejection");
  if(DeviceIdentity.PublicKey!=publicKey)throw new Exception("Unstable device key");Console.WriteLine("PASS stable device public key");
  var found=false;foreach(var provider in new[]{new CngProvider("Microsoft Platform Crypto Provider"),CngProvider.MicrosoftSoftwareKeyStorageProvider})if(CngKey.Exists("Latte.DeviceIdentity.v1",provider)){
   using var key=CngKey.Open("Latte.DeviceIdentity.v1",provider);try{key.Export(CngKeyBlobFormat.Pkcs8PrivateBlob);throw new Exception("Private key export allowed");}catch(CryptographicException){Console.WriteLine("PASS non-exportable private key · "+provider.Provider);found=true;}
  }
  if(!found)throw new Exception("No protected key");
 }
}
