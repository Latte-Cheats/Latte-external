using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LatteLicensing;
namespace Latte;
public static class LicenseGate
{
 static readonly LicenseClient api=new();static string? lease;static DispatcherTimer? timer;static bool renewing;
 public static async Task<bool> Open()
 {
  try{
   await api.Restore();var result=await api.Action("start");
   if(result["licensed"]?.GetValue<bool>()!=true)throw new Exception("A valid license is required");
   lease=result["lease"]?.ToString()??throw new Exception("Session unavailable");
   File.WriteAllText(Path.Combine(LicenseClient.Home,"last-used.txt"),DateTime.UtcNow.ToString("O"));
   timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(40)};
   timer.Tick+=async(_,_)=>{if(renewing)return;renewing=true;try{await api.Restore();var response=await api.Action("heartbeat",lease:lease);if(response["licensed"]?.GetValue<bool>()!=true)throw new Exception("License expired");File.WriteAllText(Path.Combine(LicenseClient.Home,"last-used.txt"),DateTime.UtcNow.ToString("O"));}catch{timer.Stop();MessageBox.Show("Your Latte session could not be renewed. Please sign in through the launcher.","Latte");Application.Current.Shutdown();}finally{renewing=false;}};
   timer.Start();return true;
  }catch(Exception e){MessageBox.Show(e.Message+". Open Latte Launcher to sign in and activate.","Latte activation");return false;}
 }
 public static async Task Close(){timer?.Stop();if(lease!=null)try{await api.Action("stop",lease:lease);}catch{}}
}
