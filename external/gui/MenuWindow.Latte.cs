using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Latte;

/// <summary>
/// The six Latte backgrounds (picture or looping video, with a sidebar and colours to match),
/// the menu key that shows and hides Latte, and the first-start tutorial.
/// </summary>
public partial class MenuWindow
{
    // ================================================================ Latte backgrounds
    /// <summary>Hue null = the theme's own latte colours.</summary>
    private sealed record LatteBg(string Id, string Name, bool Dark, double? Hue);

    private static readonly LatteBg[] LatteBackgrounds =
    [
        new("amber-cafe", "Amber Café", true, null),
        new("alpine-dawn", "Alpine Dawn", false, null),
        new("alpine-dusk", "Alpine Dusk", true, 18),
        new("midnight-coast", "Midnight Coast", true, 174),
        new("emerald-canopy", "Emerald Canopy", true, 138),
        new("turquoise-shore", "Turquoise Shore", false, 186),
    ];

    /// <summary>How the sidebar's frosted copy of the background looks.</summary>
    private const double MirrorBlur = 22, MirrorBlend = 50;

    private static string LatteDir => System.IO.Path.Combine(AppContext.BaseDirectory, "Backgrounds");
    private static string LattePath(LatteBg b, bool video) => System.IO.Path.Combine(LatteDir, b.Id + (video ? ".mp4" : ".jpg"));
    private bool _latteSync;

    private void InitLatte()
    {
        BuildLatteTiles(LatteTiles, "LatteBg", 113, 64, new Thickness(0, 0, 10, 12));
        BuildLatteTiles(TourTiles, "TourBg", 116, 65, new Thickness(0, 0, 8, 10));
        if (_mediaMain.Preset.Length > 0) SetLatteKind(_mediaMain.IsVideo);
        MarkLatteTile(_mediaMain.Preset.Length > 0 ? _mediaMain.Preset : null);
        UpdateMediaUi();
        InitMenuKey();
        InitTour();
    }

    private void BuildLatteTiles(Panel host, string group, double w, double h, Thickness margin)
    {
        foreach (var b in LatteBackgrounds)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("LatteTile"),
                GroupName = group,
                Content = b.Name,
                Tag = b.Id,
                Width = w,
                MinHeight = h,
                Margin = margin,
                ToolTip = b.Name + (b.Dark ? " · dark" : " · light"),
            };
            var thumb = System.IO.Path.Combine(LatteDir, b.Id + "-thumb.jpg");
            try
            {
                if (File.Exists(thumb))
                {
                    var brush = new ImageBrush(LoadPicture(thumb)) { Stretch = Stretch.UniformToFill };
                    brush.Freeze();
                    rb.Background = brush;
                }
            }
            catch { /* a broken thumbnail just leaves the tile plain */ }
            AutomationProperties.SetName(rb, "Latte background " + b.Name);
            rb.Checked += (_, _) => { if (!_latteSync) ApplyLatte(b, LatteKindVideo.IsChecked == true); };
            host.Children.Add(rb);
        }
    }

    private static BitmapSource LoadPicture(string path)
    {
        var bmp = new BitmapImage();
        using (var fs = File.OpenRead(path))
        {
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = fs;
            bmp.EndInit();
        }
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Shows a Latte background, gives the sidebar a frosted copy of it and sets the colours to match.</summary>
    private void ApplyLatte(LatteBg b, bool video)
    {
        string path = LattePath(b, video);
        if (!File.Exists(path))
        {
            ShowMediaHint($"\"{b.Name}\" is missing from the app's Backgrounds folder.", true);
            Log("WARN", $"Latte background \"{b.Name}\" not found next to the app");
            MarkLatteTile(_mediaMain.Preset.Length > 0 ? _mediaMain.Preset : null);
            return;
        }

        var m = _mediaMain;
        m.Blend = b.Dark ? 30 : 36;
        m.Darken = 0; m.Blur = 0; m.Mono = false; m.Tint = false; m.Vignette = false; m.Paused = false;
        UseMediaFile(false, path, copy: false, preset: b);

        var s = _mediaSide;
        s.Blend = MirrorBlend; s.Blur = MirrorBlur;
        s.Darken = 0; s.Mono = false; s.Tint = false; s.Vignette = false; s.Paused = false;
        UseMirror(log: false);

        // colours that suit the picture: light or dark menu, and an accent taken from it
        if (_isDark != b.Dark) SetTheme(b.Dark);
        if (b.Hue is { } hue) { AccentHue.Value = hue; SelectAccent("Custom"); }
        else SelectAccent("Latte");
        SelectSidebar("Accent");

        SetLatteKind(video);
        MarkLatteTile(b.Id);
        SyncFxControls();
        UpdateMediaUi();
        SaveSoon();
    }

    /// <summary>Ticks the tile of this background in both galleries (none for your own picture or no background).</summary>
    private void MarkLatteTile(string? id)
    {
        if (LatteTiles == null || TourTiles == null) return;
        bool was = _latteSync;
        _latteSync = true;
        foreach (var panel in new[] { LatteTiles, TourTiles })
            foreach (RadioButton rb in panel.Children)
                rb.IsChecked = id != null && (string)rb.Tag == id;
        _latteSync = was;
    }

    private void LatteKind_Checked(object sender, RoutedEventArgs e) => LatteKindChanged(sender == LatteKindVideo);
    private void TourKind_Checked(object sender, RoutedEventArgs e) => LatteKindChanged(sender == TourKindVideo);

    private void LatteKindChanged(bool video)
    {
        if (_latteSync || !_ready || LatteKindVideo == null || TourKindVideo == null) return;
        SetLatteKind(video);
        // switching picture/video while a Latte background is on swaps it straight away
        if (LatteBackgrounds.FirstOrDefault(l => l.Id == _mediaMain.Preset) is { } b && _mediaMain.IsVideo != video) ApplyLatte(b, video);
    }

    private void SetLatteKind(bool video)
    {
        if (LatteKindVideo == null || TourKindVideo == null) return;
        bool was = _latteSync;
        _latteSync = true;
        LatteKindVideo.IsChecked = TourKindVideo.IsChecked = video;
        LatteKindPicture.IsChecked = TourKindPicture.IsChecked = !video;
        _latteSync = was;
    }

    /// <summary>Removes the picture or video from one slot.</summary>
    private void ClearMediaSlot(bool side)
    {
        var layer = side ? SideMedia : MainMedia;
        var bg = side ? _mediaSide : _mediaMain;
        layer.Clear();
        bg.Path = ""; bg.OriginalName = ""; bg.IsVideo = false; bg.Preset = ""; bg.Mirror = false;
        if (!NoSave) DeleteStoredMedia(side ? "sidebar-" : "main-", keep: null, alsoIf: null);
        if (!side) MarkLatteTile(null);
        ApplyMediaLook();
        SyncFxControls();
        UpdateMediaUi();
        SaveSoon();
    }

    // ================================================================ menu key
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpFn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;

    private const int VkAlt = 0x12;
    private int _menuVk = VkAlt;
    private string _menuKeyName = "Alt";
    private bool _capturingKey, _keyHeld, _keyDirty, _keyWaitUp;
    private DispatcherTimer? _keyTimer;
    // Low-level keyboard hook: catches EVERY system-wide key event with no polling, so a tap shorter than the poll
    // interval cannot be missed. The field keeps a strong ref to the delegate - without this the GC can collect it
    // while the hook is installed and Windows crashes the process on the next key event.
    private IntPtr _llHook;
    private LowLevelKeyboardProc? _llHookProc;

    private void InitMenuKey()
    {
        UpdateMenuKeyUi();
        PreviewKeyDown += MenuKey_PreviewKeyDown;
        if (Headless) return;   // screenshots and automated checks never react to the real keyboard
        _keyTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
        _keyTimer.Tick += (_, _) => PollMenuKey();
        _keyTimer.Start();
        InstallKeyboardHook();
        Closed += (_, _) => { UninstallKeyboardHook(); _keyTimer?.Stop(); };
        AppendDiag($"InitMenuKey: timer started, hook={_llHook != IntPtr.Zero}, menuVk=0x{_menuVk:x2} name={_menuKeyName}");
    }

    private void InstallKeyboardHook()
    {
        if (_llHook != IntPtr.Zero) return;
        _llHookProc = LowLevelKeyboardHook;
        var hMod = GetModuleHandle(System.Diagnostics.Process.GetCurrentProcess().MainModule!.ModuleName);
        _llHook = SetWindowsHookEx(WH_KEYBOARD_LL, _llHookProc, hMod, 0);
        if (_llHook == IntPtr.Zero) AppendDiag("InstallKeyboardHook: SetWindowsHookEx returned 0");
    }

    private void UninstallKeyboardHook()
    {
        if (_llHook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_llHook);
        _llHook = IntPtr.Zero;
        _llHookProc = null;
    }

    // Called by the OS on every key event. Keep this fast - Windows unhooks if callbacks exceed LowLevelHooksTimeout
    // (default 300 ms). We only read the vk code, update small flags, and marshal MenuKeyPressed to the UI thread via
    // BeginInvoke so we never block here.
    private IntPtr LowLevelKeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || _capturingKey) return CallNextHookEx(_llHook, nCode, wParam, lParam);
        int vk = Marshal.ReadInt32(lParam);              // KBDLLHOOKSTRUCT.vkCode is the first DWORD
        int msg = wParam.ToInt32();
        bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        bool isUp   = msg == WM_KEYUP   || msg == WM_SYSKEYUP;

        if (!IsModifier(_menuVk))
        {
            // Non-modifier menu key: edge-trigger on keydown.
            if (isDown && SameKey(_menuVk, vk) && !_keyHeld)
            {
                _keyHeld = true;
                Dispatcher.BeginInvoke(new Action(MenuKeyPressed));
            }
            else if (isUp && SameKey(_menuVk, vk))
            {
                _keyHeld = false;
            }
        }
        else
        {
            // Modifier menu key (Alt/Ctrl/Shift): hold-and-release with dirty-check on any combination key during the
            // hold. A plain tap toggles the menu; Alt+anything stays as the OS shortcut.
            if (isDown)
            {
                if (SameKey(_menuVk, vk))
                {
                    if (!_keyHeld) { _keyHeld = true; _keyDirty = false; }
                }
                else if (_keyHeld && IsCombinationKey(vk))
                {
                    _keyDirty = true;
                }
            }
            else if (isUp && SameKey(_menuVk, vk) && _keyHeld)
            {
                _keyHeld = false;
                bool dirty = _keyDirty;
                if (!dirty) Dispatcher.BeginInvoke(new Action(MenuKeyPressed));
            }
        }
        return CallNextHookEx(_llHook, nCode, wParam, lParam);
    }

    private static bool IsKeyDownNow(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12;
    private static bool SameKey(int vk, int k) => k == vk || vk switch
    {
        0x10 => k is 0xA0 or 0xA1,
        0x11 => k is 0xA2 or 0xA3,
        0x12 => k is 0xA4 or 0xA5,
        _ => false,
    };

    /// <summary>
    /// Watches the menu key, in game or not. Alt, Ctrl and Shift count as a tap on their own only, so Alt+Tab
    /// or Ctrl+C never toggle the menu; any other key toggles as soon as it goes down.
    /// </summary>
    private int _pollLog;
    private void PollMenuKey()
    {
        bool down = IsKeyDownNow(_menuVk);
        // Heartbeat: every ~5 s (200 ticks at 25 ms) log the current key state so we know the timer is alive
        // and can see what _menuVk / _capturingKey / _keyDirty are at that moment.
        if (++_pollLog >= 200)
        {
            _pollLog = 0;
            try { AppendDiag($"PollMenuKey hb: menuVk=0x{_menuVk:x2}({_menuKeyName}) capturing={_capturingKey} waitUp={_keyWaitUp} held={_keyHeld} dirty={_keyDirty} down={down} tour={TourLayer?.Visibility}"); } catch { }
        }
        if (_capturingKey) { _keyHeld = false; return; }
        if (_keyWaitUp) { if (!down) _keyWaitUp = false; return; }   // the key that was just bound: wait for it to be let go

        if (!IsModifier(_menuVk))
        {
            if (down && !_keyHeld) { _keyHeld = true; MenuKeyPressed(); }
            else if (!down) _keyHeld = false;
            return;
        }

        if (down)
        {
            if (!_keyHeld) { _keyHeld = true; _keyDirty = false; }
            if (!_keyDirty)
                for (int k = 0x01; k < 0xFF; k++)
                {
                    // Dirty only if the user actually ALSO typed another "real" key - a letter, digit, function key,
                    // Tab/Enter/Esc/Space, arrow, numpad. Every other virtual key is either noise (mouse buttons, media
                    // keys that keyboard drivers can report as perpetually held, Win key, PrintScreen, lock keys,
                    // modifier variants) or part of a gameplay keybind we don't want to block the menu toggle.
                    if (SameKey(_menuVk, k)) continue;
                    if (!IsCombinationKey(k)) continue;
                    if (IsKeyDownNow(k)) { _keyDirty = true; AppendDiag($"PollMenuKey: dirty by vk=0x{k:x2}"); break; }
                }
        }
        else if (_keyHeld)
        {
            _keyHeld = false;
            if (!_keyDirty) MenuKeyPressed();
            else AppendDiag("PollMenuKey: release ignored because dirty");
        }
    }

    private void MenuKeyPressed()
    {
        AppendDiag($"MenuKeyPressed: tour={TourLayer?.Visibility}");
        if (TourLayer != null && TourLayer.Visibility == Visibility.Visible)
        {
            // the tutorial never hides the menu: on the key step it shows that the key works
            if (_tour.Length > 0 && _tour[_tourStep].Kind == TourKind.Key) TourKeyWorked();
            return;
        }
        ToggleMenu();
    }

    // A "real combination key" for Alt-dirty detection: letter, digit, function key, Tab/Enter/Esc/Space/Backspace,
    // arrow/Home/End/PgUp/PgDn/Ins/Del, numpad. Deliberately excludes mouse buttons (0x01-0x06), modifier variants
    // (0x10-0x12, 0xA0-0xA5), Win keys (0x5B-0x5D), PrintScreen (0x2C), lock keys (0x14, 0x90, 0x91), browser keys
    // (0xA6-0xAC), volume keys (0xAD-0xAF), media keys (0xB0-0xB7) and OEM keys - any of these being "down" per
    // GetAsyncKeyState is either noise (keyboard drivers often report media/volume keys as perpetually held) or a
    // legitimate gameplay state (Mouse 2 aim keybind, numlock on) that should NOT block the menu toggle.
    private static bool IsCombinationKey(int k)
    {
        if (k == 0x2C) return false;                           // PrintScreen sits inside 0x20-0x2F, exclude explicitly
        return
            k == 0x08 || k == 0x09 || k == 0x0D || k == 0x1B || // Backspace / Tab / Enter / Esc
            (k >= 0x20 && k <= 0x2F) ||                         // Space, PgUp/Dn, Home/End, arrows, Insert, Delete
            (k >= 0x30 && k <= 0x5A) ||                         // digits, letters
            (k >= 0x60 && k <= 0x6F) ||                         // numpad
            (k >= 0x70 && k <= 0x87);                           // F1-F24
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private void ToggleMenu()
    {
        bool wasVis = IsVisible;
        bool wasMin = WindowState == WindowState.Minimized;
        try { AppendDiag($"Menu key: enter · IsVisible={wasVis} State={WindowState}"); } catch { }
        if (wasVis && !wasMin)
        {
            RaiseHideRequested();
            Hide();
            MainMedia.Suspend(true);
            SideMedia.Suspend(true);
            try { AppendDiag($"Menu key: hid · IsVisible={IsVisible}"); } catch { }
        }
        else
        {
            RaiseShowRequested();
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            MainMedia.Suspend(false);
            SideMedia.Suspend(false);
            ForceToForeground();
            AppendDiag($"Menu key: shown · IsVisible={IsVisible}");
        }
    }

    // Write a one-liner into attach.log alongside everything else diagnostic. We don't have Wire.cs's Diag from here.
    static void AppendDiag(string line)
    {
        try
        {
            var p = System.IO.Path.Combine(AppContext.BaseDirectory, "data", "attach.log");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
            System.IO.File.AppendAllText(p, DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine);
        }
        catch { }
    }

    // Pulls the overlay to the front of the Z order AND makes it the foreground window, even when a fullscreen app
    // owns the foreground. Uses AttachThreadInput so SetForegroundWindow succeeds against the restriction that only
    // the foreground thread may change the foreground. ShowWindow + SetWindowPos TOPMOST handle the Z order.
    private void ForceToForeground()
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) { AppendDiag("ForceToForeground: handle==0"); Activate(); return; }
        try
        {
            var foreground = GetForegroundWindow();
            uint ourTid = GetCurrentThreadId();
            uint foreTid = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
            bool attached = false;
            if (foreTid != 0 && foreTid != ourTid)
                attached = AttachThreadInput(foreTid, ourTid, true);
            // SW_SHOW = 5, SW_SHOWNOACTIVATE = 4. SW_SHOW displays and activates.
            ShowWindow(handle, 5);
            // Toggle TOPMOST off-on so the Z order is actually re-evaluated. HWND_NOTOPMOST = -2, HWND_TOPMOST = -1.
            // SWP_NOMOVE|SWP_NOSIZE = 0x0003.
            SetWindowPos(handle, new IntPtr(-2), 0, 0, 0, 0, 0x0003);
            SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0003);
            BringWindowToTop(handle);
            bool fgOk = SetForegroundWindow(handle);
            if (attached) AttachThreadInput(foreTid, ourTid, false);
            Activate();
            try { Focus(); } catch { }
            AppendDiag($"Menu key: force-top · hwnd={handle} fgOk={fgOk} IsVisible={IsVisible}");
        }
        catch (Exception e) { AppendDiag("ForceToForeground threw: " + e); }
    }

    private void MenuKey_Click(object sender, RoutedEventArgs e) => BeginKeyCapture();
    private void TourKeyChange_Click(object sender, RoutedEventArgs e) => BeginKeyCapture();
    private void TourKeyDefault_Click(object sender, RoutedEventArgs e) => SetMenuKey(VkAlt, "Alt");

    private void BeginKeyCapture()
    {
        _capturingKey = true;
        MenuKeyBtn.Content = "Press a key…";
        TourKeyText.Text = "…";
        TourKeyChange.Content = "Press a key…";
        TourKeyTestText.Text = "Press the key you want to use. Esc cancels.";
        TourKeyDot.SetResourceReference(Shape.FillProperty, "Accent");
    }

    private void EndKeyCapture()
    {
        _capturingKey = false;
        UpdateMenuKeyUi();
    }

    private void MenuKey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingKey) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape) { EndKeyCapture(); return; }
        if (key is Key.None or Key.LWin or Key.RWin or Key.DeadCharProcessed) return;
        var (vk, name) = KeyInfo(key);
        if (vk <= 0) return;
        _keyWaitUp = true;   // don't count this very press as a toggle
        _capturingKey = false;
        SetMenuKey(vk, name);
    }

    private void SetMenuKey(int vk, string name)
    {
        bool changed = vk != _menuVk;
        _menuVk = vk;
        _menuKeyName = name;
        _keyHeld = _keyDirty = false;
        UpdateMenuKeyUi();
        if (changed && !_loading) Log("INFO", $"Menu key set to {name}");
        SaveSoon();
    }

    private void UpdateMenuKeyUi()
    {
        MenuKeyBtn.Content = _menuKeyName;
        TourKeyText.Text = _menuKeyName;
        TourKeyChange.Content = "Change key";
        TourKeyDefault.Visibility = _menuVk == VkAlt ? Visibility.Collapsed : Visibility.Visible;
        TourKeyTestText.Text = $"Try it: press {_menuKeyName} now.";
        TourKeyDot.SetResourceReference(Shape.FillProperty, "Text.Muted");
        if (TourLayer.Visibility == Visibility.Visible && _tour.Length > 0 && _tour[_tourStep].Kind is TourKind.Key or TourKind.Done)
            TourBody.Text = TourBodyFor(_tour[_tourStep]);
    }

    private void TourKeyWorked()
    {
        TourKeyTestText.Text = $"That works. {_menuKeyName} shows and hides Latte.";
        TourKeyDot.SetResourceReference(Shape.FillProperty, "Success");
    }

    private static (int vk, string name) KeyInfo(Key key) => key switch
    {
        Key.LeftAlt or Key.RightAlt => (VkAlt, "Alt"),
        Key.LeftCtrl or Key.RightCtrl => (0x11, "Ctrl"),
        Key.LeftShift or Key.RightShift => (0x10, "Shift"),
        _ => (KeyInterop.VirtualKeyFromKey(key), KeyName(key)),
    };

    private static string KeyName(Key k) => k switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (int)(k - Key.NumPad0),
        Key.Return => "Enter",
        Key.Back => "Backspace",
        Key.Capital => "Caps Lock",
        Key.Prior => "Page Up",
        Key.Next => "Page Down",
        Key.Space => "Space",
        Key.Snapshot => "Print Screen",
        Key.Scroll => "Scroll Lock",
        Key.Apps => "Menu",
        Key.Multiply => "Num *",
        Key.Add => "Num +",
        Key.Subtract => "Num -",
        Key.Divide => "Num /",
        Key.Decimal => "Num .",
        Key.Oem3 => "`",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemOpenBrackets => "[",
        Key.Oem6 => "]",
        Key.Oem5 => "\\",
        Key.Oem1 => ";",
        Key.OemQuotes => "'",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        _ => k.ToString(),
    };

    // ================================================================ tutorial
    private enum TourKind { Center, Spot, Key, Background, Done }
    private sealed record TourStep(string Title, string Body, TourKind Kind, Func<FrameworkElement?>? Target = null);

    private TourStep[] _tour = [];
    private int _tourStep;
    private bool _tutorialDone;

    private void InitTour()
    {
        _tour =
        [
            new("Welcome to Latte", "Here's a quick look around. Then you'll pick the key that opens Latte and a background you like. It takes about a minute.", TourKind.Center),
            new("Pages", "Everything lives in these pages. Aimbot, Visuals, Misc and Games hold your features. Config, Console and Settings are under System.", TourKind.Spot, () => NavList),
            new("Configs", "Choose which config is in use and save your changes to it. A new config starts as a copy of the one you're using.", TourKind.Spot, () => TopActions),
            new("Modules", "Switch features on from these cards and adjust them right here. Everything you change is saved.", TourKind.Spot, () => ModulesSection),
            new("Preview and live log", "See how the ESP looks on the character preview, and follow everything Latte does in the live log.", TourKind.Spot, () => RightPanel),
            new("Your menu key", "", TourKind.Key),
            new("Pick a background", "Choose a Latte background as a still picture or a looping video, or upload your own. The sidebar and colours change to match, and the preview shows how your menu will look.", TourKind.Background),
            new("You're all set", "", TourKind.Done),
        ];
        for (int i = 0; i < _tour.Length; i++)
            TourDots.Children.Add(new Border { Height = 6, Width = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(4, 0, 0, 0) });

        TourLayer.SizeChanged += (_, _) => { if (TourLayer.Visibility == Visibility.Visible) PlaceTour(); };
        PreviewKeyDown += Tour_PreviewKeyDown;
        Loaded += (_, _) =>
        {
            if (!CheckBuild()) AfterBuildCheck();   // a wrong Roblox build shows its own screen first
        };
    }

    private string TourBodyFor(TourStep st) => st.Kind switch
    {
        TourKind.Key => IsModifier(_menuVk)
            ? $"Tap {_menuKeyName} on its own to show or hide Latte, even while you're in a game. Using it with another key, like {_menuKeyName}+Tab, won't toggle the menu. You can change it to any key you like."
            : $"Press {_menuKeyName} to show or hide Latte, even while you're in a game. You can change it to any key you like.",
        TourKind.Done => $"Press {_menuKeyName} to show or hide Latte. You can change the key in Misc, pick another background in Settings, and replay this tutorial from Settings at any time.",
        _ => st.Body,
    };

    private void ShowTour(int step)
    {
        if (_tour.Length == 0) return;
        SensPickPopup.IsOpen = false;
        ProfilePopup.IsOpen = false;
        NotifPopup.IsOpen = false;
        _tourStep = Math.Clamp(step, 0, _tour.Length - 1);
        TourLayer.Visibility = Visibility.Visible;
        ShowTourStep();
    }

    private void ShowTourStep()
    {
        var st = _tour[_tourStep];
        if (st.Kind == TourKind.Spot)
        {
            NavDashboard.IsChecked = true;   // the spotlight steps point at the Dashboard
            MainScroll.ScrollToTop();
        }
        if (_capturingKey) EndKeyCapture();

        TourStepText.Text = $"STEP {_tourStep + 1} OF {_tour.Length}";
        for (int i = 0; i < TourDots.Children.Count; i++)
        {
            var dot = (Border)TourDots.Children[i];
            dot.Width = i == _tourStep ? 18 : 6;
            dot.SetResourceReference(Border.BackgroundProperty, i == _tourStep ? "Accent" : "Border.Input");
        }
        TourTitle.Text = st.Title;
        TourBody.Text = TourBodyFor(st);
        TourKeyPanel.Visibility = st.Kind == TourKind.Key ? Visibility.Visible : Visibility.Collapsed;
        TourBgPanel.Visibility = st.Kind == TourKind.Background ? Visibility.Visible : Visibility.Collapsed;
        if (st.Kind == TourKind.Key) UpdateMenuKeyUi();
        TourCard.Width = st.Kind == TourKind.Background ? 820 : 404;

        TourBack.Visibility = _tourStep > 0 && st.Kind != TourKind.Done ? Visibility.Visible : Visibility.Collapsed;
        TourSkip.Visibility = st.Kind == TourKind.Done ? Visibility.Collapsed : Visibility.Visible;
        TourNext.Content = _tourStep == 0 ? "Let's go" : st.Kind == TourKind.Done ? "Start using Latte" : "Next";
        AutomationProperties.SetName(TourCard, "Tutorial: " + st.Title);

        if (st.Kind == TourKind.Background) SetTourPreview();
        else TourPreview.Background = null;

        UpdateLayout();
        PlaceTour();
        if (!Headless) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => TourNext.Focus());
    }

    /// <summary>The live menu itself, scaled down: the background, sidebar and colours exactly as they are now.</summary>
    private void SetTourPreview()
    {
        double w = 378;
        double h = Frame.ActualWidth > 0 ? w * Frame.ActualHeight / Frame.ActualWidth : w * 0.62;
        TourPreview.Width = w;
        TourPreview.Height = h;
        TourPreview.Background = new VisualBrush(Frame) { Stretch = Stretch.Uniform };
    }

    /// <summary>Dims everything except the area the step is about, rings it, and puts the card beside it.</summary>
    private void PlaceTour()
    {
        double W = TourLayer.ActualWidth, H = TourLayer.ActualHeight;
        if (W < 1 || H < 1 || _tour.Length == 0) return;
        var st = _tour[_tourStep];

        Rect? hole = null;
        if (st.Kind == TourKind.Spot && st.Target?.Invoke() is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } t)
        {
            var r = t.TransformToVisual(TourLayer).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight));
            if (IsInside(t, MainScroll))
                r.Intersect(MainScroll.TransformToVisual(TourLayer).TransformBounds(new Rect(0, 0, MainScroll.ActualWidth, MainScroll.ActualHeight)));
            if (!r.IsEmpty)
            {
                r.Inflate(8, 8);
                r.Intersect(new Rect(6, 6, W - 12, H - 12));
                if (!r.IsEmpty) hole = r;
            }
        }

        Geometry dim = new RectangleGeometry(new Rect(0, 0, W, H), 15, 15);
        if (hole is { } hr) dim = new CombinedGeometry(GeometryCombineMode.Exclude, dim, new RectangleGeometry(hr, 12, 12));
        dim.Freeze();
        TourDim.Data = dim;

        if (hole is { } ring)
        {
            TourRing.Visibility = Visibility.Visible;
            TourRing.Margin = new Thickness(ring.X, ring.Y, 0, 0);
            TourRing.Width = ring.Width;
            TourRing.Height = ring.Height;
        }
        else TourRing.Visibility = Visibility.Collapsed;

        TourCard.Measure(new Size(TourCard.Width, double.PositiveInfinity));
        double cw = TourCard.Width, ch = TourCard.DesiredSize.Height;
        const double gap = 20, edge = 16;
        double x = (W - cw) / 2, y = (H - ch) / 2;
        if (hole is { } h)
        {
            if (h.Right + gap + cw <= W - edge) { x = h.Right + gap; y = Math.Clamp(h.Y, edge, Math.Max(edge, H - ch - edge)); }
            else if (h.X - gap - cw >= edge) { x = h.X - gap - cw; y = Math.Clamp(h.Y, edge, Math.Max(edge, H - ch - edge)); }
            else if (h.Bottom + gap + ch <= H - edge) { x = Math.Clamp(h.X, edge, W - cw - edge); y = h.Bottom + gap; }
            else if (h.Y - gap - ch >= edge) { x = Math.Clamp(h.X, edge, W - cw - edge); y = h.Y - gap - ch; }
        }
        TourCard.Margin = new Thickness(Math.Max(edge, x), Math.Max(edge, y), 0, 0);
    }

    private static bool IsInside(DependencyObject child, DependencyObject parent)
    {
        for (var d = child; d != null; d = VisualTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }

    private void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (_tour[_tourStep].Kind == TourKind.Done) { FinishTour(skipped: false); return; }
        _tourStep++;
        ShowTourStep();
    }

    private void TourBack_Click(object sender, RoutedEventArgs e)
    {
        if (_tourStep == 0) return;
        _tourStep--;
        ShowTourStep();
    }

    private void TourSkip_Click(object sender, RoutedEventArgs e) => FinishTour(skipped: true);
    private void ReplayTour_Click(object sender, RoutedEventArgs e) => ShowTour(0);

    private void FinishTour(bool skipped)
    {
        if (_capturingKey) EndKeyCapture();
        TourLayer.Visibility = Visibility.Collapsed;
        TourPreview.Background = null;   // stop drawing the live preview
        NavDashboard.IsChecked = true;
        bool first = !_tutorialDone;
        _tutorialDone = true;
        if (first || !skipped) Log("OK", skipped ? "Tutorial skipped · replay it any time from Settings" : $"Tutorial done · {_menuKeyName} shows and hides Latte");
        SaveSoon();
    }

    private void Tour_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || TourLayer.Visibility != Visibility.Visible || _capturingKey) return;
        if (e.Key == Key.Escape) { FinishTour(skipped: true); e.Handled = true; }
    }

    private void TourUpload_Click(object sender, RoutedEventArgs e)
    {
        string all = string.Join(";", MediaBg.ImageExts.Concat(MediaBg.VideoExts).Select(x => "*" + x));
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose your own background picture or video",
            Filter = $"Pictures and videos|{all}|Pictures|{string.Join(";", MediaBg.ImageExts.Select(x => "*" + x))}" +
                     $"|Videos|{string.Join(";", MediaBg.VideoExts.Select(x => "*" + x))}",
        };
        if (dlg.ShowDialog(this) != true) return;
        UseOwnBackground(dlg.FileName);
    }

    /// <summary>Your own picture or video behind the whole menu, with the sidebar matching it.</summary>
    private void UseOwnBackground(string file)
    {
        var m = _mediaMain;
        m.Blend = MainBlendDefault; m.Darken = 0; m.Blur = 0; m.Mono = false; m.Tint = false; m.Vignette = false; m.Paused = false;
        UseMediaFile(false, file, copy: !NoSave);
        if (!_mediaMain.HasMedia || _mediaMain.Path.Length == 0) return;
        var s = _mediaSide;
        s.Blend = MirrorBlend; s.Blur = MirrorBlur; s.Darken = 0; s.Mono = false; s.Tint = false; s.Vignette = false;
        UseMirror(log: false);
        MarkLatteTile(null);
        TourBgHint.Text = $"Using your own: {_mediaMain.OriginalName}";
        if (TourLayer.Visibility == Visibility.Visible && _tour[_tourStep].Kind == TourKind.Background) SetTourPreview();
    }

    private void TourNoBg_Click(object sender, RoutedEventArgs e)
    {
        ClearMediaSlot(side: false);
        ClearMediaSlot(side: true);
        TourBgHint.Text = "No background: the classic Latte look.";
        Log("INFO", "Background removed");
    }
}
