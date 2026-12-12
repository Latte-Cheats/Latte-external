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
        // Daemon mode runs headless for the whole session, holding Roblox handles so the UI can attach even if Roblox
        // started first. Started by the UI on first launch and parked under HKCU\...\Run for auto-start at login.
        if (args.Contains("--daemon")) { Latte.Modules.AttachDaemon.RunUntilExit(); return; }
        // Preview and smoke runs use their own mutex so they can render beside a running Latte.
        bool preview = args.Contains("--smoke-test") || args.Contains("--preview");
        using var mutex = new Mutex(true, preview ? "Local\\LatteCopperOverlayPreview" : "Local\\LatteCopperOverlay", out var first);
        if (!first) { var noticeApp=new Application();noticeApp.Run(new LaunchNotice("Latte is already running","Open Roblox Player and press Delete to show the menu, or use the Latte system tray icon."));return; }
        Latte.Modules.AttachDaemon.EnsureInstalledAndRunning();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // The latte-gy visual shell owns the whole look. Merge its theme, icon and control dictionaries into the
        // application resources so every FindResource in the GUI partials resolves. The theme file at index 0 is
        // swapped by the GUI's own SetTheme() at runtime when the user flips Dark/Light.
        foreach (var uri in new[] { "/Themes/Dark.xaml", "/Themes/Icons.xaml", "/Themes/Controls.xaml" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,"+uri, UriKind.Absolute) });
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "error.log"), e.Exception.ToString());
            e.Handled = true; app.Shutdown(1);
        };
#if DEBUG
        // Development-only lifecycle check; not compiled into distributed builds.
        if(args.Contains("--overlay-test"))
        {
            _host=new OverlayHost(app,true);
            var end=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(45)};
            end.Tick+=(_,_)=>{end.Stop();app.Shutdown();};end.Start();
            app.Run();return;
        }
#endif
#if DEBUG
        if (args.Contains("--smoke-test") || args.Contains("--preview"))
        {
            var window = new MenuWindow();
            window.ShowInTaskbar = true; window.Width = 1440; window.Height = 900;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.CloseRequested += () => app.Shutdown();
            if (args.Contains("--smoke-test")) window.Loaded += async (_, _) =>
            {
                await window.SmokeTest(); await Latte.Modules.LocalHudModule.SmokeTest(); OverlayHost.TestPolicy(); app.Shutdown();
            };
            window.Show();
        }
        else
#endif
        app.Startup += async (_, _) =>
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
