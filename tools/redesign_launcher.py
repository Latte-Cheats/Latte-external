from pathlib import Path
import shutil
p=Path(r'C:/Users/Jayden Pan/Latte - Codex')
f=p/'launcher/LauncherWindow.cs'
s=f.read_text(encoding='utf-8-sig')
s=s.replace('readonly StackPanel form=new();','StackPanel form=new();')
a=s.index(' readonly bool preview;'); b=s.index(' void Page(',a)
s=s[:a]+''' readonly bool preview; string email="",flow="signup"; bool busy; readonly TextBlock heading=new(); readonly Grid root=new(); readonly StackPanel side=new(),panel=new(); bool compact;
 static Brush B(string c)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
 static LinearGradientBrush Gradient(string a,string b)=>new(B(a) is SolidColorBrush x?x.Color:Colors.Black,((SolidColorBrush)B(b)).Color,70);
 public LauncherWindow(bool preview=false){
  this.preview=preview;Title="Latte Launcher";Width=1120;Height=810;MinWidth=1000;MinHeight=760;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=B("#110D0B");Foreground=B("#FFF2E1");FontFamily=new("Segoe UI");FontSize=15;
  Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/LatteLauncher;component/LauncherTheme.xaml",UriKind.Relative)});
  System.Windows.Shell.WindowChrome.SetWindowChrome(this,new System.Windows.Shell.WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(16),GlassFrameThickness=new Thickness(0)});
  var shell=new Grid();shell.RowDefinitions.Add(new(){Height=new(44)});shell.RowDefinitions.Add(new());Content=new Border{BorderBrush=B("#B18A63"),BorderThickness=new(1),CornerRadius=new(16),Background=B("#140F0C"),ClipToBounds=true,Child=shell};
  var header=new DockPanel{Background=Gradient("#39251B","#110E0C")};header.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2)WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else DragMove();};shell.Children.Add(header);
  foreach(var (label,action) in new (string,Action)[]{("×",()=>Close()),("□",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized),("—",()=>WindowState=WindowState.Minimized)}){var button=new Button{Content=label,Width=48,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Foreground=Foreground,FontSize=19};DockPanel.SetDock(button,Dock.Right);button.Click+=(_,_)=>action();header.Children.Add(button);}
  header.Children.Add(new TextBlock{Text="♨   Latte Launcher",FontSize=16,VerticalAlignment=VerticalAlignment.Center,Margin=new(22,0,0,0)});
  var body=new Grid{ClipToBounds=true,Background=Gradient("#100D0B","#2F1D13")};Grid.SetRow(body,1);shell.Children.Add(body);
  var art=new Canvas{IsHitTestVisible=false};body.Children.Add(art);
  foreach(var (path,top) in new[]{("M 0,160 C 290,-20 500,140 1120,0 L 1120,70 C 540,110 250,80 0,220 Z",-10d),("M 0,700 C 400,420 790,790 1120,530 L 1120,650 C 680,880 300,540 0,760 Z",0d)}){var wave=new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Fill=Gradient("#120D09","#874721"),Stroke=B("#9B6033"),StrokeThickness=.6,Opacity=.45};Canvas.SetTop(wave,top);art.Children.Add(wave);}
  root.ColumnDefinitions.Add(new(){Width=new(330)});root.ColumnDefinitions.Add(new());body.Children.Add(root);
  var rail=new Grid{Background=Gradient("#160F0B","#382015")};root.Children.Add(rail);rail.Children.Add(side);side.Margin=new(42,42,28,24);
  side.Children.Add(new TextBlock{Text="LATTE",FontSize=34,FontWeight=FontWeights.Bold,Foreground=B("#F2BC7D")});
  side.Children.Add(new TextBlock{Text="Your space.",FontSize=28,Margin=new(0,34,0,0)});
  side.Children.Add(new TextBlock{Text="Perfectly brewed.",FontSize=27,FontStyle=FontStyles.Italic,Foreground=B("#E5A366"),Margin=new(0,0,0,24)});
  side.Children.Add(new TextBlock{Text="One account. One remembered device.\\nA personal desktop experience.",TextWrapping=TextWrapping.Wrap,Foreground=B("#DDCDBC"),LineHeight=23});
  side.Children.Add(new TextBlock{Text="────────   ❧   ────────",Foreground=B("#C68E50"),Margin=new(0,30,0,22)});
  side.Children.Add(new TextBlock{Text="01   Sign in & verify\\n\\n02   Activate your license\\n\\n03   Install & launch",FontSize=16});
  var photo=new BitmapImage(new Uri("pack://application:,,,/LatteLauncher;component/Assets/reference.png"));
  rail.Children.Add(new Image{Source=new CroppedBitmap(photo,new Int32Rect(260,745,248,205)),Width=260,Height=205,Stretch=Stretch.UniformToFill,VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,0,0,60),Opacity=.7,IsHitTestVisible=false});
  rail.Children.Add(new TextBlock{Text="COFFEE & COPPER  /  2.2",Foreground=B("#D3A578"),FontSize=10,Margin=new(42,0,0,28),VerticalAlignment=VerticalAlignment.Bottom});
  panel.Margin=new(48,42,48,24);Grid.SetColumn(panel,1);root.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});Grid.SetColumn(root.Children[root.Children.Count-1],1);
  panel.Children.Add(new TextBlock{Text="L A T T E   A C C O U N T",Foreground=B("#E5B47A"),FontSize=11});panel.Children.Add(new Border{Width=55,Height=3,Background=B("#F2B56D"),HorizontalAlignment=HorizontalAlignment.Left,Margin=new(0,12,0,12)});heading.FontSize=38;heading.FontWeight=FontWeights.SemiBold;heading.Margin=new(0,0,0,8);panel.Children.Add(heading);panel.Children.Add(form);panel.Children.Add(message);
  SignIn();if(!preview)Loaded+=async(_,_)=>{try{Installer.Cleanup();await api.Restore();await Account();}catch{}};
  else Loaded+=async(_,_)=>{await Task.Delay(200);Capture("launcher-preview.png");Activation();await Task.Delay(150);Capture("launcher-activation.png");Settings("Available in 7 days");await Task.Delay(150);Capture("launcher-account.png");SignIn();};
 }
 void Capture(string name){UpdateLayout();var bmp=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render((Visual)Content);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var file=System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,name));png.Save(file);}
 void Section(string title,Action build){var parent=form;var row=new Grid();row.ColumnDefinitions.Add(new(){Width=new(128)});row.ColumnDefinitions.Add(new());row.Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(0,0,18,0)});var inner=new StackPanel();Grid.SetColumn(inner,1);row.Children.Add(inner);parent.Children.Add(new Border{CornerRadius=new(15),BorderBrush=B("#A56E3D"),BorderThickness=new(1),Padding=new(18,12,18,12),Margin=new(0,6,0,6),Background=(Brush)Resources["Glass"],Child=row});form=inner;build();form=parent;}
 void Activation(){Page("Verify your license key");Note("Enter your license key to activate Latte and unlock full access.");Section("⚿\\nLicense",()=>{Note("Your account is verified. Activate your personal license.");var key=Input("License key");Button("Verify & Activate",async()=>{await api.Action("redeem",key.Text.Trim());await Account();},true);Note("One attempt per minute.");});Button("Sign out",Logout);}
''' +s[b:]
s=s.replace('void Page(string title){heading.Text=title;', 'void Page(string title){compact=title=="Manage your account";heading.FontSize=compact?30:38;panel.Margin=new(40,compact?24:42,40,24);heading.Text=title;')
s=s.replace('Padding=new(12)', 'Padding=new(compact?7:14)')
s=s.replace('Margin=new(0,6,0,7)', 'Margin=new(0,compact?2:10,0,compact?3:8)')
s=s.replace('Margin=new(0,0,0,9)', 'Margin=new(0,0,0,compact?3:10)')
s=s.replace('Padding=new(14,11,14,11)', 'Padding=new(14,compact?7:14,14,compact?7:14)')
s=s.replace('Background=B(primary?"#D7985D":"#261B13")', 'Background=(Brush)Resources[primary?"Copper":"Glass"]')
a=s.index('async Task Account(){');b=s.index(' void ChangePassword()',a)
s=s[:a]+'''async Task Account(){var state=await api.Action("status");if(state["licensed"]?.GetValue<bool>()!=true){Activation();return;}Settings(state["next_change"]?.ToString()??"");}
 void Settings(string next){Page("Manage your account");
 Section("Profile",()=>{var name=Input("Username",preview?"jayden_pan":"");Note(api.Email??(preview?"jayden_pan@example.com":email));Button("Save profile",async()=>{await api.Request("/auth/v1/user",new{data=new{display_name=name.Text.Trim()}},HttpMethod.Put,true);message.Text="Profile saved";},true);});
 Section("Password",()=>{var current=Password("Current password");var pass=Password("New password");var confirm=Password("Confirm new password");Button("Update password",async()=>{CheckPassword(pass.Password);if(pass.Password!=confirm.Password)throw new Exception("The new passwords do not match");var session=await api.Request("/auth/v1/token?grant_type=password",new{email=api.Email,password=current.Password});api.Accept(session);api.Save();await api.Request("/auth/v1/user",new{password=pass.Password},HttpMethod.Put,true);message.Text="Password updated";},true);});
 Section("Linked device",()=>{Note("Change available: "+next);Button("Remember this device",async()=>{await api.Action("device");await Account();});});
 Section("Latte External",()=>{Note(System.IO.File.Exists(Installer.Exe)?"Status: Installed":"Status: Not installed");Button("Download / Reinstall",async()=>{await Installer.Install(await api.Action("download"));Installer.SetupLauncher();await Account();},true);Button("Launch Latte",()=>{if(!System.IO.File.Exists(Installer.Exe))throw new Exception("Install Latte first");Process.Start(new ProcessStartInfo(Installer.Exe){WorkingDirectory=Installer.AppDir,UseShellExecute=true});return Task.CompletedTask;});Button("Uninstall",async()=>{if(MessageBox.Show("Remove Latte’s installed application files?","Uninstall Latte",MessageBoxButton.YesNo)==MessageBoxResult.Yes){Installer.Uninstall();await Account();}});});Button("Sign out",Logout);
 }
''' +s[b:]
f.write_text(s,encoding='utf-8-sig')
(p/'launcher/Assets').mkdir(exist_ok=True)
shutil.copyfile(r'C:/Users/Jayden Pan/AppData/Local/Temp/codex-clipboard-c93624d8-8142-435d-9bbf-155dbe4b57f6.png',p/'launcher/Assets/reference.png')
proj=p/'launcher/LatteLauncher.csproj'
t=proj.read_text();t=t.replace('</ItemGroup>','<Resource Include="Assets/reference.png" /></ItemGroup>');proj.write_text(t)
