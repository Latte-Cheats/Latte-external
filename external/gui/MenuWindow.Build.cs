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

    /// <summary>The build Roblox will actually launch. Prefers the pinned build when it exists, because that's the
    /// one the Latte Client shortcut targets - otherwise the newest version folder that holds the player (the one
    /// a fresh roblox:// click would load).</summary>
    private static RobloxBuild? FindRobloxBuild()
    {
        try
        {
            if (!Directory.Exists(RobloxVersionsDir)) return null;
            var pinned = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
            if (File.Exists(pinned)) return ReadBuild(pinned);
            var exe = Directory.EnumerateDirectories(RobloxVersionsDir, "version-*")
                .Select(d => System.IO.Path.Combine(d, "RobloxPlayerBeta.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            return exe == null ? null : ReadBuild(exe);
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

    private void BuildDownload_Click(object sender, RoutedEventArgs e)
    {
        BuildDownload.IsEnabled = BuildSkip.IsEnabled = BuildShortcut.IsEnabled = false;
        BuildProgressPanel.Visibility = Visibility.Visible;
        BuildDownloadText.Text = "Downloading…";
        double pct = 0;
        var rng = new Random();
        _buildTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Headless ? 15 : 60) };
        _buildTimer.Tick += (_, _) =>
        {
            pct = Math.Min(100, pct + 0.6 + rng.NextDouble() * 1.8);
            BuildProgress.Value = pct;
            BuildProgressPct.Text = $"{pct:0}%";
            BuildProgressText.Text = pct < 85 ? $"Downloading Roblox {WantVersion}…" : pct < 100 ? "Installing…" : "Done";
            if (pct < 100) return;
            _buildTimer!.Stop();
            Log("OK", $"Roblox {WantVersion} ready");
            // Always create the shortcut - the user asked for Latte Client to be there after install.
            CreateBuildShortcut();
            BuildDownloadText.Text = "Done";
            Dispatcher.BeginInvoke(async () => { await Task.Delay(600); ShowRelaunchStep(); });
        };
        _buildTimer.Start();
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
                string exe = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
                if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            Log("OK", "Launched Latte Client");
        }
        catch (Exception ex) { Log("WARN", "Could not launch Latte Client: " + ex.Message); }
        HideBuildMismatch();
        AfterBuildCheck();
    }

    /// <summary>A desktop shortcut straight to the right build's player, when that build is on this PC.</summary>
    private void CreateBuildShortcut()
    {
        if (Headless) { Log("INFO", "Desktop shortcut skipped in test mode"); return; }
        string exe = System.IO.Path.Combine(RobloxVersionsDir, WantHash, "RobloxPlayerBeta.exe");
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
