using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Latte;

// Only inspects public window/process metadata. No process handles, memory access,
// injection, input automation, or graphics hooks are used.
public sealed class OverlayHost : IDisposable
{
    readonly Application app;
    readonly MenuWindow menu;
    readonly DispatcherTimer timer;
    readonly Forms.NotifyIcon tray;
    readonly Forms.ToolStripMenuItem state;
    IntPtr target, overlay;
    bool requested=true, ready, hotkey;
    int lastPlacedX=int.MinValue, lastPlacedY=int.MinValue, lastPlacedW=int.MinValue, lastPlacedH=int.MinValue;
    DateTime lastGoodForeground=DateTime.MinValue;
    double loadingProgress;
    double desiredWidth=1280,desiredHeight=800,offsetX=double.NaN,offsetY=double.NaN;
    bool fitted;
    readonly bool diagnosticMode;
    readonly Latte.Modules.ControlSettings? diagnosticSnapshot;
    bool disposed;
    readonly string placementFile=Path.Combine(AppContext.BaseDirectory,"data","window.json");
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect rect);
    DateTime nextScan=DateTime.MinValue;

    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int hgt,uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h,int index,IntPtr value);

    public OverlayHost(Application app,bool diagnosticWindow=false)
    {
        this.app=app;menu=new MenuWindow();
        diagnosticMode=diagnosticWindow;
        bool inspectable=diagnosticWindow||Array.IndexOf(Environment.GetCommandLineArgs(),"--diagnostics")>=0;
        if(diagnosticWindow)diagnosticSnapshot=menu.CurrentSettings;
        if(inspectable){menu.ShowInTaskbar=true;menu.ShowActivated=true;}
        try{if(File.Exists(placementFile)){var a=JsonSerializer.Deserialize<double[]>(File.ReadAllText(placementFile));if(a?.Length==4){desiredWidth=Math.Clamp(a[0],1000,2400);desiredHeight=Math.Clamp(a[1],640,1600);offsetX=a[2];offsetY=a[3];}}}catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){}
        overlay=new WindowInteropHelper(menu).EnsureHandle();
        // Tool window: no taskbar button or Alt+Tab tile; no visible startup window.
        var ex=GetWindowLongPtr(overlay,-20).ToInt64();SetWindowLongPtr(overlay,-20,new IntPtr(inspectable?(ex|0x40000)&~0x80:(ex|0x80)&~0x40000));
        HwndSource.FromHwnd(overlay)?.AddHook(Message);
        // Dropped the hardcoded Delete global hotkey. MenuWindow.Latte.InitMenuKey owns the menu toggle now via
        // GetAsyncKeyState polling, so the key is whatever the user picked in Settings (default Alt). Keeping the
        // Delete registration meant Delete AND the user's chosen key both toggled, which was the bug report.
        hotkey=false;
        var context=new Forms.ContextMenuStrip();state=new Forms.ToolStripMenuItem("Waiting for Roblox Player") {Enabled=false};context.Items.Add(state);
        context.Items.Add("Show / hide menu",null,(_,_)=>Toggle());
        context.Items.Add("Exit Latte",null,(_,_)=>app.Shutdown());
        tray=new Forms.NotifyIcon {Text="Latte · waiting for Roblox",Icon=new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/Latte;component/Latte.ico")).Stream),ContextMenuStrip=context,Visible=true};
        tray.DoubleClick+=(_,_)=>Toggle();
        menu.PlacementChanged+=RememberPlacement;
        menu.FitRequested+=()=>{fitted=!fitted;offsetX=offsetY=double.NaN;Tick();};
        menu.CloseRequested+=()=>app.Shutdown();menu.HideRequested+=()=>{requested=false;HideAndRefocus();};
        // ShowRequested is raised by MenuWindow.Latte.ToggleMenu's Show branch. Without this, OverlayHost.Tick line
        // 167 (!menu.IsVisible -> menu.Show()) was the ONLY path that ever made the menu visible again, and it was
        // gated on requested=true. The menu toggle hid via Hide() which left requested=true, so the next Tick re-
        // showed it - the "Alt just flickers" symptom. Now Show toggles requested=true explicitly.
        menu.ShowRequested+=()=>{requested=true;};
        timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(120)};timer.Tick+=(_,_)=>Tick();timer.Start();
        app.Exit+=(_,_)=>Dispose();Tick();
        if(diagnosticWindow){menu.Show();menu.Activate();}
        if(!diagnosticWindow)app.Dispatcher.BeginInvoke(new Action(()=>
        {
            if(target==IntPtr.Zero)new LaunchNotice("Roblox is not open","Latte is waiting in your system tray. Open Roblox Player to continue.").Show();
            else menu.AddLog("Roblox Player is ready · the menu key shows/hides the menu (change it in Settings)");
        }));
    }
    IntPtr Message(IntPtr h,int message,IntPtr w,IntPtr l,ref bool handled){if(message==0x0312&&w.ToInt32()==71){Toggle();handled=true;}return IntPtr.Zero;}
    void Toggle(){requested=!requested;if(!requested)HideAndRefocus();Tick();}
    void HideAndRefocus(){bool owned=GetForegroundWindow()==overlay;menu.Hide();if(owned&&target!=IntPtr.Zero&&IsWindow(target))SetForegroundWindow(target);}
    static IntPtr FindRoblox()
    {
        foreach(var name in new[]{"RobloxPlayerBeta","RobloxPlayer"})
            foreach(var process in Process.GetProcessesByName(name))
                using(process)
                    try {var window=process.MainWindowHandle;if(window!=IntPtr.Zero&&IsWindowVisible(window))return window;}
                    catch(InvalidOperationException) { }
        return IntPtr.Zero;
    }
    // Transient foreground changes (Alt key, Alt-tab, the system menu briefly stealing focus) used to yank the menu
    // off-screen. foregroundIsTransient lets the caller keep the menu up through those frames; the menu only hides
    // when the user is clearly working in another real app.
    public static bool ShouldShow(bool detected,bool minimized,bool foregroundIsGame,bool foregroundIsOverlay,bool userRequested,bool foregroundIsTransient=false)
        =>detected&&!minimized&&(foregroundIsGame||foregroundIsOverlay||foregroundIsTransient)&&userRequested;
    void RememberPlacement()
    {
        if(target==IntPtr.Zero||!GetWindowRect(overlay,out var bounds))return;
        var origin=new Point();if(!ClientToScreen(target,ref origin))return;double dpi=GetDpiForWindow(target)/96.0;
        desiredWidth=(bounds.Right-bounds.Left)/dpi;desiredHeight=(bounds.Bottom-bounds.Top)/dpi;
        offsetX=(bounds.Left-origin.X)/dpi;offsetY=(bounds.Top-origin.Y)/dpi;fitted=false;
        try{Directory.CreateDirectory(Path.GetDirectoryName(placementFile)!);File.WriteAllText(placementFile,JsonSerializer.Serialize(new[]{desiredWidth,desiredHeight,offsetX,offsetY}));}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    void Tick()
    {
        if(menu.IsManipulating)return;
        if(target!=IntPtr.Zero&&!IsWindow(target))
        {
            target=IntPtr.Zero;ready=false;loadingProgress=0;requested=true;menu.Hide();menu.FinishLoading();menu.AddLog("Roblox closed · waiting for next session");
        }
        if(target==IntPtr.Zero&&DateTime.UtcNow>=nextScan)
        {
            nextScan=DateTime.UtcNow.AddSeconds(1);target=FindRoblox();
            if(target!=IntPtr.Zero){requested=true;menu.AddLog("Roblox Player window detected");menu.SetStatus("v"+System.Reflection.Assembly.GetEntryAssembly()!.GetName().Version!.ToString(3)+" · live Player adapter");}
        }
        if(target==IntPtr.Zero){menu.SetOverlayViewport(default);state.Text="Waiting for Roblox Player";tray.Text="Latte · waiting for Roblox";menu.Hide();return;}
        var foreground=GetForegroundWindow();
        // HUD visibility follows game focus independently of the menu's Delete toggle.
        if(!IsIconic(target)&&(foreground==target||foreground==overlay)&&GetClientRect(target,out var hudRect))
        {
            var hudOrigin=new Point();
            if(ClientToScreen(target,ref hudOrigin)&&hudRect.Right>200&&hudRect.Bottom>150)
                menu.SetOverlayViewport(new(hudOrigin.X,hudOrigin.Y,hudRect.Right,hudRect.Bottom,true));
            else menu.SetOverlayViewport(default);
        }
        else menu.SetOverlayViewport(default);
        if(Environment.GetCommandLineArgs().Length>1&&Array.IndexOf(Environment.GetCommandLineArgs(),"--diagnostics")>=0)
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"overlay-diagnostics.txt"),$"target={target} foreground={foreground} overlay={overlay} requested={requested} minimized={IsIconic(target)}\n");
        // Transient foreground tolerance: if Roblox was in front recently (<700ms), treat the current non-game non-
        // overlay foreground as transient (Alt menu, Alt-tab in flight, the system briefly pulling focus). That gives
        // the menu a grace window instead of hiding on every Alt tap.
        if(foreground==target||foreground==overlay)lastGoodForeground=DateTime.UtcNow;
        bool transient=foreground==IntPtr.Zero||(DateTime.UtcNow-lastGoodForeground).TotalMilliseconds<700;
        if(!diagnosticMode&&!ShouldShow(true,IsIconic(target),foreground==target,foreground==overlay,requested,transient)) {menu.Hide();state.Text=requested?"Roblox detected · menu waiting for focus":"Roblox detected · menu hidden";return;}
        if(!GetClientRect(target,out var rect))return;
        var p=new Point();if(!ClientToScreen(target,ref p))return;
        int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;if(width<200||height<150){menu.Hide();return;}
        double dpi=GetDpiForWindow(target)/96.0;
        // Detect a user drag / resize since the last Tick: compare the live window rect to the coordinates we wrote
        // then adopt the user's position + size as the new desired placement so SetWindowPos stops snapping it back.
        if(GetWindowRect(overlay,out var curRect)&&lastPlacedX!=int.MinValue)
        {
            int cx=curRect.Left,cy=curRect.Top,cw=curRect.Right-curRect.Left,ch=curRect.Bottom-curRect.Top;
            if(Math.Abs(cx-lastPlacedX)>2||Math.Abs(cy-lastPlacedY)>2||Math.Abs(cw-lastPlacedW)>2||Math.Abs(ch-lastPlacedH)>2)
            {
                desiredWidth=cw/dpi;desiredHeight=ch/dpi;
                offsetX=(cx-p.X)/dpi;offsetY=(cy-p.Y)/dpi;fitted=false;
                try{Directory.CreateDirectory(Path.GetDirectoryName(placementFile)!);File.WriteAllText(placementFile,JsonSerializer.Serialize(new[]{desiredWidth,desiredHeight,offsetX,offsetY}));}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            }
        }
        int menuWidth=Math.Min(width-16,(int)Math.Round((fitted?width/dpi-16:desiredWidth)*dpi));
        int menuHeight=Math.Min(height-16,(int)Math.Round((fitted?height/dpi-16:desiredHeight)*dpi));
        int dx=double.IsNaN(offsetX)?(width-menuWidth)/2:(int)Math.Round(offsetX*dpi);
        int dy=double.IsNaN(offsetY)?(height-menuHeight)/2:(int)Math.Round(offsetY*dpi);
        p.X+=Math.Clamp(dx,0,Math.Max(0,width-menuWidth));p.Y+=Math.Clamp(dy,0,Math.Max(0,height-menuHeight));
        width=menuWidth;height=menuHeight;
        // Coordinates from user32 are physical pixels. SetWindowPos avoids WPF DPI
        // conversion errors on mixed-DPI monitors and follows move/resize each tick.
        SetWindowPos(overlay,new IntPtr(-1),p.X,p.Y,width,height,0x0010);
        lastPlacedX=p.X;lastPlacedY=p.Y;lastPlacedW=width;lastPlacedH=height;
        if(!menu.IsVisible)menu.Show();
        SetWindowPos(overlay,new IntPtr(-1),p.X,p.Y,width,height,0x0010);
        if(!ready){loadingProgress=Math.Min(1,loadingProgress+.08);menu.ShowLoading(loadingProgress);if(loadingProgress>=1){ready=true;menu.FinishLoading();menu.AddLog("Overlay ready · menu key toggles the menu");}}
        state.Text="Roblox detected · overlay visible";tray.Text="Latte · Roblox overlay";
    }
    public static void TestPolicy()
    {
        for(int bits=0;bits<32;bits++)
        {
            bool found=(bits&1)!=0,minimized=(bits&2)!=0,game=(bits&4)!=0,self=(bits&8)!=0,request=(bits&16)!=0;
            bool actual=ShouldShow(found,minimized,game,self,request);
            if(actual&&(!found||minimized||!request||(!game&&!self)))throw new Exception("Overlay visibility policy failed");
        }
        if(!ShouldShow(true,false,true,false,true)||!ShouldShow(true,false,false,true,true))throw new Exception("Overlay foreground policy failed");
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"smoke-test.txt"),"PASS: all 32 overlay visibility combinations. Live Roblox verification requires the Player to be running.\n");
    }
    public void Dispose(){if(disposed)return;disposed=true;timer.Stop();if(hotkey)UnregisterHotKey(overlay,71);tray.Visible=false;tray.Dispose();if(diagnosticSnapshot!=null)menu.RestoreDiagnosticPreferences(diagnosticSnapshot);menu.Close();}
}
