using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace LatteLicensing;
// DPAPI-scoped per-user storage. Writes via a temp file + Move so a crash mid-write
// never leaves a half-encrypted payload. Reads surface IOException if the file is
// absent or tampered so callers can treat it as "no record".
public static class ProtectedFile
{
 public static void Write(string path,string text)
 {
  Directory.CreateDirectory(Path.GetDirectoryName(path)!);
  var temp=path+".tmp";
  try{File.WriteAllBytes(temp,ProtectedData.Protect(Encoding.UTF8.GetBytes(text),null,DataProtectionScope.CurrentUser));File.Move(temp,path,true);}
  finally{if(File.Exists(temp))try{File.Delete(temp);}catch{}}
 }
 public static string? Read(string path)
 {
  if(!File.Exists(path))return null;
  try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));}
  catch(CryptographicException){try{File.Delete(path);}catch{}return null;}
 }
 public static void Delete(string path){if(File.Exists(path))try{File.Delete(path);}catch{}}
}
