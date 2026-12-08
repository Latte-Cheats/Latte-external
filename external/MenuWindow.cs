using System;
using Latte.Modules;

using System.Collections.Generic;

using System.Globalization;

using System.IO;

using System.Linq;

using System.Text.Json;

using System.Threading.Tasks;

using System.Windows;

using System.Windows.Automation;

using System.Windows.Controls;

using System.Windows.Controls.Primitives;

using System.Windows.Input;

using System.Windows.Media;

using System.Windows.Media.Effects;

using System.Windows.Media.Imaging;

using System.Windows.Shapes;

using System.Windows.Threading;



namespace Latte;



public sealed class MenuWindow : Window

{

    public event Action? CloseRequested;

    public event Action? HideRequested;

    readonly Canvas root = new() { Width = 1670, Height = 940 };

    readonly Grid content = new();
    readonly ScrollViewer scroller = new();
    readonly ScrollViewer logScroll = new();
    readonly Dictionary<UIElement,(int Column,int Row,int ColumnSpan,int RowSpan)> cardPlacements=new();
    bool? narrowLayout;

    readonly Dictionary<string, Button> navigation = new();

    readonly TextBlock heading = Label("Dashboard", 32, true), subtitle = Label("Configure modules, monitor status, and manage your setup.", 17);

    readonly TextBlock log = Label("", 14), status = Label("UI preview", 14);

    readonly Grid layer = new();

    Border? loading;

    public bool IsManipulating { get; private set; }

    public event Action? PlacementChanged;

    public event Action? FitRequested;

    CharacterPreview? characterPreview;

    CheckBox? streamProofToggle;

    TextBlock? captureStatus;

    bool updatingCapture;

    Ellipse? statusDot;
    TextBlock? statusLabel, statusTimer;
    readonly DateTime sessionStart = DateTime.UtcNow;
    DispatcherTimer? statusPillTimer;

    [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]

    static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);

    [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]

    static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);

    Dictionary<string, string> values = ControlCatalog.Normalize(new Dictionary<string, string>());

    ModuleHost? modules;

    public ControlSettings CurrentSettings => new(values);

    public event Action<SettingsChange>? SettingsChanged;
    internal void RestoreDiagnosticPreferences(ControlSettings snapshot){values=ControlCatalog.Normalize(snapshot.Values);Save("preferences.json");}

    public void SetOverlayViewport(OverlayViewport viewport) => modules?.SetViewport(viewport);

    string page = "Dashboard";

    readonly string folder = System.IO.Path.Combine(AppContext.BaseDirectory, "data");
    GameProfiles? gameProfiles;
    GameContextMonitor? gameContext;
    Dictionary<string,string> lastPreferences=new();
    ulong activePlace;Dictionary<string,string>? carriedRage;
    bool profileClosed;

    public static Brush Color(string s) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));

    static readonly Brush Cream = Color("#FFE5AE"), White = Color("#FFF8F0");

    public MenuWindow()

    {

        Title = "Latte External"; ShowInTaskbar = false; ShowActivated = false;

        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize; AllowsTransparency = true;

        MinWidth=1000;MinHeight=640;

        Background = Brushes.Transparent; Topmost = true; FontFamily = new FontFamily("Segoe UI"); Foreground = White;

        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/Latte;component/Theme.xaml", UriKind.Relative)));

        Load("preferences.json");
        lastPreferences=new(values);
        values=ControlCatalog.AllOff(values); // Wait for the correct game's profile.
        gameProfiles=new GameProfiles(System.IO.Path.Combine(folder,"games"));

        UseLayoutRounding=true;SnapsToDevicePixels=true;

        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);

        TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);

        Content=layer;

        BuildShell(); ShowPage("Dashboard");
        scroller.SizeChanged+=(_,_)=>ApplyContentLayout();

        SourceInitialized+=(_,_)=>UpdateCapturePreference(On("ui.streamproof"),false);

        modules = new ModuleHost(ModuleRegistration.Create(), CurrentSettings, LicenseGate.Username, AddLog);

        SettingsChanged += modules.Apply;
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--smoke-test")<0&&Array.IndexOf(Environment.GetCommandLineArgs(),"--preview")<0)
            gameContext=new GameContextMonitor(place=>
            {
                try{if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{if(!profileClosed)SwitchGame(place);}));}catch(InvalidOperationException){}
            });

        Closed += (_, _) => { gameContext?.Dispose();SettingsChanged -= modules.Apply; modules.Dispose(); };

        Closing += (_, _) => {profileClosed=true;Save("preferences.json");};

        AddLog("Latte External • interface ready"); AddLog("Feature status appears in this log");

    }

    Brush Surface => (Brush)FindResource("Surface");

    Brush Copper => (Brush)FindResource("Copper");

    public static TextBlock Label(string text, double size = 16, bool bold = false) => new() { Text = text, FontSize = size, Foreground = White, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };

    static void Put(Canvas parent, UIElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); parent.Children.Add(item); }

    Button Button(string label, Action action) { var b = new Button { Content = label }; b.Click += (_, _) => action(); return b; }

    Image Crop(int x, int y, int width, int height, double outputW, double outputH)

    {

        var source = new BitmapImage(new Uri("pack://application:,,,/Latte;component/reference/theme.png"));

        return new Image { Source = new CroppedBitmap(source, new Int32Rect(x,y,width,height)), Width = outputW, Height = outputH, Stretch = Stretch.Fill };

    }

    void Ribbon(Canvas target, double x, double y, double w, double h)

    {

        var shape = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 0,95 C 75,80 130,0 210,15 C 260,25 300,0 350,-40 L 350,5 C 280,65 260,65 210,50 C 125,20 75,120 0,145 Z"), Fill = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#160F0A"), (Color)ColorConverter.ConvertFromString("#AB6031"), 90), Stroke = Color("#B77946"), StrokeThickness = .7, Stretch = Stretch.Fill, Width = w, Height = h, IsHitTestVisible = false };

        Put(target, shape, x, y);

    }

    void BuildShell()

    {

        var shell=new Grid {Margin=new Thickness(1)};shell.RowDefinitions.Add(new RowDefinition{Height=new GridLength(52)});shell.RowDefinitions.Add(new RowDefinition());

        var border=new Border{Background=Color("#0F0C09"),BorderBrush=Color("#4A3220"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Child=shell};layer.Children.Add(border);

        var header=new Grid{Background=Color("#120E0A")};header.ColumnDefinitions.Add(new ColumnDefinition());header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});

        header.MouseLeftButtonDown+=(_,e)=>{if(e.OriginalSource is DependencyObject d){for(var current=d;current!=null;current=VisualTreeHelper.GetParent(current))if(current is Button)return;}IsManipulating=true;try{DragMove();}finally{IsManipulating=false;PlacementChanged?.Invoke();}};

        Icon=BitmapFrame.Create(new Uri("pack://application:,,,/Latte;component/BrandIcon.png"));var brand=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(16,5,0,5)};brand.Children.Add(new Image{Source=new BitmapImage(new Uri("pack://application:,,,/Latte;component/BrandIcon.png")),Width=38,Height=38});brand.Children.Add(new Image{Source=new CroppedBitmap(new BitmapImage(new Uri("pack://application:,,,/Latte;component/ExternalWordmark.png")),new Int32Rect(43,99,2084,511)),Width=205,Height=40,Margin=new Thickness(10,0,0,0)});header.Children.Add(brand);

        var pill=new Border{Background=Color("#1A1310"),BorderBrush=Color("#4A3220"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),Padding=new Thickness(14,0,16,0),Height=30,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0),Effect=new DropShadowEffect{Color=(System.Windows.Media.Color)ColorConverter.ConvertFromString("#FF8C42"),BlurRadius=14,ShadowDepth=0,Opacity=.35}};
        var pillStack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        statusDot=new Ellipse{Width=9,Height=9,Fill=Color("#E24A3A"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0),Effect=new DropShadowEffect{Color=(System.Windows.Media.Color)ColorConverter.ConvertFromString("#E24A3A"),BlurRadius=8,ShadowDepth=0,Opacity=.7}};pillStack.Children.Add(statusDot);
        var pillHeading=Label("Status:",12);pillHeading.Foreground=(Brush)FindResource("Dim");pillHeading.VerticalAlignment=VerticalAlignment.Center;pillHeading.Margin=new Thickness(0,0,6,0);pillStack.Children.Add(pillHeading);
        statusLabel=Label("Idle",12,true);statusLabel.Foreground=Color("#E24A3A");statusLabel.VerticalAlignment=VerticalAlignment.Center;pillStack.Children.Add(statusLabel);
        var pillSep=Label(" | ",12);pillSep.Foreground=(Brush)FindResource("Dim");pillSep.VerticalAlignment=VerticalAlignment.Center;pillSep.Margin=new Thickness(10,0,10,0);pillStack.Children.Add(pillSep);
        statusTimer=Label("00:00:00",12);statusTimer.Foreground=Cream;statusTimer.FontFamily=new FontFamily("Consolas");statusTimer.VerticalAlignment=VerticalAlignment.Center;pillStack.Children.Add(statusTimer);
        pill.Child=pillStack;Grid.SetColumn(pill,1);header.Children.Add(pill);
        statusPillTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};statusPillTimer.Tick+=(_,_)=>RefreshStatusPill();statusPillTimer.Start();RefreshStatusPill();

        var windowButtons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)};

        foreach(var (symbol,tip,action) in new (string,string,Action)[]{("—","Minimize · Delete restores",()=>HideRequested?.Invoke()),("□","Fit / restore size",()=>FitRequested?.Invoke()),("×","Exit Latte",()=>CloseRequested?.Invoke())}){var button=Button(symbol,action);button.Width=36;button.Height=32;button.Padding=new Thickness(0);button.FontSize=20;button.BorderThickness=new Thickness(0);button.Background=Brushes.Transparent;button.ToolTip=tip;windowButtons.Children.Add(button);}Grid.SetColumn(windowButtons,2);header.Children.Add(windowButtons);shell.Children.Add(header);

        var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(154)});body.ColumnDefinitions.Add(new ColumnDefinition());body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(270)});Grid.SetRow(body,1);shell.Children.Add(body);

        var navGrid=new Grid{Background=Color("#130F0B")};var navStack=new StackPanel{Margin=new Thickness(10,18,10,0)};

        foreach(var name in new[]{"Dashboard","Aimbot","Visuals","Misc","Config","Console"}){var button=Button(name,()=>ShowPage(name));button.FontSize=14;button.Height=42;button.Margin=new Thickness(0,0,0,6);button.BorderThickness=new Thickness(1);button.HorizontalContentAlignment=HorizontalAlignment.Left;navigation[name]=button;navStack.Children.Add(button);}navGrid.Children.Add(navStack);var navBottom=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(12)};navBottom.Children.Add(Crop(3,671,221,191,128,110));navBottom.Children.Add(Label("Latte External",14,true));status.FontSize=10;status.Foreground=Cream;navGrid.Children.Add(navBottom);body.Children.Add(navGrid);

        var main=new Grid{Margin=new Thickness(16,18,12,14)};main.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});main.RowDefinitions.Add(new RowDefinition());var headingStack=new StackPanel{Margin=new Thickness(0,0,0,18)};heading.FontSize=25;subtitle.FontSize=12;subtitle.TextWrapping=TextWrapping.Wrap;subtitle.Margin=new Thickness(0,5,0,0);headingStack.Children.Add(heading);headingStack.Children.Add(subtitle);main.Children.Add(headingStack);

        content.ColumnDefinitions.Add(new ColumnDefinition());content.ColumnDefinitions.Add(new ColumnDefinition());for(int i=0;i<3;i++)content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});scroller.Content=content;scroller.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroller.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;Grid.SetRow(scroller,1);main.Children.Add(scroller);Grid.SetColumn(main,1);body.Children.Add(main);

        var right=new Grid{Margin=new Thickness(0,18,14,14)};right.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(180)});

        var profile=new Border{Background=Surface,BorderBrush=(Brush)FindResource("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(16,12,16,12),Margin=new Thickness(0,0,0,12)};profile.Child=Label(LicenseGate.Username+"  ·  v"+System.Reflection.Assembly.GetEntryAssembly()!.GetName().Version!.ToString(3),15,true);right.Children.Add(profile);

        characterPreview=new CharacterPreview(Get);characterPreview.Width=double.NaN;characterPreview.Height=double.NaN;characterPreview.MinHeight=230;

        var previewCard=new Grid{Margin=new Thickness(0,0,0,12)};previewCard.RowDefinitions.Add(new RowDefinition{Height=new GridLength(38)});previewCard.RowDefinitions.Add(new RowDefinition());previewCard.RowDefinitions.Add(new RowDefinition{Height=new GridLength(40)});previewCard.Children.Add(Label("Character Preview",18,true));Grid.SetRow(characterPreview,1);previewCard.Children.Add(characterPreview);

        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};foreach(var (symbol,tip,action) in new (string,string,Action)[]{("↻","Rotate",characterPreview.Rotate),("+","Zoom in",()=>characterPreview.Zoom(.9)),("−","Zoom out",()=>characterPreview.Zoom(1.1)),("⛶","Reset",characterPreview.Reset)}){var button=Button(symbol,action);button.ToolTip=tip;button.Width=48;button.Height=30;button.Padding=new Thickness(0);button.Margin=new Thickness(5,5,5,0);controls.Children.Add(button);}Grid.SetRow(controls,2);previewCard.Children.Add(controls);Grid.SetRow(previewCard,1);right.Children.Add(previewCard);

        var logGrid=new Grid();logGrid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(32)});logGrid.RowDefinitions.Add(new RowDefinition());var clear=Button("Clear",()=>log.Text="");clear.FontSize=11;clear.Height=26;clear.HorizontalAlignment=HorizontalAlignment.Right;logGrid.Children.Add(Label("Live Log",16,true));logGrid.Children.Add(clear);log.FontFamily=new FontFamily("Consolas");log.FontSize=11;log.VerticalAlignment=VerticalAlignment.Top;log.Foreground=Cream;log.TextWrapping=TextWrapping.Wrap;logScroll.Content=log;logScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;logScroll.Background=Color("#090807");logScroll.Padding=new Thickness(8);Grid.SetRow(logScroll,1);logGrid.Children.Add(logScroll);Grid.SetRow(logGrid,2);right.Children.Add(logGrid);Grid.SetColumn(right,2);body.Children.Add(right);

        // Resize handles are outside the content, including every edge and corner.

        foreach(var (h,v,hit,cursor) in new[]{(HorizontalAlignment.Left,VerticalAlignment.Stretch,10,Cursors.SizeWE),(HorizontalAlignment.Right,VerticalAlignment.Stretch,11,Cursors.SizeWE),(HorizontalAlignment.Stretch,VerticalAlignment.Top,12,Cursors.SizeNS),(HorizontalAlignment.Stretch,VerticalAlignment.Bottom,15,Cursors.SizeNS),(HorizontalAlignment.Left,VerticalAlignment.Top,13,Cursors.SizeNWSE),(HorizontalAlignment.Right,VerticalAlignment.Top,14,Cursors.SizeNESW),(HorizontalAlignment.Left,VerticalAlignment.Bottom,16,Cursors.SizeNESW),(HorizontalAlignment.Right,VerticalAlignment.Bottom,17,Cursors.SizeNWSE)}){var grip=new Border{Background=Brushes.Transparent,HorizontalAlignment=h,VerticalAlignment=v,Cursor=cursor,Width=h==HorizontalAlignment.Stretch?double.NaN:7,Height=v==VerticalAlignment.Stretch?double.NaN:7};grip.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;IsManipulating=true;try{ResizeNative(hit);}finally{IsManipulating=false;PlacementChanged?.Invoke();}};layer.Children.Add(grip);}

    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ReleaseCapture();

    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);

    void ResizeNative(int hit){ReleaseCapture();SendMessage(new System.Windows.Interop.WindowInteropHelper(this).Handle,0xA1,new IntPtr(hit),IntPtr.Zero);}

    Border Panel(double w,double h)=>new(){Background=Surface,CornerRadius=new CornerRadius(14),BorderBrush=(Brush)FindResource("Line"),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,16,16)};

    static readonly string[] RobloxProcessNames={"RobloxPlayerBeta","Roblox","Windows10Universal","RobloxPlayerLauncher","RobloxStudioBeta"};
    static DateTime nextProcessCheck=DateTime.MinValue;
    static bool cachedProcessUp;
    static bool RobloxRunning()
    {
        if(DateTime.UtcNow<nextProcessCheck)return cachedProcessUp;
        nextProcessCheck=DateTime.UtcNow.AddSeconds(2);
        foreach(var name in RobloxProcessNames)
            try{if(System.Diagnostics.Process.GetProcessesByName(name).Length>0){cachedProcessUp=true;return true;}}catch{}
        cachedProcessUp=false;return false;
    }

    void RefreshStatusPill()
    {
        if(statusDot==null||statusLabel==null||statusTimer==null)return;
        var elapsed=DateTime.UtcNow-sessionStart;
        statusTimer.Text=$"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        bool liveFrame=Latte.Modules.GameState.Frame!=null;
        bool attached=Latte.Modules.GameState.Attached;
        bool processUp=Latte.Modules.GameState.ProcessPresent||RobloxRunning();
        string hex; string label;
        if(liveFrame){hex="#4BD16A";label="Injected";}
        else if(attached){hex="#FFA868";label="Attached";}
        else if(processUp){hex="#FFA868";label="Build mismatch";}
        else{hex="#E24A3A";label="Roblox not running";}
        var color=(System.Windows.Media.Color)ColorConverter.ConvertFromString(hex);
        statusDot.Fill=new SolidColorBrush(color);
        statusDot.Effect=new DropShadowEffect{Color=color,BlurRadius=8,ShadowDepth=0,Opacity=.7};
        statusLabel.Text=label;
        statusLabel.Foreground=new SolidColorBrush(color);
    }

    string Get(string k,string fallback)=>values.TryGetValue(k,out var v)?v:fallback;

    bool On(string k,bool fallback=false)=>bool.TryParse(Get(k,fallback.ToString()),out var b)&&b;

    void Set(string k,string v)
    {
        if(!ControlCatalog.All.TryGetValue(k,out var definition))throw new ArgumentException("Unknown control: "+k);
        v=definition.Normalize(v);
        if(values.TryGetValue(k,out var previous)&&previous==v)return;
        values[k]=v;var changed=new List<string>{k};
        bool enableMovement=k.StartsWith("move.",StringComparison.Ordinal)&&k!="move.enabled"&&definition.Kind==ControlKind.Toggle&&v=="True"&&!On("move.enabled");
        if(enableMovement){values["move.enabled"]="True";changed.Add("move.enabled");}
        bool refresh=enableMovement;
        void Enable(string key){if(!On(key)){values[key]="True";changed.Add(key);refresh=true;}}
        if(k.StartsWith("esp.",StringComparison.Ordinal)&&definition.Kind==ControlKind.Toggle&&v=="True")
        {
            Enable("esp.enabled");
            if(k!="esp.items")Enable("esp.players");
            if(k=="esp.enabled"&&!On("esp.box")&&!On("esp.names")&&!On("esp.health")&&!On("esp.skeleton")&&!On("esp.distance"))
                foreach(var key in new[]{"esp.box","esp.names","esp.health"})Enable(key);
        }
        Save("preferences.json");characterPreview?.Refresh();
        SettingsChanged?.Invoke(new(CurrentSettings,changed.AsReadOnly(),"control",activePlace));
        if(refresh)ShowPage(page);
    }

    void ReplaceSettings(IReadOnlyDictionary<string,string> source,string reason)
    {
        var normalized=ControlCatalog.Normalize(source);
        var changed=normalized.Keys.Where(k=>!values.TryGetValue(k,out var previous)||previous!=normalized[k]).ToArray();
        values=normalized;
        if(changed.Length>0||reason=="game")SettingsChanged?.Invoke(new(CurrentSettings,Array.AsReadOnly(changed),reason,activePlace));
        characterPreview?.Refresh();
    }

    void Save(string name) { try {Directory.CreateDirectory(folder);if(name=="preferences.json"&&activePlace!=0)gameProfiles?.Save(activePlace,values);var persisted=name=="preferences.json"&&activePlace==0?lastPreferences:values;File.WriteAllText(System.IO.Path.Combine(folder,name),JsonSerializer.Serialize(persisted,new JsonSerializerOptions {WriteIndented=true}));}catch(Exception e)when(e is IOException or UnauthorizedAccessException){AddLog("Settings could not be saved");} }

    void SwitchGame(ulong place)
    {
        if(place==activePlace||gameProfiles==null)return;
        try
        {
            if(activePlace!=0){gameProfiles.Save(activePlace,values);carriedRage=new Dictionary<string,string>(values);}
            bool migrate=place!=0&&!gameProfiles.Any;
            var defaults=ControlCatalog.AllOff(lastPreferences);
            if(migrate)
            {
                defaults=ControlCatalog.Normalize(lastPreferences);
                if(ControlCatalog.All.Values.Any(d=>d.Kind==ControlKind.Toggle&&d.Key.StartsWith("move.")&&d.Key!="move.enabled"&&defaults[d.Key]=="True"))defaults["move.enabled"]="True";
                if(defaults["esp.enabled"]=="True"&&defaults["esp.players"]!="True"&&defaults["esp.items"]!="True")
                    foreach(var key in new[]{"esp.players","esp.box","esp.names","esp.health"})defaults[key]="True";
            }
            // A place with no saved profile starts all off, except that a running Rage setup carries over, so moving between a lobby and a
            // match place never silently switches rage off. Only the rage keys move; every other feature stays off.
            if(place!=0&&!gameProfiles.Exists(place)&&carriedRage!=null&&carriedRage.TryGetValue("rage.enabled",out var carriedOn)&&carriedOn=="True")
                foreach(var pair in carriedRage)if(pair.Key.StartsWith("rage.",StringComparison.Ordinal))defaults[pair.Key]=pair.Value;
            var restored=place==0?ControlCatalog.AllOff(lastPreferences):gameProfiles.Load(place,defaults);
            activePlace=place;ReplaceSettings(restored,"game");
            if(gameProfiles.LastLoadWarning!=null)AddLog(gameProfiles.LastLoadWarning);
            if(place!=0){gameProfiles.Save(place,values);Save("preferences.json");}
            UpdateCapturePreference(On("ui.streamproof"),false);ShowPage(page);
            AddLog(place==0?"Waiting for a game profile":"Restored saved settings for PlaceId "+place+" · F toggles armed flight");
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){activePlace=place;ReplaceSettings(ControlCatalog.AllOff(lastPreferences),"game");AddLog("Game profile unavailable; features paused: "+e.Message);}
    }

    void Load(string name) {try {var path=System.IO.Path.Combine(folder,name);if(File.Exists(path)){ReplaceSettings(JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))??new(),"profile");if(activePlace!=0&&name!="preferences.json")Save("preferences.json");}}catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){AddLog("Using default preferences");} }

    void ApplyAllOffStartup()
    {
        var marker=System.IO.Path.Combine(folder,"all-off-defaults-v2.flag");
        values=ControlCatalog.AllOff(values);
        try
        {
            Directory.CreateDirectory(folder);
            var path=System.IO.Path.Combine(folder,"preferences.json");
            var backup=System.IO.Path.Combine(folder,"preferences.before-all-off-v2.json");
            if(File.Exists(path)&&!File.Exists(backup))File.Copy(path,backup);
            File.WriteAllText(path,JsonSerializer.Serialize(values,new JsonSerializerOptions{WriteIndented=true}));
            File.WriteAllText(marker,"All toggles start off on every launch. Sliders and bindings are preserved; named profiles can be loaded explicitly.");
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){AddLog("Toggles reset to off; preferences could not be persisted");}
    }

    void ApplyContentLayout(bool force=false)
    {
        if(cardPlacements.Count==0)return;
        bool narrow=scroller.ActualWidth>0?scroller.ActualWidth<700:ActualWidth<1280;
        if(!force&&narrowLayout==narrow)return;
        narrowLayout=narrow;content.ColumnDefinitions.Clear();content.RowDefinitions.Clear();
        for(int i=0;i<(narrow?1:2);i++)content.ColumnDefinitions.Add(new ColumnDefinition());
        int rows=narrow?cardPlacements.Count:Math.Max(3,cardPlacements.Values.Max(p=>p.Row+p.RowSpan));
        for(int i=0;i<rows;i++)content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        int row=0;
        foreach(var (element,placement) in cardPlacements)
        {
            Grid.SetColumn(element,narrow?0:placement.Column);Grid.SetRow(element,narrow?row++:placement.Row);
            Grid.SetColumnSpan(element,narrow?1:placement.ColumnSpan);Grid.SetRowSpan(element,narrow?1:placement.RowSpan);
        }
    }

    public void AddLog(string message) {
        var line=$"[{DateTime.Now:HH:mm:ss}] {message}\n";
        var lines=(log.Text+line).Split('\n');log.Text=string.Join("\n",lines.TakeLast(16));
        logScroll.ScrollToEnd();
        try
        {
            Directory.CreateDirectory(folder);var path=System.IO.Path.Combine(folder,"runtime.log");
            var history=File.Exists(path)?File.ReadAllLines(path):Array.Empty<string>();
            File.WriteAllLines(path,history.Append(line.TrimEnd()).TakeLast(200));
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--diagnostics")>=0)
            try{File.AppendAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"module-diagnostics.txt"),line);}catch(IOException){}catch(UnauthorizedAccessException){}
    }

    public void SetStatus(string value)=>status.Text=value;

    StackPanel Card(string title,string caption,double x,double y,double w,double h,string? key=null)

    {

        var panel=Panel(w,h);var s=new StackPanel {Margin=new Thickness(20,18,20,20)};panel.Child=s;

        var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});var t=Label(title,16,true);row.Children.Add(t);

        if(key!=null){var on=new ToggleButton {IsChecked=On(key,true)};AutomationProperties.SetName(on,title+" enabled");on.Checked+=(_,_)=>Set(key,"True");on.Unchecked+=(_,_)=>Set(key,"False");Grid.SetColumn(on,1);row.Children.Add(on);}

        s.Children.Add(row);if(caption!="")s.Children.Add(new TextBlock {Text=caption,FontSize=12,Foreground=(Brush)FindResource("Dim"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,10)});Grid.SetColumn(panel,x>0?1:0);Grid.SetRow(panel,y>=700?3:y>=498?2:y>=280?1:0);if(w>700)Grid.SetColumnSpan(panel,2);if(key=="esp.enabled"&&h>400)Grid.SetRowSpan(panel,2);content.Children.Add(panel);return s;

    }

    void Row(StackPanel card,string title,UIElement control,double labelWidth=105)

    {

        var g=new Grid {Margin=new Thickness(0,12,0,0)};g.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(labelWidth)});g.ColumnDefinitions.Add(new ColumnDefinition());var label=Label(title,13);label.Foreground=(Brush)FindResource("Muted");g.Children.Add(label);Grid.SetColumn(control,1);g.Children.Add(control);card.Children.Add(g);

    }

    void Select(StackPanel card,string label,string key,params string[] options)

    {

        var combo=new ComboBox {ItemsSource=options,SelectedItem=Get(key,options[0]),Height=28};if(combo.SelectedIndex<0)combo.SelectedIndex=0;AutomationProperties.SetName(combo,label);combo.SelectionChanged+=(_,_)=>Set(key,combo.SelectedItem?.ToString()??options[0]);Row(card,label,combo);

    }

    void Range(StackPanel card,string label,string key,double min,double max,double fallback,string unit="")

    {

        var n=double.TryParse(Get(key,fallback.ToString(CultureInfo.InvariantCulture)),NumberStyles.Float,CultureInfo.InvariantCulture,out var v)?Math.Clamp(v,min,max):fallback;

        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(76)});var read=Label(n.ToString("0.##",CultureInfo.InvariantCulture)+unit,12);read.HorizontalAlignment=HorizontalAlignment.Right;read.FontFamily=new FontFamily("Consolas");read.Foreground=(Brush)FindResource("Accent");Grid.SetColumn(read,1);grid.Children.Add(read);

        var slider=new Slider {Minimum=min,Maximum=max,Value=n,TickFrequency=(max-min)>10?1:.05,IsSnapToTickEnabled=true,Margin=new Thickness(0,0,8,0)};AutomationProperties.SetName(slider,label);slider.ValueChanged+=(_,e)=>{read.Text=e.NewValue.ToString("0.##",CultureInfo.InvariantCulture)+unit;Set(key,e.NewValue.ToString(CultureInfo.InvariantCulture));};grid.Children.Add(slider);Row(card,label,grid,105);

    }

    void Check(StackPanel card,string label,string key,bool fallback=false)

    {

        var check=new CheckBox {Content=label,IsChecked=On(key,fallback),Margin=new Thickness(0,10,0,0)};
        
        AutomationProperties.SetName(check,label);check.Checked+=(_,_)=>Set(key,"True");check.Unchecked+=(_,_)=>Set(key,"False");card.Children.Add(check);

    }

    void Bind(StackPanel card,string label,string key,string fallback,string? modeKey=null,string modeFallback="Hold")

    {

        var b=Button(Get(key,fallback),()=>{});b.ToolTip="Click, then press a key or mouse button · Esc cancels";b.HorizontalAlignment=HorizontalAlignment.Right;b.MinWidth=110;b.Height=32;b.FontSize=12;

        void Done(string? v){if(v!=null)Set(key,v);b.Tag=null;b.Content=Get(key,fallback);}

        b.Click+=(_,_)=>{b.Tag=true;b.Content="Press key…";b.Focus();};b.PreviewKeyDown+=(_,e)=>{if(b.Tag is not true)return;e.Handled=true;Done(e.Key==Key.Escape?null:(e.Key==Key.System?e.SystemKey:e.Key).ToString());};

        b.PreviewMouseDown+=(_,e)=>{if(b.Tag is not true)return;e.Handled=true;Done(e.ChangedButton.ToString());};b.LostKeyboardFocus+=(_,_)=>Done(null);if(modeKey==null){Row(card,label,b);return;}
        // Three-notch slider: Always active, Toggle with the key, or Hold (active only while the key is down).
        var modes=KeyActivation.Modes;int index=Math.Max(0,Array.IndexOf(modes,Get(modeKey,modeFallback)));
        var word=Label(modes[index],11);word.FontFamily=new FontFamily("Consolas");word.Foreground=(Brush)FindResource("Accent");word.Width=48;word.VerticalAlignment=VerticalAlignment.Center;word.Margin=new Thickness(2,0,8,0);
        var slider=new Slider {Minimum=0,Maximum=2,Value=index,TickFrequency=1,IsSnapToTickEnabled=true,Width=58,VerticalAlignment=VerticalAlignment.Center,ToolTip="Always active · Toggle with the key · Active only while the key is held"};
        AutomationProperties.SetName(slider,label+" mode");
        slider.ValueChanged+=(_,e)=>{int n=Math.Clamp((int)Math.Round(e.NewValue),0,2);word.Text=modes[n];Set(modeKey,modes[n]);};
        var line=new Grid();line.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});line.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});line.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(word,1);Grid.SetColumn(b,2);line.Children.Add(slider);line.Children.Add(word);line.Children.Add(b);Row(card,label,line);

    }

    void Aim(double x=0,double y=0,double h=268){var c=Card("⌖   Aim Assist","Mouse method turns the game's own camera; Camera writes it directly. Team, health, visibility and sticky filters also apply to Silent Aim. Visibility uses conservative part bounds and is skipped when the map scan is incomplete.",x,y,508,h,"aim.enabled");Select(c,"Method","aim.method","Mouse","Camera");Select(c,"Aim Type","aim.type","Smooth","Linear","Instant");Range(c,"FOV","aim.fov",10,250,120," px");Range(c,"Smoothing","aim.smooth",0,100,35," %");Select(c,"Target Bone","aim.bone","Head","Torso","Nearest");Bind(c,"Keybind","aim.key","Mouse 5","aim.key.mode","Hold");var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition());g.ColumnDefinitions.Add(new ColumnDefinition());var left=new StackPanel();var right=new StackPanel();Grid.SetColumn(right,1);Check(left,"Team Check","aim.team",true);Check(left,"Visible Check (parts)","aim.visible",true);Check(left,"Draw FOV","aim.circle",true);Check(right,"Health Check","aim.health",true);Check(right,"Sticky Target","aim.sticky");g.Children.Add(left);g.Children.Add(right);c.Children.Add(g);Range(c,"Min Health","aim.hp",1,100,10," %");Range(c,"Max Distance","aim.range",50,3000,800," studs");}

    void Silent(double x=524,double y=0){var c=Card("⌖   Silent Aim","Redirects the game's mouse position to the best target in FOV while you fire, so the bullet leaves toward the target without your camera or crosshair moving. Needs the cursor unlocked once (Esc menu) to calibrate. Whether a game registers the shot is unverified.",x,y,508,260,"silent.enabled");Range(c,"FOV","silent.fov",10,2000,180," px");Range(c,"Hit Chance","silent.chance",0,100,100," %");Select(c,"Target Bone","silent.bone","Head","Torso","Random");var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition());g.ColumnDefinitions.Add(new ColumnDefinition());var a=new StackPanel();var b=new StackPanel();Grid.SetColumn(b,1);Check(a,"Wall Check","silent.wall",true);Check(a,"Visible Check","silent.visible",true);Check(b,"Prediction","silent.predict");Check(b,"Auto Shot","silent.auto",true);g.Children.Add(a);g.Children.Add(b);c.Children.Add(g);Bind(c,"Auto-shot key","silent.key","Mouse 2","silent.key.mode","Hold");}

    void Magic(double x=524,double y=280){var c=Card("✦   Magic Bullet","Redirects projectile-weapon shots (RPG, launcher, crossbow, anything with a visible travelling shot) to the best target in FOV. Each tick walks Workspace for newly-spawned projectile parts that appear near the gun barrel, teleports them onto the target point and rewrites their velocity through it, so the physics step carries them through the target's hitbox. Hitscan weapons spawn no projectile and are not affected here (silent aim covers hitscan). Whether the server accepts the redirect depends on the weapon's authority model; unverified per-weapon.",x,y,508,236,"magic.enabled");Select(c,"Target Bone","magic.bone","Head","Torso");Range(c,"Max Distance","magic.range",50,3000,800," studs");Bind(c,"Keybind","magic.key","Mouse 2","magic.key.mode","Hold");Check(c,"Team Check","magic.team",true);}

    void Rage(double x=524,double y=280){var c=Card("☠   Rage Mode","Ragebot: no FOV limit. Mouse Lock turns your view onto the target with relative mouse input and clicks when the crosshair is on it (works on games that rebuild their camera every frame). Teleport Strike moves you onto your own look ray beside the target so the head sits on the crosshair, holds the button through the Shot Tail, then fires as soon as the camera has followed and returns to its safe spot: your spawn (where you stood when rage was armed, or after a respawn), or with Safety Teleport on, Safe Height studs straight above it (default 5000, out of reach), where you wait pinned between shots. Between shots the camera keeps turning toward the target, and when the HUD magazine reads 0 it waits at the safe spot and presses the Reload key (Auto Reload); Team Check (every aim tool) uses the game's Team or TeamColor and the TeammateLabel / AllyLabel the game attaches to a teammate; if one still slips through, look at them and press the Ignore Key (default Insert) to never target them this session (press again to undo; it refuses to ignore everybody) (server acceptance unverified). Camera Snap instead: each shot snaps the camera to the best target, holds it there, clicks, then hands the view back with your own turning kept. Replaces Aim Assist and Silent Aim while a shot window is open. Distance follows Aim Assist's Max Distance. Head is the crit point; Hit Scan tries it first and only falls back head, torso, lower torso, root when Wall Check blocks it. Fire Gate Clear Line only shoots with a verified open line to the target and a camera read-back on it (needs a complete scene scan; Terrain and exact meshes are invisible to it). Safety Teleport hides you above the start position while a target exists and returns you after; damage to you is decided by the server, so this is cover, not invincibility. Cursor Center also puts the cursor on the target for games that aim from it. Verified Strikes (default On) fires only when the weapon is ready (cooldown, reload and magazine read from the HUD), stays at the enemy until the magazine counter proves the shot left and the enemy's health proves it landed (up to Verify Stay), clicks again if the weapon did not fire, and judges a strike only then, so a slow server reply is no longer scored as a miss. Auto Reach keeps your eye 2 studs off the head (a ray that starts inside a hitbox does not register it) and tries other standoffs if shots keep leaving without damage; with it Off, Strike Distance applies (0.3 puts your eye inside the head, which cannot hit it). Max Stay is a hard cap on the time spent at the enemy: the strike teleports away when it runs out, shot fired or not. No setting can make damage to you impossible, because the server decides it; the log records every hit you take and where it happened, and the first one switches Safety Teleport's sky return on for the session. Skip Immune Targets never shoots a target carrying a ForceField, an invincibility or protection marker, or the Katana's ability marker (matched by name under the character and Humanoid Status; unfamiliar markers are logged), and rests a target for 2 s after three clicks do no damage. Health is watched after every shot even after you leave (hits and damage go to the log); Hit Confirm above 0 makes the strike stay up to that long after the click and click again with no drop (Retry Clicks extra tries), which is slower; Learn Arrive Wait starts at 120 ms and lengthens when strikes go unconfirmed (shortens after clean first-click hits), tuning the wait to your connection; the log records every hit, its damage and whether it matched the best seen. Whether a game registers the shot is unverified.",x,y,508,500,"rage.enabled");Bind(c,"Rage key","rage.key","Z","rage.key.mode","Toggle");Bind(c,"Ignore Key (teammate)","rage.ignore","Insert");Select(c,"Target Order","rage.order","Closest","Lowest Health","Crosshair");Select(c,"Target Bone","rage.bone","Head","Torso","Hit Scan");Select(c,"Cursor","rage.cursor","Center","Leave");Select(c,"Method","rage.method","Mouse Lock","Camera Snap","Teleport Strike");Select(c,"Verified Strikes","rage.verify","On","Off");Select(c,"Auto Reach","rage.strike.auto","Auto","Off");Select(c,"Lead Moving Targets","rage.strike.lead","Auto","Off");Range(c,"Verify Stay","rage.verify.stay",300,3000,1200," ms");Range(c,"Strike Distance","rage.strike.distance",0,20,.3," studs");Range(c,"Arrive Wait","rage.strike.settle",0,400,0," ms");Range(c,"Shot Tail","rage.strike.tail",20,500,35," ms");Range(c,"Safe Wait","rage.strike.away",0,1500,60," ms");Range(c,"Max Stay","rage.strike.stay",40,600,100," ms");Range(c,"Hit Confirm","rage.strike.confirm",0,500,0," ms");Range(c,"Retry Clicks","rage.strike.retries",0,5,2," x");Select(c,"Learn Arrive Wait","rage.strike.learn","Auto","Off");Select(c,"Skip Immune Targets","rage.shield","Auto","Off");Select(c,"Auto Reload","rage.reload","Auto","Off");Bind(c,"Reload key","rage.reload.key","R");Select(c,"Fire Gate","rage.gate","Clear Line","Always");Range(c,"Shots / sec","rage.rate",1,30,8," /s");Range(c,"Window","rage.hold",47,150,55," ms");var rg=new Grid();rg.ColumnDefinitions.Add(new ColumnDefinition());rg.ColumnDefinitions.Add(new ColumnDefinition());var rl=new StackPanel();var rr=new StackPanel();Grid.SetColumn(rr,1);Check(rl,"Wall Check","rage.wall",true);Check(rl,"Team Check","rage.team",true);Check(rl,"Safety Teleport","rage.safe");Check(rr,"Health Check","rage.health",true);Check(rr,"Prediction","rage.predict");rg.Children.Add(rl);rg.Children.Add(rr);c.Children.Add(rg);Range(c,"Min Health","rage.hp",1,100,10," %");Range(c,"Safe Height","rage.safe.height",50,50000,5000," studs");}
    void Trigger(){var c=Card("ϟ   Trigger","Fires over a projected avatar box. Team, wall and health checks; distance follows Aim Assist's Max Distance. Wall check is skipped when the map scan is incomplete.",0,280,508,330,"trigger.enabled");Range(c,"Delay","trigger.delay",0,100,35," ms");Range(c,"Burst","trigger.burst",1,10,3," shots");Bind(c,"Keybind","trigger.key","Mouse 4","trigger.key.mode","Hold");var tg=new Grid();tg.ColumnDefinitions.Add(new ColumnDefinition());tg.ColumnDefinitions.Add(new ColumnDefinition());var tl=new StackPanel();var tr=new StackPanel();Grid.SetColumn(tr,1);Check(tl,"Team Check","trigger.team",true);Check(tl,"Wall Check","trigger.visible",true);Check(tr,"Health Check","trigger.health",true);tg.Children.Add(tl);tg.Children.Add(tr);c.Children.Add(tg);Range(c,"Min Health","trigger.hp",1,100,10," %");}

    void Movement(double y=498){var c=Card("↗   Movement","Pinned client · all experiences. Arm each feature; server corrections may override it.",0,y,508,420,"move.enabled");Check(c,"Arm Flight · press bound key to toggle","move.flight");Bind(c,"Flight key","move.fly","F","move.fly.mode","Toggle");Range(c,"Flight speed","move.flight.speed",1,150,32," studs/s");Check(c,"Noclip","move.noclip");Check(c,"Infinite Jump","move.infinitejump");Bind(c,"Jump key","move.jump","Space");Check(c,"Surface Click TP","move.teleport");Bind(c,"Teleport key","move.tp","Mouse 3");Check(c,"Modify walk speed","move.speed.enabled");Range(c,"Speed","move.speed",1,3,1.25," ×");}

    bool ApplyCaptureAffinity(bool enabled)

    {

        var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;

        if(handle==IntPtr.Zero)return true;

        uint desired=enabled?0x11u:0u;

        bool applied=SetWindowDisplayAffinity(handle,desired);

        return applied&&GetWindowDisplayAffinity(handle,out var actual)&&actual==desired;

    }

    bool UpdateCapturePreference(bool enabled,bool report=true)

    {

        if(updatingCapture)return false;

        updatingCapture=true;

        try{

            bool success=ApplyCaptureAffinity(enabled);

            if(success)Set("ui.streamproof",enabled.ToString());

            else{Set("ui.streamproof","False");ApplyCaptureAffinity(false);}

            bool active=On("ui.streamproof");

            if(streamProofToggle!=null)streamProofToggle.IsChecked=active;

            if(captureStatus!=null)captureStatus.Text=success?(active?"Enabled · excluded from supported captures":"Disabled · menu can appear in captures"):"Windows could not enable capture exclusion.";

            Save("preferences.json");

            if(report)AddLog(success?(active?"Stream proof enabled":"Stream proof disabled"):"Capture exclusion is unavailable for this window");

            return success;

        }finally{updatingCapture=false;}

    }

    void PackMiscColumns()
    {
        var panels=content.Children.Cast<UIElement>().ToArray();content.Children.Clear();
        var left=new StackPanel();var right=new StackPanel();
        foreach(var panel in panels){if(Grid.GetColumn(panel)==0)left.Children.Add(panel);else right.Children.Add(panel);}
        content.Children.Add(left);Grid.SetColumn(right,1);content.Children.Add(right);
    }
    void CapturePrivacy()

    {

        var card=Card("Capture privacy","Hide the menu from supported screen captures.",0,280,508,250);

        streamProofToggle=new CheckBox{Content="Stream proof",IsChecked=On("ui.streamproof"),Margin=new Thickness(0,8,0,0)};

        AutomationProperties.SetName(streamProofToggle,"Stream proof");

        streamProofToggle.Checked+=(_,_)=>UpdateCapturePreference(true);

        streamProofToggle.Unchecked+=(_,_)=>UpdateCapturePreference(false);

        card.Children.Add(streamProofToggle);

        captureStatus=new TextBlock{Text=On("ui.streamproof")?"Enabled · excluded from supported captures":"Disabled · menu can appear in captures",Foreground=Cream,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,14,0,0)};card.Children.Add(captureStatus);

        card.Children.Add(new TextBlock{Text="Capture support depends on your recording app and capture mode.",Foreground=White,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)});

    }

    void Esp(double x=524,double y=280,double h=472){var c=Card("◇   ESP","Live-data renderer · requires a supported client and a spawned character.",x,y,508,h,"esp.enabled");var g=new Grid {Margin=new Thickness(0,12,0,0)};g.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(145)});g.ColumnDefinitions.Add(new ColumnDefinition());var a=new StackPanel();foreach(var (name,key,on) in new[]{("Players","players",true),("Boxes","box",true),("Names","names",true),("Health Bars","health",true),("Skeleton","skeleton",false),("Distance","distance",false),("Items","items",false),("Weapons","weapons",true)})Check(a,name,"esp."+key,on);g.Children.Add(a);var b=new StackPanel {Margin=new Thickness(14,0,0,0)};Grid.SetColumn(b,1);b.Children.Add(Label("Box Type",15));var combo=new ComboBox {ItemsSource=new[]{"Corner","Full","Filled"},SelectedItem=Get("esp.style","Corner"),Margin=new Thickness(0,10,0,20)};combo.SelectionChanged+=(_,_)=>Set("esp.style",combo.SelectedItem?.ToString()??"Corner");b.Children.Add(combo);b.Children.Add(Label("Max Distance",15));var range=new Slider {Minimum=50,Maximum=2000,Value=double.TryParse(Get("esp.range","500"),out var v)?v:500,Margin=new Thickness(0,12,0,0)};var read=Label(range.Value+" m",14);range.ValueChanged+=(_,e)=>{read.Text=$"{e.NewValue:0} m";Set("esp.range",e.NewValue.ToString(CultureInfo.InvariantCulture));};b.Children.Add(range);b.Children.Add(read);foreach(var (name,key,defaultColor) in new[]{("Color (Enemy)","esp.enemy","Rose"),("Color (Team)","esp.team","Cream")}){b.Children.Add(new TextBlock {Text=name,FontSize=15,Margin=new Thickness(0,24,0,10),Foreground=White});var pick=new ComboBox {ItemsSource=new[]{"Rose","Cream","Mint","Copper","Lavender"},SelectedItem=Get(key,defaultColor)};pick.SelectionChanged+=(_,_)=>Set(key,pick.SelectedItem?.ToString()??defaultColor);b.Children.Add(pick);}g.Children.Add(b);c.Children.Add(g);}

    public void ShowPage(string name)

    {

        characterPreview?.Refresh();

        page=name;heading.Text=name;content.Children.Clear();foreach(var (key,b) in navigation){b.Background=key==name?Color("#26190F"):Brushes.Transparent;b.BorderBrush=key==name?Color("#6B4A2C"):Brushes.Transparent;b.Foreground=key==name?White:(Brush)FindResource("Muted");b.FontWeight=key==name?FontWeights.SemiBold:FontWeights.Normal;}

        if(name=="Dashboard"){Aim();Silent();Magic();Trigger();Movement();Esp(524,498,400);Rage(524,780);}

        else if(name=="Aimbot"){Aim();Silent();Magic();Trigger();Rage(524,780);}

        else if(name=="Visuals"){Esp(0,0,600);var c=Card("World & Camera","External lighting and camera overrides; restored on disable/focus loss.",524,0,508,490);Check(c,"Fullbright","world.bright");Check(c,"Remove Fog","world.fog");Check(c,"Disable Shadows","world.shadow");Check(c,"Override camera FOV","world.camera.enabled");Range(c,"Camera FOV","world.fov",40,120,90,"°");Check(c,"Arm free camera · IJKL / UO / arrows / RMB","world.free.enabled");Bind(c,"Camera key","world.free","V","world.free.mode","Toggle");Range(c,"Camera speed","world.free.speed",1,150,32," studs/s");var unavailable=new StackPanel{IsEnabled=false,Opacity=.45,ToolTip="No validated time-of-day layout"};Range(unavailable,"Time of Day","world.time",0,24,14," h");c.Children.Add(unavailable);}

        else if(name=="Misc"){Movement(0);CapturePrivacy();var c=Card("HUD & Utilities","Local interface controls.",524,0,508,380);Check(c,"Custom Crosshair","misc.cross",true);Check(c,"Watermark","misc.watermark",true);Check(c,"FPS Counter","misc.fps");Check(c,"Keybind List","misc.keys");Select(c,"Active Features List","misc.active","On","Off");Check(c,"Auto Interact · standard ProximityPrompt","misc.interact");Check(c,"Anti AFK · focused window only","misc.afk");Range(c,"Crosshair Size","misc.size",2,25,7," px");Bind(c,"Pause / resume all features","misc.key","End");PackMiscColumns();}

        else if(name=="Config"){var c=Card("Local configuration","Game settings auto-save by PlaceId and restore when you rejoin.",0,0,1032,300);var actions=new WrapPanel {Margin=new Thickness(0,25,0,0)};foreach(var (label,action) in new (string,Action)[]{("Save profile",()=>{Save("profile.json");AddLog("Local profile saved");}),("Load profile",()=>{if(!File.Exists(System.IO.Path.Combine(folder,"profile.json"))){AddLog("Save a profile first");return;}Load("profile.json");UpdateCapturePreference(On("ui.streamproof"),false);ShowPage(page);AddLog("Local profile loaded");}),("Reset controls",()=>{ReplaceSettings(new Dictionary<string,string>(),"reset");UpdateCapturePreference(false,false);Save("preferences.json");ShowPage(page);AddLog("Control defaults restored");})}){var b=Button(label,action);b.Margin=new Thickness(0,0,20,0);actions.Children.Add(b);}c.Children.Add(actions);c.Children.Add(new TextBlock {Text="DELETE  show / hide menu\nLatte waits for the Roblox Player window and hides when you switch apps.\nExit Latte using × or the system tray menu.",FontSize=18,Foreground=Cream,Margin=new Thickness(0,30,0,0)});}

        else {var c=Card("Console","Real overlay lifecycle events appear in the Live Log.",0,0,1032,300);c.Children.Add(new TextBlock {Text="Window detection: Roblox Player\nOverlay: native Windows compositing\nGameplay: experimental pinned-client adapter\nMenu shortcut: Delete\nPreferences: local JSON",FontFamily=new FontFamily("Consolas"),FontSize=21,Foreground=Cream,Margin=new Thickness(0,30,0,0)});}

        cardPlacements.Clear();
        foreach(UIElement element in content.Children)cardPlacements[element]=(Grid.GetColumn(element),Grid.GetRow(element),Grid.GetColumnSpan(element),Grid.GetRowSpan(element));
        ApplyContentLayout(true);scroller.ScrollToTop();
    }

    public void ShowLoading(double progress)

    {

        if(loading==null){var s=new StackPanel {VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};s.Children.Add(new Image{Source=new BitmapImage(new Uri("pack://application:,,,/Latte;component/BrandIcon.png")),Width=90,Height=90});s.Children.Add(new Image{Source=new CroppedBitmap(new BitmapImage(new Uri("pack://application:,,,/Latte;component/ExternalWordmark.png")),new Int32Rect(43,99,2084,511)),Width=230,Height=75,Margin=new Thickness(0,12,0,6)});s.Children.Add(new TextBlock {Name="LoadingText",Text="Preparing your workspace…",FontSize=17,Foreground=White,HorizontalAlignment=HorizontalAlignment.Center});s.Children.Add(new ProgressBar {Name="LoadingProgress",Width=310,Height=5,Maximum=1,Margin=new Thickness(0,25,0,0),Foreground=Copper,Background=Color("#3B2A1C"),BorderThickness=new Thickness(0)});loading=new Border {Background=Color("#FA0D0A08"),CornerRadius=new CornerRadius(20),Width=520,Height=360,Child=s,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,BorderBrush=Copper,BorderThickness=new Thickness(1)};layer.Children[0].Visibility=Visibility.Hidden;layer.Children.Add(loading);}

        var stack=(StackPanel)loading.Child;((ProgressBar)stack.Children[3]).Value=progress;((TextBlock)stack.Children[2]).Text=progress<.5?"Roblox detected · preparing interface…":"Loading your Latte workspace…";

    }

    public void FinishLoading(){if(loading!=null){layer.Children.Remove(loading);loading=null;}layer.Children[0].Visibility=Visibility.Visible;}

    void ProfileSmokeCheck()
    {
        var originalValues=new Dictionary<string,string>(values);var originalStore=gameProfiles;var originalPlace=activePlace;
        var temporary=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"latte-menu-profiles-"+Guid.NewGuid().ToString("N"));
        try
        {
            gameProfiles=new GameProfiles(temporary);activePlace=0;
            SwitchGame(111);Set("move.flight","True");Set("esp.enabled","True");
            if(!On("move.enabled")||!On("esp.players")||!On("esp.box"))throw new Exception("Arming a feature did not enable its required parent controls");
            SwitchGame(222);
            if(On("move.flight")||On("esp.enabled"))throw new Exception("New game inherited another game's features");
            Set("aim.enabled","True");SwitchGame(111);
            if(!On("move.flight")||!On("move.enabled")||On("aim.enabled"))throw new Exception("Game switch did not restore isolated profiles");
            gameProfiles=new GameProfiles(temporary);activePlace=0;ReplaceSettings(ControlCatalog.AllOff(values),"test");SwitchGame(222);
            if(!On("aim.enabled")||On("move.flight"))throw new Exception("Menu restart did not restore a saved game profile");
        }
        finally
        {
            activePlace=originalPlace;gameProfiles=originalStore;ReplaceSettings(originalValues,"test");Save("preferences.json");
            if(Directory.Exists(temporary)){foreach(var file in Directory.EnumerateFiles(temporary))File.Delete(file);Directory.Delete(temporary);}
        }
    }

    public async Task SmokeTest()

    {
        if(ControlCatalog.All.Values.Where(d=>d.Kind==ControlKind.Toggle).Any(d=>CurrentSettings.Toggle(d.Key)))throw new Exception("A toggle started enabled");
        ProfileSmokeCheck();

        foreach(var name in navigation.Keys){ShowPage(name);UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);if(content.Children.Count==0)throw new Exception("Empty page "+name);if(name is "Visuals" or "Aimbot")Capture("preview-"+name.ToLowerInvariant()+".png");}

        var previous=new Dictionary<string,string>(values);

        ShowPage("Misc");UpdateLayout();

        if(!UpdateCapturePreference(true,false))throw new Exception("Stream proof affinity could not be applied");

        if(!GetWindowDisplayAffinity(new System.Windows.Interop.WindowInteropHelper(this).Handle,out var affinity)||affinity!=0x11)throw new Exception("Capture exclusion query failed");

        if(!UpdateCapturePreference(false,false))throw new Exception("Capture exclusion could not be disabled");

        values=new(previous);UpdateCapturePreference(On("ui.streamproof"),false);

        await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("preview-misc.png");

        ShowPage("Config");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("preview-config.png");

        ShowPage("Dashboard");UpdateLayout();

        static IEnumerable<T> Find<T>(DependencyObject p)where T:DependencyObject{for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);if(c is T t)yield return t;foreach(var n in Find<T>(c))yield return n;}}

        var changes=new List<SettingsChange>();
        void Observe(SettingsChange change)=>changes.Add(change);
        SettingsChanged+=Observe;
        var toggle=Find<ToggleButton>(content).First(t=>AutomationProperties.GetName(t)=="⌖   Aim Assist enabled");var old=toggle.IsChecked;toggle.IsChecked=old!=true;if(On("aim.enabled")== (old==true))throw new Exception("Toggle failure");

        var silentToggle=Find<ToggleButton>(content).First(t=>AutomationProperties.GetName(t)=="⌖   Silent Aim enabled");
        if(!silentToggle.IsEnabled)throw new Exception("Silent aim toggle is disabled");
        silentToggle.IsChecked=true;if(!On("silent.enabled")||!changes.Any(c=>c.ChangedKeys.Contains("silent.enabled")))throw new Exception("Silent aim toggle did not enable");
        silentToggle.IsChecked=false;if(On("silent.enabled"))throw new Exception("Silent aim toggle did not disable");
        var rageToggle=Find<ToggleButton>(content).First(t=>AutomationProperties.GetName(t)=="☠   Rage Mode enabled");
        rageToggle.IsChecked=true;if(!On("rage.enabled"))throw new Exception("Rage mode toggle did not enable");
        rageToggle.IsChecked=false;if(On("rage.enabled"))throw new Exception("Rage mode toggle did not disable");
        foreach(var label in new[]{"Team Check","Health Check","Sticky Target","Visible Check (parts)"})
            if(!Find<CheckBox>(content).Any(c=>c.Content as string==label))throw new Exception("Dashboard is missing the filter: "+label);
        var modeSlider=Find<Slider>(content).First(x=>AutomationProperties.GetName(x)=="Keybind mode");
        modeSlider.Value=0;if(Get("aim.key.mode","")!="Always")throw new Exception("Key mode slider did not select Always");
        modeSlider.Value=1;if(Get("aim.key.mode","")!="Toggle")throw new Exception("Key mode slider did not select Toggle");
        modeSlider.Value=2;if(Get("aim.key.mode","")!="Hold")throw new Exception("Key mode slider did not select Hold");
        var slider=Find<Slider>(content).First(x=>AutomationProperties.GetName(x)=="FOV");slider.Value=slider.Minimum;slider.Value=135;if(Get("aim.fov","")!="135")throw new Exception("Slider failure");

        var select=Find<ComboBox>(content).First(c=>AutomationProperties.GetName(c)=="Aim Type");select.SelectedIndex=1;if(Get("aim.type","")!="Linear")throw new Exception("Dropdown failure");

        Save("smoke-profile.json");ReplaceSettings(new Dictionary<string,string>(),"reset");Load("smoke-profile.json");if(Get("aim.fov","")!="135")throw new Exception("Profile failure");
        if(!changes.Any(c=>c.Reason=="control"&&c.ChangedKeys.Contains("aim.fov"))||!changes.Any(c=>c.Reason=="profile")||!changes.Any(c=>c.Reason=="reset"))throw new Exception("Module notifications missing");
        SettingsChanged-=Observe;
        File.Delete(System.IO.Path.Combine(folder,"smoke-profile.json"));values=new(previous);Save("preferences.json");ShowPage("Dashboard");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(120);Capture("preview.png");ShowLoading(.6);UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("loading-preview.png");FinishLoading();

        var originals=new Dictionary<string,string>(values);

        values["esp.enabled"]="False";ShowPage("Dashboard");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("preview-3d-clean.png");

        values["esp.enabled"]="True";values["esp.players"]="True";values["esp.box"]="True";values["esp.names"]="True";values["esp.health"]="True";values["esp.distance"]="True";values["esp.skeleton"]="True";values["esp.style"]="Corner";

        ShowPage("Dashboard");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("preview-3d-esp.png");

        values["esp.style"]="Full";values["esp.enemy"]="Mint";characterPreview!.Rotate();ShowPage("Dashboard");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture("preview-3d-rotated.png");

        values=new(originals);ShowPage("Dashboard");Save("preferences.json");

        Width=1100;Height=760;UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(80);Capture("preview-compact.png");
        if(content.ColumnDefinitions.Count!=1)throw new Exception("Compact cards did not stack");
        scroller.ScrollToVerticalOffset(180);UpdateLayout();ShowPage("Dashboard");UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        if(scroller.VerticalOffset>.1)throw new Exception("Page navigation kept an old scroll offset");

        Width=1500;Height=760;UpdateLayout();await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(80);Capture("preview-wide.png");
        if(content.ColumnDefinitions.Count!=2)throw new Exception("Wide cards did not restore two columns");

        Width=1440;Height=900;UpdateLayout();

        File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"smoke-test.txt"),"PASS: all toggles initially off, six pages, toggle, slider, dropdown, profile roundtrip, module control/profile/reset notifications, narrow/wide card reflow, page scroll reset, dashboard render, loading render, native capture-exclusion enable/query/disable.\n");

    }

    void Capture(string file){var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(this);var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(bitmap));using var f=File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,file));e.Save(f);}

}





