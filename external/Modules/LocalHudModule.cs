using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Latte.Modules;

// Local desktop HUD only. Uses the game's public window rectangle, never game memory.
public sealed class LocalHudModule : IExternalModule, IOverlayModule
{
    public string Name => "Local HUD";
    Window? window;
    HudDrawing? drawing;
    DispatcherTimer? timer;
    ControlSettings? settings;
    IntPtr handle;
    bool visible;
    bool disposed;
    int frames;
    Action<string>? diagnostic;
    bool diagnosticRendered;
    int repaintPending;
    TimeSpan lastFrame;
    readonly Stopwatch elapsed = new();
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

    public void Initialize(ModuleContext context)
    {
        settings = context.InitialSettings;
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--diagnostics")>=0)diagnostic=context.Log;
        drawing = new HudDrawing(settings, context.Username);
        window = new Window { Title="Latte HUD", Content=drawing, WindowStyle=WindowStyle.None,
            AllowsTransparency=true, Background=Brushes.Transparent, ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false, ShowActivated=false, Topmost=true, IsHitTestVisible=false, Focusable=false };
        handle = new WindowInteropHelper(window).EnsureHandle();
        var style = GetWindowLongPtr(handle, -20).ToInt64();
        // Transparent hit testing, tool window, and no activation.
        SetWindowLongPtr(handle, -20, new IntPtr((style | 0x20 | 0x80 | 0x08000000) & ~0x40000));
        ApplyCapture();
        timer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        timer.Tick += RefreshFps;
        GameState.Changed+=OnGameFrame;
        context.Log("Crosshair, watermark, configured key list, and HUD FPS ready");
    }
    void OnGameFrame()
    {
        var target=drawing;if(target==null||disposed||target.Dispatcher.HasShutdownStarted)return;
        if(target.Dispatcher.CheckAccess()){target.InvalidateVisual();return;}
        if(Interlocked.Exchange(ref repaintPending,1)!=0)return;
        target.Dispatcher.BeginInvoke(new Action(()=>{Interlocked.Exchange(ref repaintPending,0);if(!disposed)target.InvalidateVisual();}),DispatcherPriority.Render);
    }

    public void ApplySettings(SettingsChange change)
    {
        settings = change.Settings;
        if (drawing != null) { drawing.Settings=settings; drawing.InvalidateVisual(); }
        if (change.ChangedKeys.Contains("ui.streamproof")) ApplyCapture();
    }

    void ApplyCapture()
    {
        if (handle != IntPtr.Zero && settings != null)
            SetWindowDisplayAffinity(handle, settings.Toggle("ui.streamproof") ? 0x11u : 0u);
    }

    public void SetViewport(OverlayViewport viewport)
    {
        if (disposed || window == null) return;
        bool show = viewport.Visible && viewport.Width > 0 && viewport.Height > 0;
        if (!show) { SetVisible(false); return; }
        SetWindowPos(handle, new IntPtr(-1), viewport.Left, viewport.Top, viewport.Width, viewport.Height, 0x0010);
        SetVisible(true);
        SetWindowPos(handle, new IntPtr(-1), viewport.Left, viewport.Top, viewport.Width, viewport.Height, 0x0010);
    }

    void SetVisible(bool value)
    {
        if (visible == value || window == null) return;
        visible = value;
        if (value)
        {
            frames=0; lastFrame=TimeSpan.Zero; elapsed.Restart();
            CompositionTarget.Rendering += CountFrame;
            timer!.Start(); window.Show(); drawing!.InvalidateVisual();
        }
        else
        {
            timer!.Stop(); CompositionTarget.Rendering -= CountFrame;
            elapsed.Stop(); window.Hide();
        }
    }

    void CountFrame(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs render && render.RenderingTime != lastFrame)
        { lastFrame=render.RenderingTime; frames++; }
    }
    void RefreshFps(object? sender, EventArgs e)
    {
        if (drawing == null) return;
        drawing.Fps = elapsed.Elapsed.TotalSeconds > 0 ? frames / elapsed.Elapsed.TotalSeconds : 0;
        frames=0; elapsed.Restart(); drawing.InvalidateVisual();
        if(diagnostic!=null&&!diagnosticRendered&&drawing.ActualWidth>0&&drawing.ActualHeight>0)
        {
            diagnosticRendered=true;
            diagnostic($"Visible={window!.IsVisible}, bounds={window.Left:0},{window.Top:0} {drawing.ActualWidth:0}x{drawing.ActualHeight:0}, crosshair={settings!.Toggle("misc.cross")}, watermark={settings.Toggle("misc.watermark")}");
            var bitmap=new RenderTargetBitmap((int)drawing.ActualWidth,(int)drawing.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(drawing);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(Path.Combine(AppContext.BaseDirectory,"hud-live-render.png"));encoder.Save(file);
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        SetVisible(false); disposed=true;
        if (timer != null) { timer.Stop(); timer.Tick -= RefreshFps; }
        CompositionTarget.Rendering -= CountFrame;
        GameState.Changed-=OnGameFrame;
        window?.Close(); window=null; drawing=null; handle=IntPtr.Zero;
    }

    internal static async Task SmokeTest()
    {
        var input=new System.Collections.Generic.Dictionary<string,string> { ["misc.fps"]="True", ["misc.keys"]="True", ["misc.cross"]="True", ["misc.watermark"]="True" };
        using var hud=new LocalHudModule();
        hud.Initialize(new(new(input),"TestAccount",CancellationToken.None,_=>{}));
        hud.SetViewport(new(20,20,960,540,true));
        await Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        hud.window!.UpdateLayout();
        if(!hud.window.IsVisible)throw new Exception("HUD failed to show");
        var style=GetWindowLongPtr(hud.handle,-20).ToInt64();
        if((style&0x080000a0)!=0x080000a0||(style&0x40000)!=0)throw new Exception("HUD input/activation policy failed");
        RenderTargetBitmap Render()
        {
            var bitmap=new RenderTargetBitmap((int)hud.drawing!.ActualWidth,(int)hud.drawing.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(hud.drawing);return bitmap;
        }
        byte Alpha(RenderTargetBitmap bitmap,int x,int y)
        {var pixel=new byte[4];bitmap.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);return pixel[3];}
        var on=Render();int cx=on.PixelWidth/2,cy=on.PixelHeight/2;
        if(Alpha(on,cx-5,cy)==0)throw new Exception("HUD crosshair missing");
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(on));
        using(var file=File.Create(Path.Combine(AppContext.BaseDirectory,"hud-preview.png")))encoder.Save(file);
        foreach(var key in new[]{"misc.cross","misc.watermark","misc.fps","misc.keys"})input[key]="False";
        hud.ApplySettings(new(new(input),new[]{"misc.cross","misc.watermark","misc.fps","misc.keys"},"control"));
        hud.drawing!.UpdateLayout();hud.drawing.InvalidateVisual();
        await Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var off=Render();var bytes=new byte[off.PixelWidth*off.PixelHeight*4];off.CopyPixels(bytes,off.PixelWidth*4,0);
        for(int i=3;i<bytes.Length;i+=4)if(bytes[i]!=0)throw new Exception("Disabled HUD left visible drawing");
        hud.SetViewport(default);
        if(hud.window.IsVisible||hud.timer!.IsEnabled)throw new Exception("HUD did not hide and stop sampling");
        hud.SetViewport(new(20,20,960,540,true));
        if(!hud.window.IsVisible)throw new Exception("HUD failed to restore");
        hud.Dispose();
        if(hud.window!=null)throw new Exception("HUD cleanup failed");
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"smoke-test.txt"),"PASS: native HUD visibility/restore, click-through/no-activate styles, rendered crosshair, all HUD switches clear drawing, sampling cleanup.\n");
    }
}

sealed class HudDrawing : FrameworkElement
{
    public ControlSettings Settings;
    public double Fps;
    readonly string username;
    static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 198, 119));
    static readonly Brush Espresso = new SolidColorBrush(Color.FromArgb(235, 30, 19, 12));
    static readonly Brush Outline = new SolidColorBrush(Color.FromRgb(143, 90, 43));
    public HudDrawing(ControlSettings settings, string username) { Settings=settings; this.username=username; IsHitTestVisible=false; }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(GameState.Paused){double pauseY=16;Box(dc,"Latte paused · "+Settings.Text("misc.key")+" resumes",16,ref pauseY);return;}
        if(GameState.Frame!=null&&Settings.Toggle("aim.enabled")&&Settings.Toggle("aim.circle"))
        {
            var scale=VisualTreeHelper.GetDpi(this);
            dc.DrawEllipse(null,new Pen(Gold,1),new Point(ActualWidth/2,ActualHeight/2),Settings.Number("aim.fov")/scale.DpiScaleX,Settings.Number("aim.fov")/scale.DpiScaleY);
        }
        EspDrawing.Draw(dc,Settings,GameState.Frame,ActualWidth,ActualHeight,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (Settings.Toggle("misc.cross"))
        {
            var center=new Point(ActualWidth/2,ActualHeight/2);
            var size=Settings.Number("misc.size");
            var outline=new Pen(Brushes.Black,4); var pen=new Pen(Gold,2);
            foreach (var stroke in new[]{outline,pen})
            {
                dc.DrawLine(stroke,new Point(center.X-size,center.Y),new Point(center.X-2,center.Y));
                dc.DrawLine(stroke,new Point(center.X+2,center.Y),new Point(center.X+size,center.Y));
                dc.DrawLine(stroke,new Point(center.X,center.Y-size),new Point(center.X,center.Y-2));
                dc.DrawLine(stroke,new Point(center.X,center.Y+2),new Point(center.X,center.Y+size));
            }
        }
        double y=16;
        if (Settings.Toggle("misc.watermark")) Box(dc,"Latte  ·  "+username+"  ·  DEL menu",16,ref y);
        if (Settings.Toggle("misc.fps")) Box(dc,$"HUD render: {Fps:0} FPS",16,ref y);
        if (Settings.Toggle("misc.keys"))
        {
            double rightY=16;
            string text="CONFIGURED KEYS\nMenu   Delete\nAim   "+Settings.Text("aim.key")+
                "\nAim toggle   "+Settings.Text("aim.toggle")+"\nTrigger   "+Settings.Text("trigger.key")+
                "\nFlight   "+Settings.Text("move.fly")+"\nJump   "+Settings.Text("move.jump")+
                "\nClick TP   "+Settings.Text("move.tp")+"\nFree camera   "+Settings.Text("world.free")+
                "\nCamera move   IJKL / UO\nCamera look   RMB / arrows"+
                "\nPause / resume   "+Settings.Text("misc.key")+"\nMovement: pinned client / all places";
            Box(dc,text,Math.Max(16,ActualWidth-285),ref rightY);
        }
    }
    void Box(DrawingContext dc,string text,double x,ref double y)
    {
        var formatted=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),13,Gold,VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth=250 };
        var bounds=new Rect(x,y,formatted.Width+24,formatted.Height+18);
        dc.DrawRoundedRectangle(Espresso,new Pen(Outline,1),bounds,8,8);
        dc.DrawText(formatted,new Point(x+12,y+9)); y+=bounds.Height+8;
    }
}

