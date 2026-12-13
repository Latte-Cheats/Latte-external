// ActiveCardWindow: an always-on-top, non-activating overlay sitting beside the watermark that lists the features
// currently on. Visually matches WatermarkBar one-to-one:
//   - Same CornerRadius=9, Wm.Bg background, Border.Input 1 px outline
//   - Same accent stripe (Accent.Gradient) at the very top and the gloss gradient under it
//   - Same Latte word-mark layout: the small L logo, the bold "Latte" in Text.Primary, then "active" in Accent
//   - Same font sizes (12.5 bold for the mark, 12 for chips) and Text.Primary / Text.Muted palette
//
// Content: a horizontal strip of chips, one per feature that's on, each "<feature> · <keybind>" (keybind omitted when
// the feature has none). Dividers (1 px Border.Input vertical bars) separate chips, mirroring the watermark.
//
// Position: starts at the same corner as the watermark but SHIFTED HORIZONTALLY beside it (top-left corner -> card
// sits immediately to the watermark's right; top-right corner -> to its left). The user can also grab the card and
// drag it anywhere while the main menu is visible - the drag bail-out below reads MenuWindow.IsVisible so the drag
// only works in "configure" mode.
//
// Stream-proof: SetWindowDisplayAffinity is applied in sync with the main menu's affinity so the card is hidden from
// captures whenever Latte itself is.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Latte;

public sealed record ActiveChip(string Label, string? Keybind);

public sealed class ActiveCardModel : INotifyPropertyChanged
{
    List<ActiveChip> _chips = new();
    public IReadOnlyList<ActiveChip> Chips => _chips;
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? ChipsChanged;
    public void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    public void Set(IReadOnlyList<ActiveChip> chips)
    {
        if (chips.Count == _chips.Count)
        {
            bool same = true;
            for (int i = 0; i < chips.Count; i++)
                if (chips[i].Label != _chips[i].Label || chips[i].Keybind != _chips[i].Keybind) { same = false; break; }
            if (same) return;
        }
        _chips = chips.ToList();
        ChipsChanged?.Invoke();
        Raise(nameof(Chips));
    }
}

public sealed class ActiveCardWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    private const uint WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;

    private int _corner;
    private readonly ActiveCardModel _model;
    private readonly StackPanel _content;        // outer horizontal strip: header + chip panel
    private readonly StackPanel _chipPanel;      // the only subtree we rebuild per tick
    private static System.Windows.Media.Imaging.BitmapImage? _logoCache;   // decode logo-l.png ONCE per process
    private readonly Func<Window?> _watermark;
    private readonly Func<bool> _menuVisible;
    private readonly Func<bool> _streamProof;
    private bool _userPlaced;              // user dragged -> we stop auto-placing beside the watermark
    private Point _userOrigin;             // custom top-left if _userPlaced

    public ActiveCardWindow(ActiveCardModel model, Func<Window?> watermark, Func<bool> menuVisible, Func<bool> streamProof)
    {
        _model = model; _watermark = watermark; _menuVisible = menuVisible; _streamProof = streamProof;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Latte active card";

        // Match WatermarkBar exactly.
        var outer = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true,
        };
        outer.SetResourceReference(Border.BackgroundProperty, "Wm.Bg");
        outer.SetResourceReference(Border.BorderBrushProperty, "Border.Input");

        var grid = new Grid();
        // Top accent stripe + gloss - same as WatermarkBar.
        var stripe = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(8, 8, 0, 0) };
        stripe.SetResourceReference(Border.BackgroundProperty, "Accent.Gradient");
        grid.Children.Add(stripe);

        var gloss = new Border { Height = 14, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(8, 8, 0, 0), IsHitTestVisible = false };
        gloss.SetResourceReference(Border.OpacityProperty, "Gloss.Opacity");
        var glossBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        glossBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF), 0));
        glossBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1));
        glossBrush.Freeze();   // immutable -> WPF composites it without re-evaluation on every frame during drag
        gloss.Background = glossBrush;
        grid.Children.Add(gloss);

        _content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 8, 13, 7) };
        BuildHeader();     // logo + Latte + active - stable; never rebuilt
        _chipPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _content.Children.Add(_chipPanel);
        grid.Children.Add(_content);
        outer.Child = grid;
        Content = outer;

        RebuildChips();
        _model.ChipsChanged += () => Dispatcher.BeginInvoke(new Action(RebuildChips));
        SizeChanged += (_, _) => Place();

        // Drag when the main menu is visible: anywhere on the card starts a native OS-level drag via
        // WM_NCLBUTTONDOWN + HTCAPTION. This is dramatically smoother than WPF's DragMove on an
        // AllowsTransparency=true window because the OS owns the per-frame move loop instead of WPF having to
        // re-composite the layered window for every WM_MOUSEMOVE. The drag ends when the user releases, and we read
        // the final position back into _userOrigin so Place() keeps it on later ticks.
        MouseLeftButtonDown += (_, _) =>
        {
            if (!_menuVisible()) return;
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(h, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
            _userPlaced = true;
            _userOrigin = new Point(Left, Top);
        };
    }

    public int Corner
    {
        get => _corner;
        // BUG FIX: the previous version reset _userPlaced on every assignment. The status tick writes Corner on
        // every 120 ms refresh (same value nine times out of ten), which snapped a dragged card back under the
        // watermark immediately. Only react when the value actually changes.
        set { if (_corner == value) return; _corner = value; _userPlaced = false; Place(); }
    }

    private void BuildHeader()
    {
        try
        {
            if (_logoCache == null)
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri("pack://application:,,,/Assets/logo-l.png");
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                _logoCache = bmp;
            }
            var img = new Image { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Center, Source = _logoCache };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            _content.Children.Add(img);
        }
        catch { }

        var latte = new TextBlock { Text = "Latte", FontSize = 12.5, FontWeight = FontWeights.Bold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        latte.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
        if (TryFindResource("UiFont") is FontFamily uf) latte.FontFamily = uf;
        _content.Children.Add(latte);

        var active = new TextBlock { Text = "active", FontSize = 12, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        active.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        if (TryFindResource("UiFont") is FontFamily uf2) active.FontFamily = uf2;
        _content.Children.Add(active);
    }

    // Rebuild ONLY the chip strip. The logo + 'Latte active' header stays put, so chip-only updates don't trigger a
    // decode of logo-l.png or a layout pass on the stable half of the panel.
    private void RebuildChips()
    {
        _chipPanel.Children.Clear();
        if (_model.Chips.Count == 0)
        {
            AddDivider(_chipPanel);
            var none = new TextBlock { Text = "nothing on", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Text.Muted");
            _chipPanel.Children.Add(none);
            return;
        }
        foreach (var chip in _model.Chips)
        {
            AddDivider(_chipPanel);
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = chip.Label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            row.Children.Add(name);
            if (!string.IsNullOrEmpty(chip.Keybind))
            {
                var sep = new TextBlock { Text = " · ", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                sep.SetResourceReference(TextBlock.ForegroundProperty, "Text.Muted");
                row.Children.Add(sep);
                var key = new TextBlock { Text = chip.Keybind, FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                key.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                row.Children.Add(key);
            }
            _chipPanel.Children.Add(row);
        }
    }

    private void AddDivider(Panel parent)
    {
        var bar = new Border { Width = 1, Height = 12, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        bar.SetResourceReference(Border.BackgroundProperty, "Border.Input");
        parent.Children.Add(bar);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        // Transparent to clicks only while the menu is HIDDEN. When the menu is up the user needs to grab it.
        int style = GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLong(h, GWL_EXSTYLE, style | WS_EX_TRANSPARENT);
        Place();
        ApplyStreamProof();
    }

    public void ApplyStreamProof()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        SetWindowDisplayAffinity(h, _streamProof() ? 0x11u : 0u);
    }

    // Called by the status tick: menu-visible edges flip click-through so the card is grabbable while the menu is up
    // and transparent to clicks the rest of the time.
    public void SyncInteractivity()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        int style = GetWindowLong(h, GWL_EXSTYLE);
        bool live = _menuVisible();
        int target = live ? (style & ~WS_EX_TRANSPARENT) : (style | WS_EX_TRANSPARENT);
        if (target != style) SetWindowLong(h, GWL_EXSTYLE, target);
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        double maxLeft = Math.Max(area.Left, area.Right - ActualWidth);
        double maxTop  = Math.Max(area.Top,  area.Bottom - ActualHeight);

        if (_userPlaced)
        {
            Left = Math.Clamp(_userOrigin.X, area.Left, maxLeft);
            Top  = Math.Clamp(_userOrigin.Y, area.Top,  maxTop);
            return;
        }

        const double gap = 8;
        const double side = 14, topM = 28, botM = 14;
        var wm = _watermark();
        if (wm != null && wm.IsVisible && wm.ActualWidth > 0)
        {
            double y = wm.Top;
            // Left corners: card to the RIGHT of watermark. Right corners: to the LEFT.
            double x = _corner % 2 == 0 ? wm.Left + wm.ActualWidth + gap : wm.Left - ActualWidth - gap;

            // Off-screen fallback: if the horizontal placement overflows either edge, drop the card one row BELOW the
            // watermark instead of letting it clip (the user asked for both to stay visible).
            if (x < area.Left || x + ActualWidth > area.Right)
            {
                x = _corner % 2 == 0 ? wm.Left : Math.Max(area.Left, wm.Left + wm.ActualWidth - ActualWidth);
                y = _corner < 2 ? wm.Top + wm.ActualHeight + gap : wm.Top - ActualHeight - gap;
            }

            Left = Math.Clamp(x, area.Left, maxLeft);
            Top  = Math.Clamp(y, area.Top,  maxTop);
            return;
        }

        Left = Math.Clamp(_corner % 2 == 0 ? area.Left + side : area.Right - ActualWidth - side, area.Left, maxLeft);
        Top  = Math.Clamp(_corner < 2       ? area.Top + topM  : area.Bottom - ActualHeight - botM, area.Top, maxTop);
    }
}
