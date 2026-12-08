using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Latte;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (LatteLicensing.AutoUpdate.Worker(args)) return;
        using var mutex = new Mutex(true, "Local\\LatteCopperOverlay", out var first);
        if (!first) { var noticeApp=new Application();noticeApp.Run(new LaunchNotice("Latte is already running","Open Roblox Player and press Delete to show the menu, or use the Latte system tray icon."));return; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "error.log"), e.Exception.ToString());
            e.Handled = true; app.Shutdown(1);
        };
        if (false
#if DEBUG
            || args.Contains("--smoke-test") || args.Contains("--preview")
#endif
            )
        {
            var window = new MenuWindow();
            window.ShowInTaskbar = true; window.Width = 1440; window.Height = 900;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.CloseRequested += () => app.Shutdown();
            if (args.Contains("--smoke-test")) window.Loaded += async (_, _) =>
            {
                await window.SmokeTest(); OverlayHost.TestPolicy(); app.Shutdown();
            };
            window.Show();
        }
        else app.Startup += async (_, _) =>
        {
            if(LatteLicensing.InstallBinding.Inactive()){LatteLicensing.InstallBinding.RequestInactiveCleanup();app.Shutdown();return;}
            if (!LatteLicensing.UpdateScreen.Run("app")) { app.Shutdown(); return; }
            if (await LicenseGate.Open()){ _host = new OverlayHost(app);LatteLicensing.BackgroundUpdates.Start("app",async()=>{foreach(Window window in app.Windows)window.Hide();await LicenseGate.Close();});}
            else app.Shutdown();
        };
        app.Exit += (_, _) => { System.Threading.Tasks.Task.Run(LicenseGate.Close).GetAwaiter().GetResult(); };
        app.Run();
    }
    static OverlayHost? _host;
}
