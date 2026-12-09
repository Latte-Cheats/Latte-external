using System;
using System.IO;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LatteLicensing;
namespace Latte;
public static class LicenseGate
{
 public static string Username {get;private set;}="LatteUser"; static readonly LicenseClient api=new();static string? lease;static DispatcherTimer? timer,deadlineTimer;static bool renewing;
 static void StopAccess(JsonObject? state=null,bool forgetSession=false){timer?.Stop();deadlineTimer?.Stop();foreach(Window window in Application.Current.Windows)window.Hide();if(state is not null&&AccessState.NoAccess(state))AccessState.RequestCleanup();if(forgetSession)try{api.Forget();}catch{}Application.Current.Shutdown();}
 static bool Suspicious(Exception e){var m=e.Message??"";return m.Contains("signature",StringComparison.OrdinalIgnoreCase)||m.Contains("Session expired")||m.Contains("already running")||m.Contains("remembered device",StringComparison.OrdinalIgnoreCase)||m.Contains("Invalid device",StringComparison.OrdinalIgnoreCase);}
 static bool ClockDrifted(JsonObject state){var server=state["server_now"]?.ToString();if(server==null||!DateTimeOffset.TryParse(server,out var s))return false;return Math.Abs((DateTimeOffset.UtcNow-s).TotalMinutes)>5;}
 static void ApplyDeadline(JsonObject state){
  AccessState.Record(state);deadlineTimer?.Stop();if(state["entitlement"]?.ToString()!="holiday")return;
  var duration=DateTimeOffset.Parse(state["expires_at"]!.ToString())-DateTimeOffset.Parse(state["server_now"]!.ToString());var elapsed=Stopwatch.StartNew();
  deadlineTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  deadlineTimer.Tick+=async(_,_)=>{if(elapsed.Elapsed<duration||renewing)return;renewing=true;try{await api.Restore();var current=await api.Action("status");if(current["licensed"]?.GetValue<bool>()==true)ApplyDeadline(current);else StopAccess(current);}catch{StopAccess();}finally{renewing=false;}};
  deadlineTimer.Start();
 }
 public static async Task<bool> Open(){
  // Dev-build bypass matching UpdateScreen.Run: version 99.x local builds skip the license round-trip
  // (same DPAPI / SessionLock / Supabase hang risks under UAC elevation), run with a synthetic user.
  var ver=System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
  if(ver!=null&&ver.Major>=90){Username="LatteDev";return true;}
  try{
   await api.Restore();var result=await api.Action("start");
   if(result["licensed"]?.GetValue<bool>()!=true){if(AccessState.NoAccess(result)){AccessState.Record(result);AccessState.RequestCleanup();return false;}throw new Exception("A valid license is required");}
   if(ClockDrifted(result))throw new Exception("Clock drift exceeds 5 minutes - signature replay risk");
   lease=result["lease"]?.ToString()??throw new Exception("Session unavailable");ApplyDeadline(result);InstallBinding.Bind(api.UserId!);var user=await api.Request("/auth/v1/user",method:System.Net.Http.HttpMethod.Get,auth:true);Username=user["user_metadata"]?["display_name"]?.ToString()??"";if(string.IsNullOrWhiteSpace(Username))Username=api.Email?.Split('@')[0]??"LatteUser";
   InstallBinding.Touch();
   timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(40)};
   timer.Tick+=async(_,_)=>{if(renewing)return;renewing=true;try{await api.Restore();var response=await api.Action("heartbeat",lease:lease);if(response["licensed"]?.GetValue<bool>()!=true){StopAccess(response);return;}if(ClockDrifted(response)){StopAccess(forgetSession:true);return;}ApplyDeadline(response);InstallBinding.Touch();}catch(Exception e){if(Suspicious(e))StopAccess(forgetSession:true);else StopAccess();}finally{renewing=false;}};
   timer.Start();return true;
  }catch(Exception e){if(Suspicious(e))try{api.Forget();}catch{}LaunchNotice.Show("Latte needs your account",e.Message+". Open Latte Launcher to sign in and activate.");return false;}
 }
 public static async Task Close(){if(Application.Current?.Dispatcher.CheckAccess()==true){timer?.Stop();deadlineTimer?.Stop();}var active=lease;lease=null;if(active!=null)try{await api.Action("stop",lease:active);}catch{}}
}
