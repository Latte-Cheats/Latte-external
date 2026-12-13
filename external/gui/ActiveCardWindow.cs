// ActiveCardWindow: an always-on-top, click-through, non-activating window that lists the features currently on
// (Aim / Rage / Trigger / ESP / Chams / Tracers / ...). Styled to match the main watermark. Positioned at one of the
// four corners of the work area; by default it sits one row below the watermark in the same corner so the two read
// as a stack. Opacity and typography share the Latte dashboard theme (DynamicResource keys resolve against the
// app-level resources).
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Latte;

public sealed class ActiveCardModel : INotifyPropertyChanged
{
    public ObservableCollection<string> Lines { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    public bool HasAny => Lines.Count > 0;

    public void Set(IReadOnlyList<string> newLines)
    {
        if (newLines.Count == Lines.Count)
        {
            bool same = true;
            for (int i = 0; i < Lines.Count; i++) if (!string.Equals(Lines[i], newLines[i], StringComparison.Ordinal)) { same = false; break; }
            if (same) return;
        }
        Lines.Clear();
        foreach (var l in newLines) Lines.Add(l);
        Raise(nameof(HasAny));
    }
}

public sealed class ActiveCardWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

    private int _corner;
    private readonly ActiveCardModel _model;
    private readonly StackPanel _list;

    public ActiveCardWindow(ActiveCardModel model)
    {
        _model = model;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Latte active card";

        var border = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 9),
            SnapsToDevicePixels = true,
        };
        border.SetResourceReference(Border.BackgroundProperty, "Bg.Card");
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Card");

        var root = new StackPanel { Orientation = Orientation.Vertical };
        var header = new TextBlock { Text = "ACTIVE", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), Opacity = .72 };
        header.SetResourceReference(TextBlock.ForegroundProperty, "Text.Muted");
        root.Children.Add(header);
        _list = new StackPanel { Orientation = Orientation.Vertical };
        root.Children.Add(_list);
        border.Child = root;
        Content = border;

        _model.Lines.CollectionChanged += (_, _) => Rebuild();
        Rebuild();
        SizeChanged += (_, _) => Place();
    }

    public int Corner { get => _corner; set { _corner = value; Place(); } }
    public double OffsetFromWatermark { get; set; } = 70; // px. Keeps active card below/above watermark in the same corner.

    private void Rebuild()
    {
        _list.Children.Clear();
        if (_model.Lines.Count == 0)
        {
            var empty = new TextBlock { Text = "nothing on", FontSize = 11, Opacity = .55 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Text.Muted");
            _list.Children.Add(empty);
        }
        else foreach (var line in _model.Lines)
        {
            var tb = new TextBlock { Text = line, FontSize = 12.5, Margin = new Thickness(0, 1, 0, 1) };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            _list.Children.Add(tb);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        Place();
    }

    private void Place()
    {
        // Mirror WatermarkWindow's placement math exactly so the two share a side. The y-offset keeps the active card
        // directly below the watermark in top corners, and directly above it in bottom corners.
        var area = SystemParameters.WorkArea;
        const double sideMargin = 14;
        const double topMargin = 28;
        const double bottomMargin = 14;
        Left = _corner % 2 == 0 ? area.Left + sideMargin : area.Right - ActualWidth - sideMargin;
        Top = _corner < 2
            ? area.Top + topMargin + OffsetFromWatermark
            : area.Bottom - ActualHeight - bottomMargin - OffsetFromWatermark;
    }
}
