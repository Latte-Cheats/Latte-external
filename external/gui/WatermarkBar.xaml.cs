using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Latte;

public partial class WatermarkBar : UserControl
{
    public WatermarkBar() => InitializeComponent();
}

/// <summary>What the watermark shows. Shared by the Settings preview and the on-screen overlay.</summary>
public sealed class WatermarkModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    private static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

    private string _game = "Rivals", _session = "00:00:00", _ping = "42", _user = "Fruity", _clock = "", _fps = "144";
    private Brush _gameDot = Brushes.LimeGreen;
    private bool _showGame = true, _showFps = true, _showSession = true, _showPing = true, _showUser = true, _showClock;

    public string Game { get => _game; set => Set(ref _game, value); }
    public Brush GameDot { get => _gameDot; set => Set(ref _gameDot, value); }
    public string Fps { get => _fps; set => Set(ref _fps, value); }
    public string Session { get => _session; set => Set(ref _session, value); }
    public string Ping { get => _ping; set => Set(ref _ping, value); }
    public string User { get => _user; set => Set(ref _user, value); }
    public string Clock { get => _clock; set => Set(ref _clock, value); }

    public bool ShowGame { get => _showGame; set { Set(ref _showGame, value); Raise(nameof(GameVisibility)); } }
    public bool ShowFps { get => _showFps; set { Set(ref _showFps, value); Raise(nameof(FpsVisibility)); } }
    public bool ShowSession { get => _showSession; set { Set(ref _showSession, value); Raise(nameof(SessionVisibility)); } }
    public bool ShowPing { get => _showPing; set { Set(ref _showPing, value); Raise(nameof(PingVisibility)); } }
    public bool ShowUser { get => _showUser; set { Set(ref _showUser, value); Raise(nameof(UserVisibility)); } }
    public bool ShowClock { get => _showClock; set { Set(ref _showClock, value); Raise(nameof(ClockVisibility)); } }

    public Visibility GameVisibility => V(_showGame);
    public Visibility FpsVisibility => V(_showFps);
    public Visibility SessionVisibility => V(_showSession);
    public Visibility PingVisibility => V(_showPing);
    public Visibility UserVisibility => V(_showUser);
    public Visibility ClockVisibility => V(_showClock);

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// The watermark as a real overlay: a small always-on-top window in a screen corner that the mouse passes straight through.
/// </summary>
public sealed class WatermarkWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    private const uint WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;

    private int _corner;   // 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right
    private Func<bool>? _menuVisible;
    private bool _userPlaced;
    private System.Windows.Point _userOrigin;

    public WatermarkWindow(WatermarkModel model) : this(model, null) { }

    public WatermarkWindow(WatermarkModel model, Func<bool>? menuVisible)
    {
        _menuVisible = menuVisible;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Latte watermark";
        Content = new WatermarkBar { DataContext = model };
        SizeChanged += (_, _) => Place();

        // Native OS-level drag (WM_NCLBUTTONDOWN + HTCAPTION): the OS runs the per-frame move loop instead of WPF
        // re-compositing the AllowsTransparency layered window on every WM_MOUSEMOVE. Smooth even at 60 Hz. Only
        // honored while the main menu is up (configure mode).
        MouseLeftButtonDown += (_, _) =>
        {
            if (_menuVisible?.Invoke() != true) return;
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(h, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
            _userPlaced = true;
            _userOrigin = new System.Windows.Point(Left, Top);
        };
    }

    public int Corner
    {
        get => _corner;
        set { if (_corner == value) return; _corner = value; _userPlaced = false; Place(); }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        // WS_EX_TRANSPARENT is toggled by SyncInteractivity; it starts transparent so initial clicks pass through to
        // the game until the user opens the menu.
        int style = GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
        SetWindowLong(h, GWL_EXSTYLE, style);
        Place();
    }

    // Called by the status tick: flip click-through when the main menu toggles. Grabbable while the menu is up,
    // transparent to clicks the rest of the time.
    public void SyncInteractivity()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        int style = GetWindowLong(h, GWL_EXSTYLE);
        bool grabbable = _menuVisible?.Invoke() == true;
        int target = grabbable ? (style & ~WS_EX_TRANSPARENT) : (style | WS_EX_TRANSPARENT);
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
        const double sideMargin = 14, topMargin = 28, bottomMargin = 14;
        double x = _corner % 2 == 0 ? area.Left + sideMargin : area.Right - ActualWidth - sideMargin;
        double y = _corner < 2 ? area.Top + topMargin : area.Bottom - ActualHeight - bottomMargin;
        Left = Math.Clamp(x, area.Left, maxLeft);
        Top  = Math.Clamp(y, area.Top,  maxTop);
    }
}
