using System.Windows;
namespace LatteLauncher;
public static class Entry
{
 [STAThread] public static void Main(string[] args){
  if(args.Contains("--cleanup")){try{Installer.Cleanup();}catch{}return;}
  var app=new Application();app.DispatcherUnhandledException+=(_,e)=>{MessageBox.Show(e.Exception.Message,"Latte");e.Handled=true;};
  app.Run(new LauncherWindow(args.Contains("--preview")));
 }
}
