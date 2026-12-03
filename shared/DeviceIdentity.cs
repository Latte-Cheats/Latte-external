using System;
using System.Security.Cryptography;
using System.Text;
namespace LatteLicensing;
public static class DeviceIdentity
{
 const string Name="Latte.DeviceIdentity.v1";
 static CngKey Open(){
  var providers=new[]{new CngProvider("Microsoft Platform Crypto Provider"),CngProvider.MicrosoftSoftwareKeyStorageProvider};
  foreach(var provider in providers)if(CngKey.Exists(Name,provider))return CngKey.Open(Name,provider);
  foreach(var provider in providers)try{return CngKey.Create(CngAlgorithm.Rsa,Name,new CngKeyCreationParameters{Provider=provider,ExportPolicy=CngExportPolicies.None,KeyUsage=CngKeyUsages.Signing,Parameters={new CngProperty("Length",BitConverter.GetBytes(2048),CngPropertyOptions.None)}});}
  catch(CryptographicException){if(CngKey.Exists(Name,provider))return CngKey.Open(Name,provider);}
  throw new CryptographicException("Windows could not create a protected device key");
 }
 public static string PublicKey{get{using var key=Open();using var rsa=new RSACng(key);return Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());}}
 public static string Sign(string text){using var key=Open();using var rsa=new RSACng(key);return Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(text),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));}
}
