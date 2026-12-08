using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LatteLicensing;
namespace LatteLauncher;
public sealed partial class LauncherView{
 DispatcherTimer? backgroundTimer;bool checkingBackground;
 async Task ReconcileExternal(JsonObject access,bool background){if(!File.Exists(Installer.Exe)||!InstallBinding.BelongsTo(api.UserId))return;if(AccessState.NoAccess(access)){await Installer.StopInstalledApp();OperationWindow.Run(this,"Latte access has ended","Removing External because this account no longer has valid paid or promotional access.",p=>Installer.UninstallAsync(p));return;}if(access["device_matches"]?.GetValue<bool>()!=true)return;
 var release=await Installer.LatestRelease(api);var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(Installer.Exe).FileVersion??"0.0.0";if(!AutoUpdate.Newer(version,release["version"]!.ToString()))return;var mandatory=release["mandatory"]?.GetValue<bool>()==true;if(background&&!mandatory)return;if(Installer.AppRunning()){if(!mandatory){notice.Text="An External update will install the next time External opens.";return;}notice.Text="A required update will be applied by the running External app.";return;}
 OperationWindow.Run(this,"Update Latte External","Downloading and verifying the latest GitHub release.",async p=>{await Installer.Install(await Installer.LatestRelease(api),p);Installer.SetupLauncher();});}
 void StartBackgroundChecks(){if(preview||backgroundTimer!=null)return;backgroundTimer=BackgroundUpdates.Start("launcher",null,()=>!busy&&!checkingBackground);var checks=new DispatcherTimer{Interval=TimeSpan.FromMinutes(10)};checks.Tick+=async(_,_)=>{if(checkingBackground||busy)return;checkingBackground=true;try{await api.Restore();await ReconcileExternal(await api.Action("status"),true);}catch(Exception e){System.Diagnostics.Debug.WriteLine(e.Message);}finally{checkingBackground=false;}};Closed+=(_,_)=>checks.Stop();checks.Start();}
}
