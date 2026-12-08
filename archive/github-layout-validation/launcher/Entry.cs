using System.Windows;
namespace LatteLauncher;
public static class Entry
{
 [STAThread] public static void Main(string[] args){
  if(LatteLicensing.AutoUpdate.Worker(args))return;
  if(args.Contains("--cleanup-inactive")){try{if(LatteLicensing.InstallBinding.Inactive()){Installer.WaitForApplicationExit().GetAwaiter().GetResult();Installer.Cleanup();}}catch{}return;}
  if(args.Contains("--cleanup")){try{if(Installer.PromotionCleanupRequired().GetAwaiter().GetResult()){Installer.WaitForApplicationExit().GetAwaiter().GetResult();Installer.Uninstall();}}catch{}finally{try{Installer.Cleanup();}catch{}}return;}
  if(args.Contains("--cleanup-access")||args.Contains("--cleanup-expired")){var cleanupApp=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};cleanupApp.Startup+=async(_,_)=>{try{if(await Installer.AccessCleanupRequired()){await Installer.StopInstalledApp();OperationWindow.Run(null,"Latte access has ended","Removing External because this account no longer has valid access.",progress=>Installer.UninstallAsync(progress));}}catch{}finally{cleanupApp.Shutdown();}};cleanupApp.Run();return;}
  var app=new Application();app.DispatcherUnhandledException+=(_,e)=>{MessageBox.Show(e.Exception.Message,"Latte");e.Handled=true;};
  app.ShutdownMode=ShutdownMode.OnExplicitShutdown;app.Startup+=(_,_)=>{if(!args.Contains("--preview")&&!LatteLicensing.UpdateScreen.Run("launcher")){app.Shutdown();return;}if(!args.Contains("--preview"))Installer.RefreshAppIcon();var window=new LauncherView(args.Contains("--preview"));app.MainWindow=window;app.ShutdownMode=ShutdownMode.OnMainWindowClose;window.Show();};app.Run();
 }
}
