using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Latte;

/// <summary>
/// Checks the installed Roblox player against the one build Latte is made for. On a mismatch the menu
/// stays hidden and a small screen offers the right build (download is visual only) and a desktop shortcut.
/// </summary>
public partial class MenuWindow
{
    private const string WantVersion = "0.749.0.7491426";
    private const string WantHash = "version-a6be0dc9d0dd480e";
    private const uint WantImageSize = 156_057_600;

    private sealed record RobloxBuild(string Version, string Hash, uint ImageSize, string Exe);

    /// <summary>--mismatch forces the screen (screenshots); --build-ok skips the check.</summary>
    private bool? _shotMismatch;
    private DispatcherTimer? _buildTimer;

    private static string RobloxVersionsDir =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");

    /// <summary>The build Roblox will actually launch. Checks (in order): the Latte side-install at
    /// %LOCALAPPDATA%\Latte\RobloxPinned\{WantHash}\ (that's where RobloxInstaller lands the real download, which is
    /// also what the Latte Client shortcut points at); the pinned folder inside Roblox's own Versions dir if the
    /// user has the stock Roblox install at that hash; else the newest Roblox version folder as a fallback.</summary>
    private static RobloxBuild? FindRobloxBuild()
    {
        try
        {
            // 1. Real Latte-pinned install.
            var pinnedLatte = Latte.RobloxInstaller.PlayerExe(WantHash);
            if (File.Exists(pinnedLatte)) return new RobloxBuild(WantVersion, WantHash, WantImageSize, pinnedLatte);
            // 2. Pinned folder inside Roblox's Versions dir.
            if (Directory.Exists(RobloxVersionsDir))
            {
                var pinned = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
                if (File.Exists(pinned)) return ReadBuild(pinned);
                var exe = Directory.EnumerateDirectories(RobloxVersionsDir, "version-*")
                    .Select(d => System.IO.Path.Combine(d, "RobloxPlayerBeta.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                return exe == null ? null : ReadBuild(exe);
            }
            return null;
        }
        catch { return null; }
    }

    private static RobloxBuild? ReadBuild(string exe)
    {
        try
        {
            var fv = FileVersionInfo.GetVersionInfo(exe);
            string version = $"{fv.FileMajorPart}.{fv.FileMinorPart}.{fv.FileBuildPart}.{fv.FilePrivatePart}";
            string hash = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(exe)) ?? "";
            return new RobloxBuild(version, hash, ReadImageSize(exe), exe);
        }
        catch { return null; }
    }

    /// <summary>SizeOfImage from the PE optional header (the size Roblox takes in memory), 0 if unreadable.</summary>
    private static uint ReadImageSize(string exe)
    {
        try
        {
            using var fs = File.OpenRead(exe);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt16() != 0x5A4D) return 0;            // MZ
            fs.Position = 0x3C;
            int pe = br.ReadInt32();
            if (pe <= 0 || pe > fs.Length - 0x100) return 0;
            fs.Position = pe;
            if (br.ReadUInt32() != 0x00004550) return 0;          // PE\0\0
            fs.Position = pe + 24 + 56;                           // optional header → SizeOfImage
            return br.ReadUInt32();
        }
        catch { return 0; }
    }

    // The hash (version-* folder name) is the Roblox build identity - each Roblox release gets its own folder. The
    // PE file-version string and PE image size both drift with signing / patching inside a single build's lifetime,
    // so neither is a reliable identity signal. The user hit a false mismatch where the right folder was installed
    // but the file version read as 0.749.0.20322 instead of the pinned 0.749.0.7491426 - same folder, same hash,
    // same build. Matching on hash alone is the stable check.
    private static bool Matches(RobloxBuild b) =>
        b.Hash.Equals(WantHash, StringComparison.OrdinalIgnoreCase);

    private static string Bytes(uint n) => n == 0 ? "image size unknown" : $"image size {n:N0} bytes";

    /// <summary>Runs once the window is up. Returns true when the mismatch screen took over.</summary>
    private bool CheckBuild()
    {
        if (_shotMismatch == false || (Headless && _shotMismatch != true)) return false;
        var have = _shotMismatch == true
            ? new RobloxBuild("0.750.0.7501133", "version-70bb79661b974de9", 159_334_400, "")
            : FindRobloxBuild();
        if (have != null && Matches(have)) { Log("OK", $"Roblox build {have.Version} matches"); return false; }
        ShowBuildMismatch(have);
        return true;
    }

    private void ShowBuildMismatch(RobloxBuild? have)
    {
        BuildWantVersion.Text = WantVersion;
        BuildWantHash.Text = WantHash;
        BuildWantSize.Text = Bytes(WantImageSize);
        if (have == null)
        {
            BuildTitle.Text = "Roblox not found";
            BuildBody.Text = "Latte couldn't find Roblox on this PC. Download the build Latte is made for to continue.";
            BuildHaveVersion.Text = "Not installed";
            BuildHaveHash.Text = "no Roblox player found";
            BuildHaveSize.Text = "";
        }
        else
        {
            BuildTitle.Text = "Roblox build mismatch";
            BuildBody.Text = $"You're on Roblox {have.Version}, but Latte is made for {WantVersion}. Download the right build to continue, or skip for now.";
            BuildHaveVersion.Text = have.Version;
            BuildHaveHash.Text = have.Hash;
            BuildHaveSize.Text = Bytes(have.ImageSize);
        }
        BuildShortcutText.Text = $"Create a desktop shortcut for Roblox {WantVersion}";
        Frame.Visibility = Visibility.Collapsed;      // no main menu while the build is wrong
        ShadowHost.Visibility = Visibility.Collapsed;
        BuildLayer.Visibility = Visibility.Visible;
        Log("WARN", have == null ? "Roblox not found" : $"Build mismatch: {have.Version}, needs {WantVersion}");
    }

    /// <summary>Once the build is sorted (or skipped): the first-start tutorial, if it hasn't been seen.</summary>
    private void AfterBuildCheck()
    {
        if (!_tutorialDone && !Headless) ShowTour(0);
    }

    private void HideBuildMismatch()
    {
        _buildTimer?.Stop();
        BuildLayer.Visibility = Visibility.Collapsed;
        Frame.Visibility = Visibility.Visible;
        ShadowHost.Visibility = Visibility.Visible;
    }

    private void BuildSkip_Click(object sender, RoutedEventArgs e)
    {
        Log("WARN", "Build check skipped · features may not line up with this Roblox build");
        HideBuildMismatch();
        AfterBuildCheck();
    }

    private System.Threading.CancellationTokenSource? _installCts;
    private async void BuildDownload_Click(object sender, RoutedEventArgs e)
    {
        BuildDownload.IsEnabled = BuildSkip.IsEnabled = BuildShortcut.IsEnabled = false;
        BuildProgressPanel.Visibility = Visibility.Visible;
        BuildDownloadText.Text = "Downloading…";
        BuildProgress.Value = 0; BuildProgressPct.Text = "0%";
        BuildProgressText.Text = $"Fetching Roblox {WantHash} package manifest…";
        _installCts = new System.Threading.CancellationTokenSource();
        // Marshal RobloxInstaller.Progress reports onto the UI thread. The installer runs the download/extract on
        // a worker thread so the window stays responsive.
        var progress = new System.Progress<Latte.RobloxInstaller.Progress>(p =>
        {
            BuildProgress.Value = p.Percent;
            BuildProgressPct.Text = $"{p.Percent:0}%";
            BuildProgressText.Text = p.Message;
        });
        try
        {
            await Latte.RobloxInstaller.Install(WantHash, progress, _installCts.Token);
            Log("OK", $"Roblox {WantVersion} installed to {Latte.RobloxInstaller.VersionDir(WantHash)}");
            CreateBuildShortcut();
            BuildDownloadText.Text = "Done";
            await Task.Delay(400);
            ShowRelaunchStep();
        }
        catch (OperationCanceledException)
        {
            Log("WARN", "Install cancelled");
            BuildDownloadText.Text = "Download build";
            BuildDownload.IsEnabled = BuildSkip.IsEnabled = BuildShortcut.IsEnabled = true;
            BuildProgressPanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log("ERR", "Install failed: " + ex.Message);
            BuildProgressText.Text = "Install failed: " + ex.Message;
            BuildDownloadText.Text = "Retry";
            BuildDownload.IsEnabled = BuildSkip.IsEnabled = true;
        }
    }

    /// <summary>After install: Roblox is still running the wrong build in memory. Tell the user what to do now and
    /// give them a button that kills the current Roblox and opens Latte Client.</summary>
    private void ShowRelaunchStep()
    {
        BuildTitle.Text = "Install done - close Roblox and open Latte Client";
        BuildBody.Text = $"Roblox {WantVersion} is installed and the Latte Client shortcut is on your desktop. Close the Roblox you have open now, then open Latte Client (the shortcut Latte just made) so Latte attaches to the right build.";
        BuildHaveVersion.Text = "Latte Client shortcut";
        BuildHaveHash.Text = "on your desktop";
        BuildHaveSize.Text = "";
        BuildShortcut.Visibility = Visibility.Collapsed;
        BuildProgressPanel.Visibility = Visibility.Collapsed;
        BuildDownloadText.Text = "Close Roblox && launch Latte Client";
        BuildDownload.Click -= BuildDownload_Click;
        BuildDownload.Click += BuildRelaunch_Click;
        BuildDownload.IsEnabled = BuildSkip.IsEnabled = true;
        BuildSkip.Content = "Later";
    }

    private void BuildRelaunch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta"))
                try { p.Kill(entireProcessTree: true); } catch { }
            Log("OK", "Closed running Roblox players");
        }
        catch (Exception ex) { Log("WARN", "Could not close Roblox: " + ex.Message); }
        try
        {
            string lnk = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Latte Client.lnk");
            if (File.Exists(lnk)) Process.Start(new ProcessStartInfo(lnk) { UseShellExecute = true });
            else
            {
                string exe = Latte.RobloxInstaller.PlayerExe(WantHash);
                if (!File.Exists(exe)) exe = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
                if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            Log("OK", "Launched Latte Client");
        }
        catch (Exception ex) { Log("WARN", "Could not launch Latte Client: " + ex.Message); }
        HideBuildMismatch();
        AfterBuildCheck();
    }

    /// <summary>A desktop shortcut straight to the right build's player, when that build is on this PC. Prefers the
    /// Latte-side pinned install at %LOCALAPPDATA%\Latte\RobloxPinned\{hash}\ because that's the build Latte knows
    /// matches the memory layout; falls back to Roblox's own Versions folder if the stock install is at that hash.</summary>
    private void CreateBuildShortcut()
    {
        if (Headless) { Log("INFO", "Desktop shortcut skipped in test mode"); return; }
        string exe = Latte.RobloxInstaller.PlayerExe(WantHash);
        if (!File.Exists(exe)) exe = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
        if (!File.Exists(exe)) { Log("WARN", $"Shortcut not made: {WantHash} isn't on this PC"); return; }
        try
        {
            string lnk = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Latte Client.lnk");
            var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell missing");
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);
            // Icon lives in Latte.exe itself (ApplicationIcon in Latte.csproj points at launcher/Assets/Latte.ico).
            string latteExe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            sc.IconLocation = File.Exists(latteExe) ? latteExe + ",0" : exe + ",0";
            sc.Description = $"Latte Client - Roblox {WantVersion} ({WantHash})";
            sc.Save();
            Log("OK", $"Desktop shortcut made: Latte Client (-> Roblox {WantVersion})");
        }
        catch (Exception ex) { Log("WARN", "Shortcut not made: " + ex.Message); }
    }
}
