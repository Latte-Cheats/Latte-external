using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Latte;

/// <summary>Settings page, the look of the menu (accent, background, glow, shine), the Games page and the watermark.</summary>
public partial class MenuWindow
{
    // ================================================================ data
    private sealed record AccentTheme(string Name, Color? Base);   // Base null = the theme's own latte colours
    private sealed record Backdrop(string Name, Color From, Color To, double Angle, double Strength, bool Glow, bool Custom = false);

    private static readonly AccentTheme[] Accents =
    [
        new("Latte", null),
        new("Caramel", Color.FromRgb(0xE0, 0x8A, 0x5A)),
        new("Matcha", Color.FromRgb(0x9C, 0xC5, 0x7E)),
        new("Berry", Color.FromRgb(0xE0, 0x7A, 0x9A)),
        new("Blueberry", Color.FromRgb(0x7F, 0xA2, 0xE8)),
        new("Lavender", Color.FromRgb(0xB3, 0x9A, 0xE8)),
        new("Honey", Color.FromRgb(0xE8, 0xC1, 0x5A)),
    ];

    // Sidebar colours: Base null = the theme's own sidebar; "Accent" follows the colour theme
    private static readonly AccentTheme[] SidebarColours =
    [
        new("Default", null),
        new("Accent", null),
        new("Caramel", Color.FromRgb(0xE0, 0x8A, 0x5A)),
        new("Matcha", Color.FromRgb(0x9C, 0xC5, 0x7E)),
        new("Berry", Color.FromRgb(0xE0, 0x7A, 0x9A)),
        new("Blueberry", Color.FromRgb(0x7F, 0xA2, 0xE8)),
        new("Lavender", Color.FromRgb(0xB3, 0x9A, 0xE8)),
        new("Honey", Color.FromRgb(0xE8, 0xC1, 0x5A)),
        new("Mint", Color.FromRgb(0x8F, 0xD8, 0xC0)),
        new("Slate", Color.FromRgb(0x8C, 0x9A, 0xB0)),
    ];
    private string _sidebar = "Default";
    private string? _pickGame;   // screenshot option: which card the Games page opens on

    private readonly List<Backdrop> _backdrops =
    [
        new("Steam", default, default, 0, 0, true),
        new("Plain", default, default, 0, 0, false),
        new("Dusk", Color.FromRgb(0xE0, 0x7A, 0x5F), Color.FromRgb(0x8E, 0x6C, 0xCF), 135, 0.2, false),
        new("Aurora", Color.FromRgb(0x3B, 0xA7, 0xA0), Color.FromRgb(0x7F, 0xB0, 0x69), 120, 0.2, false),
        new("Ember", Color.FromRgb(0xE0, 0x7A, 0x5F), Color.FromRgb(0xC0, 0x50, 0x6E), 160, 0.22, false),
        new("Midnight", Color.FromRgb(0x4F, 0x7C, 0xD8), Color.FromRgb(0x2A, 0x1E, 0x58), 145, 0.24, false),
        new("Rosé", Color.FromRgb(0xE5, 0x8F, 0xA8), Color.FromRgb(0xF0, 0xC2, 0x7B), 130, 0.18, false),
        new("Mint", Color.FromRgb(0x8F, 0xD8, 0xC0), Color.FromRgb(0x4F, 0x7C, 0xD8), 110, 0.16, false),
    ];

    private static readonly Color[] AvatarColours =
    [
        default, Color.FromRgb(0xD9, 0x8B, 0x6A), Color.FromRgb(0xC9, 0xA2, 0x7E), Color.FromRgb(0x8F, 0xB3, 0x8A),
        Color.FromRgb(0x7F, 0xA8, 0xD9), Color.FromRgb(0xB7, 0x9A, 0xE0), Color.FromRgb(0xE5, 0x8F, 0xA8), Color.FromRgb(0x6F, 0x5A, 0x4A),
    ];

    private string _accent = "Latte", _backdrop = "Steam", _username = "Fruity", _avatarPath = "";
    private int _avatarColour;
    private Color _gradFrom = Color.FromRgb(0xE2, 0xA8, 0x6C), _gradTo = Color.FromRgb(0x8E, 0x6C, 0xCF);
    private bool _lookReady, _loading;
    private DispatcherTimer? _saveTimer;
    private readonly WatermarkModel _wm = new();
    private WatermarkWindow? _wmWindow;
    private readonly ActiveCardModel _active = new();
    private ActiveCardWindow? _activeWindow;
    private readonly Random _rng = new(7);

    // LATTE_SETTINGS_DIR lets the automated save/load check use a throwaway folder instead of the real one
    private static string SettingsDir => Environment.GetEnvironmentVariable("LATTE_SETTINGS_DIR") is { Length: > 0 } dir ? dir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LatteExternal");
    private static string SettingsFile => Path.Combine(SettingsDir, "settings.json");

    // ================================================================ setup
    private void InitSettings()
    {
        BuildAccentTiles();
        BuildSidebarTiles();
        BuildBackdropTiles();
        InitMedia();
        StartPageCombo.SelectedIndex = 0;

        if (!NoSave) LoadSettings();

        // stream proof is a visual switch only: it saves and logs, nothing more
        StreamProof.Checked += (_, _) => Log("INFO", "Stream proof on");
        StreamProof.Unchecked += (_, _) => Log("INFO", "Stream proof off");

        // hook everything after loading so restoring values doesn't count as a change
        foreach (var s in new RangeBase[] { MsOp, GlowSlider, GradAngle, GradStrength, AccentHue, SpinSpeed, CycleSecs, SidebarTint })
            s.ValueChanged += (_, _) => OnSettingChanged();
        foreach (var c in new ToggleButton[] { ShineSwitch, AnimSwitch, SidebarFade, HomePreview, HomeLog, HomeDetected, CycleAnims, FloorRing, StreamProof,
                                               WmShow, WmGame, WmFps, WmSession, WmPing, WmUser, WmClock,
                                               ModAim, ModChar, ModTrigger, EspMaster })
        {
            c.Checked += (_, _) => OnSettingChanged();
            c.Unchecked += (_, _) => OnSettingChanged();
        }
        StartPageCombo.SelectionChanged += (_, _) => SaveSoon();
        AccentHue.ValueChanged += (_, _) => { UpdateHueSwatch(); SelectAccent("Custom"); };

        _lookReady = true;
        if (_mediaDropped) SaveSoon();
        UpdateHueSwatch();
        UpdateGradPreview();
        ApplyLook();
        UpdateHome();
        UpdateWatermarkItems();
        StartBrandShine();

        if (!Headless && StartPageCombo.SelectedItem is ComboBoxItem { Content: string start } && start != "Dashboard"
            && FindName("Nav" + start) is RadioButton nav)
            nav.IsChecked = true;
    }

    private void OnSettingChanged()
    {
        if (!_lookReady) return;
        ApplyLook();
        UpdateHome();
        UpdateWatermarkItems();
        UpdateGradPreview();
        StartBrandShine();
        SaveSoon();
    }

    // ================================================================ look
    private static readonly string[] FadeKeys =
        ["Bg.Window", "Bg.Sidebar", "Bg.Card", "Bg.Elevated", "Bg.Input", "Bg.Hover", "Accent.Soft", "Preview.Bg"];
    private static readonly string[] OverrideKeys =
        ["Accent", "Accent.Strong", "Accent.Soft", "Accent.Fg", "Accent.Gradient", "Glow.Color", "Glow.Clear",
         "Gloss.Opacity", "Border.CardEdge", .. FadeKeys];   // Bg.Sidebar is one of the FadeKeys

    /// <summary>
    /// Rebuilds every top-level override (accent, glow, shine, opacity) from the current theme dictionary. Keys set
    /// directly on Application.Resources win over the merged theme, so removing them restores the theme.
    /// </summary>
    private void ApplyLook()
    {
        if (!_lookReady) return;
        var app = Application.Current.Resources;
        var theme = app.MergedDictionaries[0];
        foreach (var key in OverrideKeys) app.Remove(key);
        var set = new Dictionary<string, object>();

        // accent
        Color? accentBase = _accent == "Custom" ? Hsl(AccentHue.Value, 0.62, 0.62)
            : Accents.FirstOrDefault(a => a.Name == _accent)?.Base;
        Color glow = (Color)theme["Glow.Color"];
        if (accentBase is { } ab)
        {
            var (h, s, _) = ToHsl(ab);
            s = Math.Clamp(s, 0.35, 0.75);
            Color acc = _isDark ? Hsl(h, s, 0.64) : Hsl(h, s * 0.9, 0.42);
            Color strong = _isDark ? Hsl(h, s, 0.74) : Hsl(h, s * 0.9, 0.34);
            Color soft = _isDark ? Mix((Color)((SolidColorBrush)theme["Bg.Card"]).Color, acc, 0.16) : Mix(Colors.White, acc, 0.16);
            Color fg = _isDark ? Hsl(h, 0.45, 0.12) : Colors.White;
            set["Accent"] = Frozen(new SolidColorBrush(acc));
            set["Accent.Strong"] = Frozen(new SolidColorBrush(strong));
            set["Accent.Soft"] = Frozen(new SolidColorBrush(soft));
            set["Accent.Fg"] = Frozen(new SolidColorBrush(fg));
            set["Accent.Gradient"] = Frozen(new LinearGradientBrush(
                _isDark ? Hsl(h, s, 0.72) : Hsl(h, s * 0.9, 0.5),
                _isDark ? Hsl(h, s, 0.55) : Hsl(h, s * 0.9, 0.36), new Point(0, 0), new Point(1, 1)));
            glow = Color.FromArgb(glow.A, acc.R, acc.G, acc.B);
        }

        // sidebar colour: the theme's sidebar mixed with a tint, optionally fading from the top
        Color? tint = _sidebar == "Accent"
            ? ((set.TryGetValue("Accent", out var ao) ? ao : theme["Accent"]) as SolidColorBrush)?.Color
            : SidebarColours.FirstOrDefault(c => c.Name == _sidebar)?.Base;
        if (tint is { } tc && theme["Bg.Sidebar"] is SolidColorBrush sbBase)
        {
            double k = SidebarTint.Value / 100.0;
            var b = sbBase.Color;
            set["Bg.Sidebar"] = SidebarFade.IsChecked == true
                ? Frozen(new LinearGradientBrush(Mix(b, tc, Math.Min(0.6, k * 1.35)), Mix(b, tc, k * 0.3), 90))
                : Frozen(new SolidColorBrush(Mix(b, tc, k)));
        }

        // glow strength (and the Plain background turns it off)
        var bd = CurrentBackdrop();
        double gk = GlowSlider.Value / 100.0 * (bd.Glow ? 1 : bd.Strength > 0 ? 0.45 : 0);
        set["Glow.Color"] = Color.FromArgb((byte)Math.Clamp(glow.A * gk, 0, 255), glow.R, glow.G, glow.B);
        set["Glow.Clear"] = Color.FromArgb(0, glow.R, glow.G, glow.B);

        // shine
        bool shine = ShineSwitch.IsChecked == true;
        if (!shine)
        {
            set["Gloss.Opacity"] = 0.0;
            set["Border.CardEdge"] = theme["Border.Card"];
        }

        // menu opacity: only surfaces fade, text and icons stay solid
        double v = Math.Clamp(MsOp.Value / 100.0, 0.4, 1.0);
        if (v < 0.995)
        {
            foreach (var key in FadeKeys)
            {
                var src = (set.TryGetValue(key, out var o) ? o : theme[key]) as Brush;
                if (src == null) continue;
                var b = src.CloneCurrentValue();
                b.Opacity = v;
                set[key] = Frozen(b);
            }
        }

        foreach (var (key, val) in set) app[key] = val;

        // background layer
        BackdropLayer.Fill = bd.Strength > 0 ? BackdropBrush(bd, 1) : null;
        BrandShineVisible(shine);
        ApplyMediaLook();
    }

    private Backdrop CurrentBackdrop() => _backdrops.FirstOrDefault(b => b.Name == _backdrop) ?? _backdrops[0];

    private static Brush BackdropBrush(Backdrop b, double boost)
    {
        double a = b.Angle * Math.PI / 180;
        var d = new Vector(Math.Cos(a), Math.Sin(a)) / 2;
        byte A(double f) => (byte)Math.Clamp(255 * b.Strength * boost * f, 0, 255);
        var g = new LinearGradientBrush { StartPoint = new Point(0.5 - d.X, 0.5 - d.Y), EndPoint = new Point(0.5 + d.X, 0.5 + d.Y) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(A(1), b.From.R, b.From.G, b.From.B), 0));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(A(0.35), Mix(b.From, b.To, 0.5).R, Mix(b.From, b.To, 0.5).G, Mix(b.From, b.To, 0.5).B), 0.5));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(A(0.9), b.To.R, b.To.G, b.To.B), 1));
        g.Freeze();
        return g;
    }

    // ------------------------------------------------------------ accent tiles
    private void BuildAccentTiles()
    {
        foreach (var a in Accents.Append(new AccentTheme("Custom", null)))
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ThemeTile"),
                GroupName = "Accent",
                Content = a.Name == "Custom" ? "Your own" : a.Name,
                Tag = a.Name,
                Width = 66,
                Margin = new Thickness(0, 0, 8, 10),
                IsChecked = a.Name == _accent,
            };
            if (a.Name == "Latte")
                rb.Background = Frozen(new LinearGradientBrush(Color.FromRgb(0xED, 0xBC, 0x84), Color.FromRgb(0xC9, 0x8A, 0x4F), 45));
            else if (a.Base is { } c)
                rb.Background = Frozen(new LinearGradientBrush(Lighten(c, 0.12), Darken(c, 0.12), 45));
            else
                rb.SetBinding(Control.BackgroundProperty, new System.Windows.Data.Binding("Background") { Source = HueSwatch });
            System.Windows.Automation.AutomationProperties.SetName(rb, (string)rb.Content);
            rb.Checked += (_, _) => SelectAccent((string)rb.Tag);
            AccentPanel.Children.Add(rb);
        }
    }

    private void SelectAccent(string name)
    {
        foreach (RadioButton rb in AccentPanel.Children)
            if ((string)rb.Tag == name && rb.IsChecked != true) rb.IsChecked = true;   // re-enters with the same name
        if (_accent == name && _lookReady) { if (name == "Custom") { ApplyLook(); SaveSoon(); } return; }
        _accent = name;
        ApplyLook();
        if (!_loading && _lookReady) Log("INFO", $"Colour theme: {(name == "Custom" ? "your own" : name)}");
        SaveSoon();
    }

    // ------------------------------------------------------------ sidebar tiles
    private void BuildSidebarTiles()
    {
        foreach (var c in SidebarColours)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ThemeTile"),
                GroupName = "Sidebar",
                Content = c.Name == "Accent" ? "Match theme" : c.Name,
                Tag = c.Name,
                Width = 66,
                Margin = new Thickness(0, 0, 8, 10),
                IsChecked = c.Name == _sidebar,
            };
            if (c.Base is { } col)
                rb.Background = Frozen(new LinearGradientBrush(Lighten(col, 0.12), Darken(col, 0.12), 45));
            else if (c.Name == "Accent")
                rb.SetResourceReference(Control.BackgroundProperty, "Accent.Gradient");
            else
                rb.SetResourceReference(Control.BackgroundProperty, "Bg.Sidebar.Swatch");
            System.Windows.Automation.AutomationProperties.SetName(rb, "Sidebar " + (string)rb.Content);
            rb.Checked += (_, _) => SelectSidebar((string)rb.Tag);
            SidebarPanel.Children.Add(rb);
        }
    }

    private void SelectSidebar(string name)
    {
        if (SidebarColours.All(c => c.Name != name)) return;
        foreach (RadioButton rb in SidebarPanel.Children)
            if ((string)rb.Tag == name && rb.IsChecked != true) rb.IsChecked = true;
        if (_sidebar == name) return;
        _sidebar = name;
        ApplyLook();
        if (!_loading && _lookReady) Log("INFO", $"Sidebar colour: {(name == "Accent" ? "match theme" : name)}");
        SaveSoon();
    }

    private void UpdateHueSwatch()
    {
        var c = Hsl(AccentHue.Value, 0.62, 0.62);
        HueSwatch.Background = Frozen(new LinearGradientBrush(Lighten(c, 0.1), Darken(c, 0.1), 45));
    }

    // ------------------------------------------------------------ background tiles
    private void BuildBackdropTiles()
    {
        BackdropList.Children.Clear();
        foreach (var b in _backdrops) BackdropList.Children.Add(MakeBackdropTile(b));
    }

    private RadioButton MakeBackdropTile(Backdrop b)
    {
        Brush preview;
        if (b.Strength > 0) preview = BackdropBrush(b, 2.6);
        else if (b.Glow)
        {
            var r = new RadialGradientBrush(Color.FromArgb(0x80, 0xDC, 0xA3, 0x6A), Color.FromArgb(0, 0xDC, 0xA3, 0x6A))
            { Center = new Point(0.3, 0), GradientOrigin = new Point(0.3, 0), RadiusX = 0.8, RadiusY = 1.2 };
            r.Freeze();
            preview = r;
        }
        else preview = Brushes.Transparent;

        var rb = new RadioButton
        {
            Style = (Style)FindResource("BackdropTile"),
            GroupName = "Backdrop",
            Content = b.Name,
            Tag = b.Name,
            Background = preview,
            IsChecked = b.Name == _backdrop,
        };
        System.Windows.Automation.AutomationProperties.SetName(rb, b.Name);
        rb.Checked += (_, _) => SelectBackdrop((string)rb.Tag);
        if (b.Custom)
        {
            // custom ones can be removed again
            var menu = new ContextMenu();
            var remove = new MenuItem { Header = "Remove" };
            remove.Click += (_, _) => RemoveBackdrop(b.Name);
            menu.Items.Add(remove);
            rb.ContextMenu = menu;
            rb.ToolTip = "Right-click to remove";
        }
        return rb;
    }

    private void SelectBackdrop(string name)
    {
        if (_backdrops.All(b => b.Name != name)) return;
        foreach (RadioButton rb in BackdropList.Children)
            if ((string)rb.Tag == name && rb.IsChecked != true) rb.IsChecked = true;
        if (_backdrop == name) return;
        _backdrop = name;
        ApplyLook();
        if (!_loading && _lookReady) Log("INFO", $"Background: {name}");
        SaveSoon();
    }

    private void RemoveBackdrop(string name)
    {
        _backdrops.RemoveAll(b => b.Custom && b.Name == name);
        if (_backdrop == name) _backdrop = "Steam";
        BuildBackdropTiles();
        ApplyLook();
        SaveSoon();
    }

    // ------------------------------------------------------------ gradient maker
    private void GradColor_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Background: SolidColorBrush b } rb) return;
        if (rb.GroupName == "GradFrom") _gradFrom = b.Color; else _gradTo = b.Color;
        if (_lookReady) UpdateGradPreview();
    }

    private Backdrop DraftGradient(string name) =>
        new(name, _gradFrom, _gradTo, GradAngle.Value, GradStrength.Value / 100.0, false, true);

    private void UpdateGradPreview()
    {
        if (GradPreviewFill != null) GradPreviewFill.Background = BackdropBrush(DraftGradient(""), 100 / Math.Max(5, GradStrength.Value) * 0.75);
    }

    private void GradUse_Click(object sender, RoutedEventArgs e)
    {
        // "Custom" is a scratch slot that always holds the last gradient you tried
        _backdrops.RemoveAll(b => b.Name == "Custom");
        _backdrops.Add(DraftGradient("Custom"));
        BuildBackdropTiles();
        _backdrop = "";
        SelectBackdrop("Custom");
    }

    private void GradSave_Click(object sender, RoutedEventArgs e)
    {
        int n = 1;
        while (_backdrops.Any(b => b.Name == $"My gradient {n}")) n++;
        var name = $"My gradient {n}";
        _backdrops.RemoveAll(b => b.Name == "Custom");
        _backdrops.Add(DraftGradient(name));
        BuildBackdropTiles();
        _backdrop = "";
        SelectBackdrop(name);
        Log("OK", $"Saved background \"{name}\"");
    }

    // ------------------------------------------------------------ mode
    private void SetDark_Checked(object sender, RoutedEventArgs e) => SetTheme(true);
    private void SetLight_Checked(object sender, RoutedEventArgs e) => SetTheme(false);

    // ------------------------------------------------------------ shine animation
    private readonly List<TranslateTransform> _shineMoves = [];

    private void StartBrandShine()
    {
        if (_shineMoves.Count == 0)
        {
            foreach (var r in new[] { LogoShine, WordmarkShine })
            {
                var move = new TranslateTransform(-1.2, 0);
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.35), RelativeTransform = move };
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xF6, 0xEA), 0.3));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0xD9, 0xFF, 0xF6, 0xEA), 0.5));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xF6, 0xEA), 0.7));
                r.Fill = g;
                _shineMoves.Add(move);
            }
        }

        bool run = AnimSwitch.IsChecked == true && ShineSwitch.IsChecked == true && !_frozen;
        for (int i = 0; i < _shineMoves.Count; i++)
        {
            var move = _shineMoves[i];
            if (!run)
            {
                move.BeginAnimation(TranslateTransform.XProperty, null);
                move.X = -1.2;   // parked off the artwork
                continue;
            }
            if (move.HasAnimatedProperties) continue;
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(7), RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(1.2 + i * 0.22) };
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new SplineDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5)), new KeySpline(0.4, 0, 0.2, 1)));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7))));
            move.BeginAnimation(TranslateTransform.XProperty, a);
        }
    }

    private void BrandShineVisible(bool on)
    {
        LogoShine.Visibility = WordmarkShine.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================ home screen
    private void HomeMods_Checked(object sender, RoutedEventArgs e) => OnSettingChanged();

    private void UpdateHome()
    {
        if (!_lookReady) return;
        PreviewCard.Visibility = HomePreview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LogCard.Visibility = HomeLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        bool detected = _game != null && HomeDetected.IsChecked == true;
        DetectedCard.Visibility = detected ? Visibility.Visible : Visibility.Collapsed;

        int mods = HomeMods0.IsChecked == true ? 0 : HomeMods2.IsChecked == true ? 2 : 4;
        ModulesSection.Visibility = mods > 0 ? Visibility.Visible : Visibility.Collapsed;
        CardTrigger.Visibility = CardEsp.Visibility = mods == 4 ? Visibility.Visible : Visibility.Collapsed;
        ModRowGap.Height = new GridLength(mods == 4 ? 16 : 0);

        EmptyHome.Visibility = !detected && mods == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================ account
    private static readonly Regex UserRule = new("^[A-Za-z0-9_]{3,20}$");

    private void UsernameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { SaveUsername_Click(sender, e); e.Handled = true; }
    }

    private void SaveUsername_Click(object sender, RoutedEventArgs e)
    {
        var name = UsernameBox.Text.Trim();
        if (!UserRule.IsMatch(name))
        {
            UsernameHint.Text = "Use 3–20 characters: letters, numbers and _ only.";
            UsernameHint.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            return;
        }
        UsernameHint.Text = "Saved.";
        UsernameHint.SetResourceReference(TextBlock.ForegroundProperty, "Success");
        if (name == _username) return;
        _username = name;
        ApplyUsername();
        Log("OK", $"Username changed to {name}");
        SaveSoon();
    }

    private void ApplyUsername()
    {
        ProfileName.Text = _username;
        UsernameBox.Text = _username;
        AvatarInitial.Text = SetAvatarInitial.Text = _username[..1].ToUpperInvariant();
        _wm.User = _username;
    }

    private void ChangePicture_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a profile picture",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var img = LoadAvatar(dlg.FileName) ?? throw new InvalidDataException("not an image");
            string stored = dlg.FileName;
            if (!Headless)
            {
                // keep our own copy so the picture survives the original being moved
                Directory.CreateDirectory(SettingsDir);
                stored = Path.Combine(SettingsDir, "avatar" + Path.GetExtension(dlg.FileName).ToLowerInvariant());
                foreach (var old in Directory.GetFiles(SettingsDir, "avatar.*")) File.Delete(old);
                File.Copy(dlg.FileName, stored, true);
            }
            _avatarPath = stored;
            ShowAvatar(img);
            Log("OK", "Profile picture updated");
            SaveSoon();
        }
        catch (Exception ex)
        {
            Log("ERR", "Couldn't use that picture: " + ex.Message);
        }
    }

    private static BitmapImage? LoadAvatar(string path)
    {
        if (!File.Exists(path)) return null;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;   // don't keep the file locked
        bmp.UriSource = new Uri(path);
        bmp.DecodePixelWidth = 200;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void ShowAvatar(BitmapImage? img)
    {
        var vis = img != null ? Visibility.Visible : Visibility.Collapsed;
        if (img != null)
        {
            var brush = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            AvatarImage.Fill = SetAvatarImage.Fill = brush;
        }
        AvatarImage.Visibility = SetAvatarImage.Visibility = RemovePictureBtn.Visibility = vis;
    }

    private void RemovePicture_Click(object sender, RoutedEventArgs e)
    {
        _avatarPath = "";
        ShowAvatar(null);
        Log("INFO", "Profile picture removed");
        SaveSoon();
    }

    private void AvatarColor_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton rb || rb.Parent is not Panel p) return;
        _avatarColour = p.Children.IndexOf(rb);
        ApplyAvatarColour();
        SaveSoon();
    }

    private void PickAvatarColour(int i)
    {
        if (SetAvatarBg.Parent is not FrameworkElement) return;
        var row = AvatarColDefault.Parent as Panel;
        if (row != null && i >= 0 && i < row.Children.Count && row.Children[i] is RadioButton rb) rb.IsChecked = true;
    }

    private void ApplyAvatarColour()
    {
        foreach (var e in new[] { AvatarBg, SetAvatarBg })
        {
            if (_avatarColour <= 0 || _avatarColour >= AvatarColours.Length) e.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent.Gradient");
            else
            {
                var c = AvatarColours[_avatarColour];
                e.Fill = Frozen(new LinearGradientBrush(Lighten(c, 0.12), Darken(c, 0.14), 45));
            }
        }
    }

    // ================================================================ games page
    private void InitGames()
    {
        var cards = GamePreset.All.Select(g => new GameCard(g, g == _game)).ToList();
        (cards.FirstOrDefault(c => c.Name.Equals(_pickGame, StringComparison.OrdinalIgnoreCase))
            ?? cards.FirstOrDefault(c => c.Attached) ?? cards[0]).IsSelected = true;
        GamesHeading.Text = $"{cards.Count(c => c.Preset.Released)} LIVE · {cards.Count(c => !c.Preset.Released)} COMING SOON";
        GamesList.ItemsSource = cards;
        ShowGameDetail(cards.First(c => c.IsSelected).Preset);
    }

    private void GameCard_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GameCard c) ShowGameDetail(c.Preset);
    }

    private void ShowGameDetail(GamePreset g)
    {
        bool attached = g == _game;
        GameDetailThumb.Background = g.Banner;
        GameDetailName.Text = g.Name;
        GameDetailSub.Text = g.Released ? $"{g.Genre} · {g.Summary}" : g.Genre;
        GameDetailStatus.Text = attached ? "Attached" : g.Status;
        var key = attached ? "Success" : g.Released ? "Text.Muted" : "Warning";
        GameDetailStatus.SetResourceReference(TextBlock.ForegroundProperty, key);
        GameDetailDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
        GameDetailTweaks.ItemsSource = g.Released ? g.Tweaks : null;
        SensSection.Visibility = g.Released && g.HasWeaponSens ? Visibility.Visible : Visibility.Collapsed;
        GameDetailBody.Visibility = g.Released ? Visibility.Visible : Visibility.Collapsed;
        GameDetailSoon.Visibility = g.Released ? Visibility.Collapsed : Visibility.Visible;
        GameDetailSoonText.Text = $"{g.Name} is coming soon";
    }

    private void ViewInGames_Click(object sender, RoutedEventArgs e) => NavGames.IsChecked = true;

    // ================================================================ watermark
    private void InitWatermark()
    {
        WmPreview.DataContext = _wm;
        _wm.User = _username;
        UpdateWatermarkItems();
        Closed += (_, _) => _wmWindow?.Close();
    }

    private void WmPos_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;   // fires while the XAML is still loading
        if (_wmWindow != null) _wmWindow.Corner = WmCorner();
        if (WmPreview != null)
        {
            int c = WmCorner();
            WmPreview.HorizontalAlignment = c % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            WmPreview.VerticalAlignment = c < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
        SaveSoon();
    }

    private int WmCorner() => WmPos1.IsChecked == true ? 1 : WmPos2.IsChecked == true ? 2 : WmPos3.IsChecked == true ? 3 : 0;

    private void UpdateWatermarkItems()
    {
        if (WmGame == null) return;
        _wm.ShowGame = WmGame.IsChecked == true;
        _wm.ShowFps = WmFps.IsChecked == true;
        _wm.ShowSession = WmSession.IsChecked == true;
        _wm.ShowPing = WmPing.IsChecked == true;
        _wm.ShowUser = WmUser.IsChecked == true;
        _wm.ShowClock = WmClock.IsChecked == true;
        _wm.Game = _game?.Name ?? "No game";
        _wm.GameDot = (Brush)FindResource(_game != null ? "Success" : "Warning");

        // the real overlay: never in screenshot / test runs
        bool show = WmShow.IsChecked == true && !Headless && IsLoaded;
        if (show && _wmWindow == null)
        {
            _wmWindow = new WatermarkWindow(_wm, menuVisible: () => IsVisible && WindowState != WindowState.Minimized) { Corner = WmCorner() };
            _wmWindow.Show();
        }
        else if (!show && _wmWindow != null)
        {
            _wmWindow.Close();
            _wmWindow = null;
        }
        _wmWindow?.SyncInteractivity();
        UpdateActiveCardWindow();
    }

    // Active card: a second overlay window beside the watermark that lists feature names currently on. Driven by
    // misc.active.card toggle + misc.active.corner choice from the shim. The Wire.cs status tick pushes chips in via
    // RefreshActiveCard(); here we own the window lifetime.
    //
    // Defaults requested by the user: the card lives at the TOP-LEFT by default so it sits right of the watermark.
    internal void UpdateActiveCardWindow()
    {
        bool want = IsLoaded && !Headless && (ShimRead("misc.active.card") == "True");
        if (want && _activeWindow == null)
        {
            _activeWindow = new ActiveCardWindow(_active,
                watermark: () => _wmWindow,
                menuVisible: () => IsVisible && WindowState != WindowState.Minimized,
                streamProof: () => (StreamProof?.IsChecked == true))
            { Corner = ActiveCornerIndex() };
            _activeWindow.Show();
        }
        else if (!want && _activeWindow != null)
        {
            _activeWindow.Close();
            _activeWindow = null;
        }
        else if (_activeWindow != null)
        {
            // Only Corner is a config-driven value that can change in the shim; its setter guards same-value writes
            // so this is effectively free. SyncInteractivity + ApplyStreamProof are driven by events (menu
            // IsVisibleChanged / StreamProof.Toggled) via HookOverlayLifecycle, NOT polled every tick.
            _activeWindow.Corner = ActiveCornerIndex();
        }
    }

    // Wire the overlay windows' click-through state + stream-proof affinity to actual events instead of polling them
    // on every 120 ms status tick. Called once from Wire.cs during HookEsp.
    internal void HookOverlayLifecycle()
    {
        IsVisibleChanged += (_, _) => { _wmWindow?.SyncInteractivity(); _activeWindow?.SyncInteractivity(); };
        StateChanged     += (_, _) => { _wmWindow?.SyncInteractivity(); _activeWindow?.SyncInteractivity(); };
        if (FindName("StreamProof") is System.Windows.Controls.Primitives.ToggleButton tb)
        {
            tb.Checked   += (_, _) => _activeWindow?.ApplyStreamProof();
            tb.Unchecked += (_, _) => _activeWindow?.ApplyStreamProof();
        }
    }

    private int ActiveCornerIndex() => ShimRead("misc.active.corner") switch
    {
        "Top-Left" => 0,
        "Top-Right" => 1,
        "Bottom-Left" => 2,
        "Bottom-Right" => 3,
        _ => 0,   // default: top-left, sits right of the watermark per the user's request
    };

    private string ShimRead(string key) => shimValues.TryGetValue(key, out var v) ? v : "";

    // Called from Wire.cs on every status tick; feeds the on-screen card the current list of active chips.
    internal void RefreshActiveCard(System.Collections.Generic.IReadOnlyList<ActiveChip> chips) => _active.Set(chips);

    private int _pingMs = 42;


    private void TickWatermark()
    {
        // Session: counts up only while the game is attached; resets to 0 on each attach.
        var session = Latte.Modules.GameState.Frame != null ? (DateTime.UtcNow - _attachStart) : TimeSpan.Zero;
        if (Latte.Modules.GameState.Frame == null) _attachStart = DateTime.UtcNow;
        _wm.Session = session.ToString(@"hh\:mm\:ss");
        _wm.Clock = DateTime.Now.ToString("HH:mm");
        // FPS: paint-rate counter driven by CompositionTarget.Rendering; falls back to the headless placeholder.
        _wm.Fps = _frozen ? "144" : Math.Max(1, _liveFps).ToString();
        // Ping: WPF external has no Roblox-internal ping; show the simulated value while attached, else "-".
        _pingMs = _frozen ? 42 : Math.Clamp(_pingMs + _rng.Next(-2, 3), 36, 49);
        _wm.Ping = Latte.Modules.GameState.Frame != null ? _pingMs.ToString() : "-";
        // Game: track the real detected game from the pill ticker; falls back to "No game" while idle.
        _wm.Game = _game?.Name ?? "No game";
        _wm.GameDot = (Brush)FindResource(_game != null ? "Success" : "Warning");
        if (_wmWindow == null && IsLoaded) UpdateWatermarkItems();
    }

    private DateTime _attachStart = DateTime.UtcNow;
    private int _liveFps;
    private int _fpsAccumulator;
    private DateTime _lastFpsSample = DateTime.UtcNow;
    internal void OnCompositionFrame()
    {
        _fpsAccumulator++;
        var now = DateTime.UtcNow;
        if ((now - _lastFpsSample).TotalSeconds >= 1)
        {
            _liveFps = _fpsAccumulator;
            _fpsAccumulator = 0;
            _lastFpsSample = now;
        }
    }

    // ================================================================ persistence
    private sealed class SavedBackdrop
    {
        public string Name { get; set; } = "";
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public double Angle { get; set; }
        public double Strength { get; set; }
    }

    private sealed class SavedConfig
    {
        public string Name { get; set; } = "";
        public string Detail { get; set; } = "";
        public bool Active { get; set; }
        // Rivals aim assist in percent. New names on purpose: values saved by the older 0.05–5× sensitivity version are not read as percent.
        public double? AimAll { get; set; }
        public Dictionary<string, double>? AimExclusions { get; set; }
        public List<string>? AimOff { get; set; }
        // Toggles, keybinds, A/H/T modes, trigger/rage sub-options, dashboard module count. Appearance stays in
        // SavedSettings so it is steady across profiles.
        public Dictionary<string, string>? Shim { get; set; }
    }

    private sealed class SavedSettings
    {
        public bool Dark { get; set; } = true;
        public string Accent { get; set; } = "Latte";
        public double Hue { get; set; } = 30;
        public double Opacity { get; set; } = 96;
        public double Glow { get; set; } = 100;
        public bool Shine { get; set; } = true;
        public bool Animations { get; set; } = true;
        public string Backdrop { get; set; } = "Steam";
        public string Sidebar { get; set; } = "Default";
        public double SidebarTint { get; set; } = 22;
        public bool SidebarFade { get; set; } = true;
        public List<SavedBackdrop> CustomBackdrops { get; set; } = [];
        public string Username { get; set; } = "Fruity";
        public int AvatarColour { get; set; }
        public string AvatarPath { get; set; } = "";
        public bool HomePreview { get; set; } = true;
        public bool HomeLog { get; set; } = true;
        public bool HomeDetected { get; set; } = true;
        public int HomeModules { get; set; } = 4;
        public string StartPage { get; set; } = "Dashboard";
        public bool CycleAnimations { get; set; } = true;
        public double CycleSeconds { get; set; } = 5;
        public double SpinSpeed { get; set; } = 26;
        public bool FloorRing { get; set; } = true;
        public bool StreamProof { get; set; }
        public bool TutorialDone { get; set; }
        public int MenuKeyVk { get; set; } = 0x12;
        public string MenuKeyName { get; set; } = "Alt";
        public bool Watermark { get; set; } = true;
        public int WatermarkCorner { get; set; }
        public bool[] WatermarkItems { get; set; } = [true, true, true, true, true, false];
        public List<SavedConfig> Configs { get; set; } = [];
        /// <summary>True once the old sample configs (Espresso, Cappuccino, Cold Brew, Decaf) have been cleared out of this file.</summary>
        public bool SamplesRemoved { get; set; }
        public MediaBg? MediaMain { get; set; }
        public MediaBg? MediaSidebar { get; set; }
    }

    private void SaveSoon()
    {
        if (NoSave || _loading || !_lookReady) return;
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => { _saveTimer!.Stop(); SaveSettings(); }, Dispatcher);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettings()
    {
        try
        {
            var s = new SavedSettings
            {
                Dark = _isDark, Accent = _accent, Hue = AccentHue.Value, Opacity = MsOp.Value, Glow = GlowSlider.Value,
                Shine = ShineSwitch.IsChecked == true, Animations = AnimSwitch.IsChecked == true, Backdrop = _backdrop,
                Sidebar = _sidebar, SidebarTint = SidebarTint.Value, SidebarFade = SidebarFade.IsChecked == true,
                CustomBackdrops = _backdrops.Where(b => b.Custom).Select(b => new SavedBackdrop
                    { Name = b.Name, From = b.From.ToString(), To = b.To.ToString(), Angle = b.Angle, Strength = b.Strength }).ToList(),
                Username = _username, AvatarColour = _avatarColour, AvatarPath = _avatarPath,
                HomePreview = HomePreview.IsChecked == true, HomeLog = HomeLog.IsChecked == true, HomeDetected = HomeDetected.IsChecked == true,
                HomeModules = HomeMods0.IsChecked == true ? 0 : HomeMods2.IsChecked == true ? 2 : 4,
                StartPage = (StartPageCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "Dashboard",
                CycleAnimations = CycleAnims.IsChecked == true, CycleSeconds = CycleSecs.Value, SpinSpeed = SpinSpeed.Value,
                FloorRing = FloorRing.IsChecked == true, StreamProof = StreamProof.IsChecked == true,
                TutorialDone = _tutorialDone, MenuKeyVk = _menuVk, MenuKeyName = _menuKeyName, Watermark = WmShow.IsChecked == true, WatermarkCorner = WmCorner(),
                WatermarkItems = [WmGame.IsChecked == true, WmFps.IsChecked == true, WmSession.IsChecked == true,
                                  WmPing.IsChecked == true, WmUser.IsChecked == true, WmClock.IsChecked == true],
                SamplesRemoved = true,
                Configs = _configs.Select(c => new SavedConfig { Name = c.Name, Detail = c.Detail, Active = c.IsActive,
                                                                 AimAll = c.Sens.All, AimExclusions = new(c.Sens.Custom), AimOff = c.Sens.Off.ToList(),
                                                                 // Snapshot the active config's shim at every SaveSettings. If it is the live one and shimValues has
                                                                 // been mutated since, pick up the current dict instead of the frozen copy on the item.
                                                                 Shim = c.IsActive ? new Dictionary<string, string>(shimValues) : new Dictionary<string, string>(c.Shim) }).ToList(),
                MediaMain = _mediaMain, MediaSidebar = _mediaSide,
            };
            Directory.CreateDirectory(SettingsDir);
            var tmp = SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, SettingsFile, true);
        }
        catch
        {
            // settings are a convenience: never let a locked or read-only file break the menu
        }
    }

    private void LoadSettings()
    {
        SavedSettings? s = null;
        try
        {
            if (File.Exists(SettingsFile)) s = JsonSerializer.Deserialize<SavedSettings>(File.ReadAllText(SettingsFile));
        }
        catch { s = null; }
        if (s == null) return;

        _loading = true;
        try
        {
            SetTheme(s.Dark);
            AccentHue.Value = Math.Clamp(s.Hue, 0, 359);
            MsOp.Value = Math.Clamp(s.Opacity, 40, 100);
            GlowSlider.Value = Math.Clamp(s.Glow, 0, 150);
            ShineSwitch.IsChecked = s.Shine;
            AnimSwitch.IsChecked = s.Animations;
            SidebarTint.Value = Math.Clamp(s.SidebarTint, 5, 45);
            SidebarFade.IsChecked = s.SidebarFade;
            if (SidebarColours.Any(c => c.Name == s.Sidebar)) { _sidebar = ""; SelectSidebar(s.Sidebar); }

            foreach (var b in s.CustomBackdrops ?? [])
            {
                if (string.IsNullOrWhiteSpace(b.Name) || _backdrops.Any(x => x.Name == b.Name)) continue;
                if (ColorConverter.ConvertFromString(b.From) is Color f && ColorConverter.ConvertFromString(b.To) is Color t)
                    _backdrops.Add(new Backdrop(b.Name, f, t, b.Angle, Math.Clamp(b.Strength, 0.05, 0.6), false, true));
            }
            BuildBackdropTiles();
            if (_backdrops.Any(b => b.Name == s.Backdrop)) { _backdrop = ""; SelectBackdrop(s.Backdrop); }
            if (s.Accent == "Custom" || Accents.Any(a => a.Name == s.Accent)) { _accent = ""; SelectAccent(s.Accent); }

            if (UserRule.IsMatch(s.Username ?? "")) _username = s.Username!;
            ApplyUsername();
            PickAvatarColour(Math.Clamp(s.AvatarColour, 0, AvatarColours.Length - 1));
            if (!string.IsNullOrEmpty(s.AvatarPath))
            {
                try { var img = LoadAvatar(s.AvatarPath); if (img != null) { _avatarPath = s.AvatarPath; ShowAvatar(img); } }
                catch { /* a missing or broken picture just falls back to the initial */ }
            }

            HomePreview.IsChecked = s.HomePreview;
            HomeLog.IsChecked = s.HomeLog;
            HomeDetected.IsChecked = s.HomeDetected;
            (s.HomeModules == 0 ? HomeMods0 : s.HomeModules == 2 ? HomeMods2 : HomeMods4).IsChecked = true;
            foreach (ComboBoxItem it in StartPageCombo.Items)
                if ((string)it.Content == s.StartPage) StartPageCombo.SelectedItem = it;

            CycleAnims.IsChecked = s.CycleAnimations;
            CycleSecs.Value = Math.Clamp(s.CycleSeconds, 3, 10);
            SpinSpeed.Value = Math.Clamp(s.SpinSpeed, 0, 60);
            FloorRing.IsChecked = s.FloorRing;
            StreamProof.IsChecked = s.StreamProof;
            _tutorialDone = s.TutorialDone;
            if (s.MenuKeyVk is > 0 and < 0xFF && !string.IsNullOrWhiteSpace(s.MenuKeyName)) { _menuVk = s.MenuKeyVk; _menuKeyName = s.MenuKeyName.Trim(); }

            WmShow.IsChecked = s.Watermark;
            (s.WatermarkCorner switch { 1 => WmPos1, 2 => WmPos2, 3 => WmPos3, _ => WmPos0 }).IsChecked = true;
            var items = new[] { WmGame, WmFps, WmSession, WmPing, WmUser, WmClock };
            for (int i = 0; i < items.Length && i < (s.WatermarkItems?.Length ?? 0); i++) items[i].IsChecked = s.WatermarkItems![i];

            RestoreMedia(s.MediaMain, s.MediaSidebar);

            var configs = (s.Configs ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            // older saves still hold the four sample configs the menu used to start with: drop them once
            if (!s.SamplesRemoved)
                configs.RemoveAll(c => c.Name.Trim() is "Espresso" or "Cappuccino" or "Cold Brew" or "Decaf");
            if (configs.Count > 0)
            {
                _configs.Clear();
                foreach (var c in configs)
                    _configs.Add(new ConfigItem(c.Name.Trim(), c.Detail ?? "") {
                        IsActive = c.Active,
                        Sens = WeaponSensData.FromSaved(c.AimAll, c.AimExclusions, c.AimOff),
                        Shim = c.Shim != null ? new Dictionary<string, string>(c.Shim) : new Dictionary<string, string>() });
                if (!_configs.Any(c => c.IsActive)) _configs[0].IsActive = true;
                foreach (var extra in _configs.Where(c => c.IsActive).Skip(1)) extra.IsActive = false;
                // Push the active config's shim snapshot into the live shimValues dict BEFORE modules read it, and
                // fire SettingsChanged so hooked UI (switches, key buttons, mode radios) reflects the loaded state.
                var active = _configs.FirstOrDefault(c => c.IsActive);
                if (active != null && active.Shim.Count > 0) ApplyConfigShim(active);
                UpdateConfigCounts();
            }
        }
        finally { _loading = false; }
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        try
        {
            SetTheme(true);
            AccentHue.Value = 30;
            MsOp.Value = 96;
            GlowSlider.Value = 100;
            ShineSwitch.IsChecked = AnimSwitch.IsChecked = true;
            SidebarTint.Value = 22;
            SidebarFade.IsChecked = true;
            _sidebar = ""; SelectSidebar("Default");
            _backdrops.RemoveAll(b => b.Custom);
            BuildBackdropTiles();
            _backdrop = ""; SelectBackdrop("Steam");
            _accent = ""; SelectAccent("Latte");
            HomePreview.IsChecked = HomeLog.IsChecked = HomeDetected.IsChecked = true;
            HomeMods4.IsChecked = true;
            StartPageCombo.SelectedIndex = 0;
            CycleAnims.IsChecked = FloorRing.IsChecked = true;
            CycleSecs.Value = 5;
            SpinSpeed.Value = 26;
            WmShow.IsChecked = true;
            WmPos0.IsChecked = true;
            WmGame.IsChecked = WmFps.IsChecked = WmSession.IsChecked = WmPing.IsChecked = WmUser.IsChecked = true;
            WmClock.IsChecked = false;
            PickAvatarColour(0);
            ResetMedia();
            _menuVk = VkAlt; _menuKeyName = "Alt"; UpdateMenuKeyUi();
        }
        finally { _loading = false; }
        OnSettingChanged();
        Log("INFO", "Settings reset to defaults (your account and configs were kept)");
    }

    // ================================================================ colour helpers
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static Color Lighten(Color c, double t) => Mix(c, Colors.White, t);
    private static Color Darken(Color c, double t) => Mix(c, Colors.Black, t);

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    private static Color Hsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360;
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        double Hue(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
        }
        return Color.FromRgb((byte)Math.Round(Hue(h + 1 / 3.0) * 255), (byte)Math.Round(Hue(h) * 255), (byte)Math.Round(Hue(h - 1 / 3.0) * 255));
    }
}
