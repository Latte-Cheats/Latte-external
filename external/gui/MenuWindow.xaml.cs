using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Latte;

/// <summary>
/// Visual-only shell. Nothing here touches a game: controls exist purely for show.
/// </summary>
public partial class MenuWindow : Window
{
    private static readonly Dictionary<string, string> Subtitles = new()
    {
        ["Dashboard"] = "Configure modules, monitor status and manage your setup.",
        ["Aimbot"]    = "Fine-tune targeting, humanization and the FOV circle.",
        ["Visuals"]   = "Choose what the overlay draws and how it looks.",
        ["Character"] = "Flight, noclip, jump and walk-speed overrides with per-feature keybinds.",
        ["Misc"]      = "Interface, performance and notification preferences.",
        ["Config"]    = "Save, load and share your setups.",
        ["Console"]   = "Live output from the overlay and loader.",
        ["Games"]     = "Every supported game and the settings Latte prefers for it.",
        ["Fish"]      = "Fishing-game macros, mini-game writes and waypoint teleport.",
        ["Settings"]  = "Your account, the look of the menu, the home screen and the watermark.",
    };

    private readonly TimeSpan _sessionStart = TimeSpan.FromSeconds(42 * 60 + 17);
    private readonly DateTime _openedAt = DateTime.Now;
    private bool _isDark = true;
    private bool _ready, _themeApplied = true;
    private DateTime _notifClosedAt;
    private bool _shotNotifs, _shotProfiles, _shotBackdrop, _park;
    private double _shotScroll;
    private readonly List<Action> _afterLoad = [];   // shot/test arguments that need the settings UI built first

    // The game the (pretend) detector found. null = nothing supported is running.
    private GamePreset? _game = GamePreset.Find("Rivals");

    // --shot <file.png> [--light] [--page Name]  → render the window to a PNG and exit
    private string? _shotPath;

    public MenuWindow()
    {
        InitializeComponent();
        _ready = true;
        ParseArgs();
        SeedContent();
        InitConfigs();
        InitSettings();          // builds the theme/background tiles, loads saved settings, hooks every control
        InitSens();              // after settings: the saved configs carry the Rivals aim assist
        InitLatte();             // Latte backgrounds, the menu key and the first-start tutorial
        foreach (var a in _afterLoad) a();
        ApplyGame(_game);
        InitGames();

        ShotRoot.SizeChanged += (_, _) => UpdateChromeClips();
        InitPreview();
        InitWatermark();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => TickWatermark();
        timer.Start();
        TickWatermark();
    }

    // ---------------------------------------------------------------- theme
    private void SetTheme(bool dark)
    {
        if (!_ready) return;
        if (_isDark == dark && _themeApplied) return;
        _isDark = dark;
        _themeApplied = true;
        var dicts = Application.Current.Resources.MergedDictionaries;
        dicts[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml")
        };
        ApplyLook();   // the overrides are built from the theme's brushes: rebuild them
        DarkThemeBtn.IsChecked = dark;
        LightThemeBtn.IsChecked = !dark;
        SetDark.IsChecked = dark;
        SetLight.IsChecked = !dark;
        SaveSoon();
        ThemeIconBtn.Tag = FindResource(dark ? "Icon.Sun" : "Icon.Moon");
    }

    private void UpdateChromeClips()
    {
        double w = ShotRoot.ActualWidth, h = ShotRoot.ActualHeight;
        var m = Frame.Margin;
        if (w <= m.Left + m.Right || h <= m.Top + m.Bottom) return;
        // shadow only outside the window: nothing doubles up behind a see-through menu
        var inner = new Rect(m.Left + 0.5, m.Top + 0.5, w - m.Left - m.Right - 1, h - m.Top - m.Bottom - 1);
        ShadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(inner, 15.5, 15.5));
        // keep the glow inside the rounded corners
        FrameGrid.Clip = new RectangleGeometry(new Rect(0, 0, FrameGrid.ActualWidth, FrameGrid.ActualHeight), 15, 15);
    }

    // Checked (not Click) so keyboard, accessibility and code all switch the theme too
    private void DarkTheme_Checked(object sender, RoutedEventArgs e) => SetTheme(true);
    private void LightTheme_Checked(object sender, RoutedEventArgs e) => SetTheme(false);
    private void ThemeIcon_Click(object sender, RoutedEventArgs e) => SetTheme(!_isDark);

    // ----------------------------------------------------------- navigation
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || PageTitle is null) return;
        var name = rb.Name["Nav".Length..];
        ShowPage(name);
    }

    private void ShowPage(string name)
    {
        foreach (var page in new FrameworkElement[] { PageDashboard, PageGames, PageAimbot, PageVisuals, PageCharacter, PageFish, PageMisc, PageConfig, PageConsole, PageSettings })
            page.Visibility = page.Name == "Page" + name ? Visibility.Visible : Visibility.Collapsed;

        PageTitle.Text = name;
        Crumb.Text = name;
        PageSubtitle.Text = Subtitles.GetValueOrDefault(name, "");
        MainScroll?.ScrollToTop();
    }

    // -------------------------------------------------------- detected game
    private void ApplyGame(GamePreset? game)
    {
        _game = game;
        bool found = game != null;

        // title-bar status
        StatusText.Text = found ? "Attached" : "Not attached";
        foreach (var dot in new Shape[] { StatusDot, StatusHalo })
            dot.SetResourceReference(Shape.FillProperty, found ? "Success" : "Warning");

        // card header
        if (found) GameThumb.Background = game!.Banner;
        GameName.Text = found ? game!.Name : "No supported game detected";
        GameSub.Text = found
            ? (game!.PlaceId is { } id ? $"Place {id} · " : "") + game.Genre
            : "Open a supported game and Latte will load its game tweaks.";
        // nothing supported running: the whole card goes away (Settings can hide it too)
        UpdateHome();
        UpdateWatermarkItems();

        if (found)
        {
            PresetGameRun.Text = game!.Name.ToUpperInvariant();
            PresetNote.Text = game.Note;
            TweakList.ItemsSource = game.Tweaks;
            DashSensRow.Visibility = game.HasWeaponSens ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // -------------------------------------------------------- notifications
    private void Bell_Click(object sender, RoutedEventArgs e)
    {
        // StaysOpen=False closes the popup on the same mouse-down that clicks the bell; don't reopen it
        if ((DateTime.Now - _notifClosedAt).TotalMilliseconds < 250) return;
        NotifPopup.IsOpen = true;
    }

    private void NotifPopup_Closed(object? sender, EventArgs e) => _notifClosedAt = DateTime.Now;

    private void MarkRead_Click(object sender, RoutedEventArgs e)
    {
        BellBadge.Visibility = NewPill.Visibility = Visibility.Collapsed;
        Unread1.Visibility = Unread2.Visibility = Unread3.Visibility = Visibility.Hidden;
    }

    // --------------------------------------------------------- window chrome
    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) { Max_Click(sender, e); return; }
        DragMove();
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------- fake content
    private void SeedContent()
    {
        var detect = _game is { } g
            ? new[] { ("17:40:01", "OK", $"Detected {g.Name}" + (g.PlaceId is { } id ? $" (place {id})" : "")),
                      ("17:40:01", "OK", $"Loaded game tweaks for {g.Name}") }
            : new[] { ("17:40:01", "INFO", "No supported game running") };
        (string t, string lvl, string msg)[] live =
        [
            ("15:52:50", "INFO", "Waiting for a supported experience"),
            ("15:52:56", "OK",   "Overlay ready · menu key toggles Latte"),
            .. detect,
            ("17:40:02", "WARN", "Visible check unsupported on this client"),
            ("17:40:05", "INFO", "Aim Assist enabled (Mouse 5, hold)"),
            ("17:40:06", "INFO", "ESP enabled · corner boxes"),
        ];
        foreach (var l in live) AddLog(LiveLog, l.t, l.lvl, l.msg, 11);

        (string t, string lvl, string msg)[] console =
        [
            ("15:52:48", "INFO", "Latte External v3.1.23 starting"),
            ("15:52:48", "INFO", "Loaded theme: " + (_isDark ? "dark roast" : "oat milk")),
            ("15:52:49", "OK",   "Settings file found"),
            ("15:52:50", "INFO", "Waiting for a supported experience"),
            ("15:52:52", "INFO", "Gameplay modules idle"),
            ("15:52:56", "OK",   "Overlay ready · menu key toggles Latte"),
            ("17:40:02", "WARN", "Visible check unsupported on this client"),
            ("17:40:05", "INFO", "Aim Assist enabled (Mouse 5, hold)"),
            ("17:40:06", "INFO", "ESP enabled · corner boxes"),
            ("17:41:10", "ERR",  "Update server timed out, retrying in 30s"),
            ("17:41:40", "OK",   "Up to date"),
        ];
        foreach (var l in console) AddLog(ConsoleLog, l.t, l.lvl, l.msg, 12);
    }

    /// <summary>Adds a line to the Live Log (and the console) stamped with the current time.</summary>
    private void Log(string level, string msg)
    {
        var t = DateTime.Now.ToString("HH:mm:ss");
        AddLog(LiveLog, t, level, msg, 11);
        AddLog(ConsoleLog, t, level, msg, 12);
        if (LiveLog.Parent is ScrollViewer sv) sv.ScrollToBottom();
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LiveLog.Children.Clear();

    private static void AddLog(Panel target, string time, string level, string msg, double size)
    {
        // time | level | message (message wraps with a hanging indent)
        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var row = new Grid { Margin = new Thickness(0, 2, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(size * 3.4) });
        row.ColumnDefinitions.Add(new ColumnDefinition());

        TextBlock Cell(string text, int col, string brush)
        {
            var t = new TextBlock { Text = text, FontFamily = mono, FontSize = size, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            Grid.SetColumn(t, col);
            row.Children.Add(t);
            return t;
        }

        Cell(time, 0, "Text.Muted").Margin = new Thickness(0, 0, 8, 0);
        Cell(level, 1, level switch
        {
            "OK" => "Success",
            "WARN" => "Warning",
            "ERR" => "Danger",
            _ => "Accent",
        }).FontWeight = FontWeights.SemiBold;
        Cell(msg, 2, "Text.Secondary");
        target.Children.Add(row);
    }

    // ---------------------------------------------------- screenshot mode
    private void ParseArgs()
    {
        var args = Environment.GetCommandLineArgs();
        bool park = false;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--shot" when i + 1 < args.Length: _shotPath = args[++i]; break;
                case "--light": SetTheme(false); break;
                case "--notifs": _shotNotifs = true; break;
                case "--pick" when i + 1 < args.Length: _pickGame = args[++i]; break;
                case "--game" when i + 1 < args.Length: _game = GamePreset.Find(args[++i]); break;
                case "--profiles": _shotProfiles = true; break;
                case "--backdrop": _shotBackdrop = true; break;
                case "--park": park = true; break;   // run off-screen without stealing focus (automated checks)
                case "--opacity" when i + 1 < args.Length: { var v = Num(args[++i]); _afterLoad.Add(() => MsOp.Value = v); break; }
                case "--accent" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => SelectAccent(v)); break; }
                case "--bg" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => SelectBackdrop(v)); break; }
                case "--hue" when i + 1 < args.Length: { var v = Num(args[++i]); _afterLoad.Add(() => { AccentHue.Value = v; SelectAccent("Custom"); }); break; }
                case "--sidebar" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => SelectSidebar(v)); break; }
                case "--media-main" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => UseMediaFile(false, v, copy: false)); break; }
                case "--media-side" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => UseMediaFile(true, v, copy: false)); break; }
                case "--fx-main" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => FxFor(false, v)); break; }
                case "--fx-side" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => FxFor(true, v)); break; }
                case "--media-tab-side": _afterLoad.Add(() => MediaTabSide.IsChecked = true); break;
                case "--video-at" when i + 1 < args.Length: _shotVideoAt = Num(args[++i]); break;
                case "--persist": _persistTest = Environment.GetEnvironmentVariable("LATTE_SETTINGS_DIR") is { Length: > 0 }; break;
                case "--use-media" when i + 2 < args.Length: { bool sd = args[++i] == "side"; var v = args[++i]; _afterLoad.Add(() => UseMediaFile(sd, v, copy: !NoSave)); break; }
                case "--save-and-quit" when i + 1 < args.Length:
                {
                    var secs = Num(args[++i]);
                    _afterLoad.Add(async () => { await Task.Delay(TimeSpan.FromSeconds(secs)); SaveSettings(); Environment.Exit(0); });
                    break;
                }
                case "--sens-pick": _shotSensPick = ""; break;
                case "--mismatch": _shotMismatch = true; break;
                case "--build-ok": _shotMismatch = false; break;
                case "--tour" when i + 1 < args.Length: { var v = (int)Num(args[++i]); _shotTour = v; _afterLoad.Add(() => _tutorialDone = true); break; }
                case "--latte" when i + 2 < args.Length:
                {
                    var id = args[++i]; bool vid = args[++i] == "video";
                    _afterLoad.Add(() => { if (LatteBackgrounds.FirstOrDefault(l => l.Id == id) is { } lb) ApplyLatte(lb, vid); });
                    break;
                }
                case "--sens-exclude" when i + 2 < args.Length: { var w = args[++i]; var v = Num(args[++i]); _afterLoad.Add(() => { AddExclusion(w); if (SensRow(w) is { } r) r.Value = v; }); break; }
                case "--sens-all" when i + 1 < args.Length: { var v = Num(args[++i]); _afterLoad.Add(() => SetAllSens(v)); break; }
                case "--sens-search" when i + 1 < args.Length: { _shotSensPick = args[++i]; break; }
                case "--load-config" when i + 1 < args.Length:
                {
                    var v = args[++i];
                    _afterLoad.Add(() => { foreach (var c in _configs) c.IsActive = c.Name == v; UpdateConfigCounts(); LoadSens(); });
                    break;
                }
                case "--shine-off": _afterLoad.Add(() => ShineSwitch.IsChecked = false); break;
                case "--user" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => { UsernameBox.Text = v; SaveUsername_Click(this, new RoutedEventArgs()); }); break; }
                case "--avatar-col" when i + 1 < args.Length: { var v = int.Parse(args[++i]); _afterLoad.Add(() => PickAvatarColour(v)); break; }
                case "--mods" when i + 1 < args.Length: { var v = args[++i]; _afterLoad.Add(() => { if (FindName("HomeMods" + v) is RadioButton r) r.IsChecked = true; }); break; }
                case "--no-preview": _afterLoad.Add(() => HomePreview.IsChecked = false); break;
                case "--no-log": _afterLoad.Add(() => HomeLog.IsChecked = false); break;
                case "--scroll" when i + 1 < args.Length: _shotScroll = Num(args[++i]); break;
                case "--cfg-edit" when i + 1 < args.Length: { var v = int.Parse(args[++i]); _afterLoad.Add(() => BeginRename(_configs[v])); break; }
                case "--cfg-del" when i + 1 < args.Length: { var v = int.Parse(args[++i]); _afterLoad.Add(() => _configs[v].Mode = ConfigItem.RowMode.ConfirmDelete); break; }
                case "--yaw" when i + 1 < args.Length: _yaw = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--zoom" when i + 1 < args.Length: _zoom = _zoomTarget = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--anim-t" when i + 1 < args.Length: _frozenAnimTime = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--pose" when i + 1 < args.Length:
                    _frozenPhase = Math.Max(0, Array.IndexOf(CycleNames, args[++i].ToUpperInvariant()));
                    break;
                case "--box" when i + 1 < args.Length: EspBoxType.SelectedIndex = int.Parse(args[++i]); break;
                case "--esp-off": EspMaster.IsChecked = false; break;
                case "--esp-all":
                    foreach (var cb in new[] { EspSkeleton, EspHeadDot, EspTracers, EspLook }) cb.IsChecked = true;
                    break;
                case "--chams": EspChams.IsChecked = true; break;
                case "--page" when i + 1 < args.Length:
                    var p = args[++i];
                    _afterLoad.Add(() => { if (FindName("Nav" + p) is RadioButton rb) rb.IsChecked = true; });
                    break;
            }
        }

        _park = park;
        if (_shotPath != null || park)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -5000;
            Top = 0;
            ShowActivated = false;
            ShowInTaskbar = false;
            _frozen = _shotPath != null;
        }
    }

    private static double Num(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    private bool Headless => _shotPath != null || _park;
    // test mode normally never touches settings; --persist (with LATTE_SETTINGS_DIR) checks saving and loading
    private bool _persistTest;
    /// <summary>Screenshot mode: open the "Add exclusion" dropdown (with this search text) once the page is laid out.</summary>
    private string? _shotSensPick;
    /// <summary>Screenshot / test option: open the tutorial on this step once the window is up.</summary>
    private int? _shotTour;
    private bool NoSave => Headless && !_persistTest;

    protected override async void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_shotPath == null)
        {
            if (_shotTour is { } t) { UpdateLayout(); ShowTour(t); }   // automated checks open the tutorial here
            return;
        }

        if (_shotNotifs) NotifPopup.IsOpen = true;
        if (_shotProfiles) ProfilePopup.IsOpen = true;
        if (_shotScroll > 0) MainScroll.ScrollToVerticalOffset(_shotScroll);
        if (_shotTour is { } tourStep) { UpdateLayout(); ShowTour(tourStep); }
        if (_shotSensPick != null)
        {
            UpdateLayout();
            OpenSensPicker();
            SensPickSearch.Text = _shotSensPick;
        }

        await WaitForVideos();
        await Task.Delay(900); // let toggle animations settle
        var dpi = VisualTreeHelper.GetDpi(this);
        var root = ShotRoot;

        // Popups live in their own windows, so draw them onto the capture by hand.
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (_shotBackdrop) DrawSampleBackdrop(dc, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            if (_shotNotifs) DrawPopup(dc, NotifPopup, BellBtn, NotifPopup.HorizontalOffset);
            if (_shotProfiles) DrawPopup(dc, ProfilePopup, ProfileBtn, ProfilePopup.HorizontalOffset);
            if (SensPickPopup.IsOpen) DrawPopup(dc, SensPickPopup, SensAddBtn, SensAddBtn.ActualWidth - SensPickBox.Width - SensPickBox.Margin.Left);
        }

        var bmp = new RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(dv);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(_shotPath)) enc.Save(fs);
        Environment.Exit(0); // an open StaysOpen=False popup can stall a normal Shutdown
    }

    // A stand-in "desktop" so a screenshot can show the see-through menu (screenshot mode only)
    private static void DrawSampleBackdrop(DrawingContext dc, Rect r)
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x23, 0x4E, 0x6E), Color.FromRgb(0x6A, 0x2F, 0x52), 35), null, r);
        void Blob(double x, double y, double rad, Color c) =>
            dc.DrawEllipse(new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B)), null, new Point(r.Width * x, r.Height * y), rad, rad);
        Blob(0.2, 0.25, 420, Color.FromArgb(200, 0x3F, 0xB8, 0xC9));
        Blob(0.78, 0.7, 480, Color.FromArgb(190, 0xF2, 0x8C, 0x4B));
        Blob(0.55, 0.1, 300, Color.FromArgb(150, 0xF5, 0xD6, 0x6B));
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
        for (double x = 0; x < r.Width; x += 60) dc.DrawLine(grid, new Point(x, 0), new Point(x, r.Height));
        for (double y = 0; y < r.Height; y += 60) dc.DrawLine(grid, new Point(0, y), new Point(r.Width, y));
    }

    private void DrawPopup(DrawingContext dc, System.Windows.Controls.Primitives.Popup popup, FrameworkElement anchor, double xOffset)
    {
        if (popup.Child is not FrameworkElement child) return;
        // The real popup window starts at the anchor's bottom-left plus the offset; its card sits inside the shadow margin.
        // A VisualBrush of the card already includes that margin offset, so the window area is simply (0,0)–(card + margins).
        var m = child.Margin;
        var size = new Size(child.ActualWidth + m.Left + m.Right, child.ActualHeight + m.Top + m.Bottom);
        var origin = popup.Placement == System.Windows.Controls.Primitives.PlacementMode.Top
            ? anchor.TranslatePoint(new Point(xOffset, -size.Height), ShotRoot)       // opens above the anchor
            : anchor.TranslatePoint(new Point(xOffset, anchor.ActualHeight), ShotRoot);
        dc.DrawRectangle(new VisualBrush(child)
        {
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(new Point(0, 0), size),
        }, null, new Rect(origin, size));
    }
}
