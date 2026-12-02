using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LatteLicensing;
namespace LatteLauncher;
public sealed class LauncherWindow:Window
{
 readonly LicenseClient api=new(); readonly StackPanel form=new(); readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brushes.BurlyWood,Margin=new(0,16,0,0)};
 readonly bool preview; string email="",flow="signup"; bool busy; readonly TextBlock heading=new();
 static Brush B(string c)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
 public LauncherWindow(bool preview=false){
  this.preview=preview;Title="Latte Launcher";Width=960;Height=680;MinWidth=860;MinHeight=640;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=B("#100D0A");Foreground=B("#FFF2E1");FontFamily=new("Segoe UI");FontSize=14;
  var root=new Grid();root.ColumnDefinitions.Add(new(){Width=new(310)});root.ColumnDefinitions.Add(new());Content=root;
  var side=new StackPanel{Margin=new(36,42,30,24)};root.Children.Add(new Border{Background=B("#20160F"),Child=side});
  side.Children.Add(new TextBlock{Text="LATTE",FontSize=32,FontWeight=FontWeights.Bold,Foreground=B("#E3A66B")});
  side.Children.Add(new TextBlock{Text="Your space.\nPerfectly brewed.",FontSize=27,Margin=new(0,48,0,22)});
  side.Children.Add(new TextBlock{Text="One account. One remembered device.\nA personal desktop experience.",TextWrapping=TextWrapping.Wrap,Foreground=B("#C5B29C"),LineHeight=24});
  side.Children.Add(new Border{Height=1,Background=B("#62442D"),Margin=new(0,44,0,24)});
  side.Children.Add(new TextBlock{Text="01   Sign in & verify\n\n02   Activate your license\n\n03   Install & launch",Foreground=B("#D6C1AA"),FontSize=15});
  side.Children.Add(new TextBlock{Text="COFFEE & COPPER  /  2.1",FontSize=10,Margin=new(0,65,0,0),Foreground=B("#AF8D69")});
  var panel=new StackPanel{Margin=new(48,40,48,24)};Grid.SetColumn(panel,1);root.Children.Add(panel);
  panel.Children.Add(new TextBlock{Text="LATTE ACCOUNT",Foreground=B("#D59B65"),FontSize=11});heading.FontSize=30;heading.FontWeight=FontWeights.SemiBold;heading.Margin=new(0,12,0,22);panel.Children.Add(heading);panel.Children.Add(form);panel.Children.Add(message);
  SignIn();if(!preview)Loaded+=async(_,_)=>{try{Installer.Cleanup();await api.Restore();await Account();}catch{}};
  else Loaded+=async(_,_)=>{await Task.Delay(150);var bmp=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(this);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var f=System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,"launcher-preview.png"));png.Save(f);};
 }
 void Page(string title){heading.Text=title;form.Children.Clear();message.Text="";}
 TextBox Input(string label,string value=""){form.Children.Add(new TextBlock{Text=label,Margin=new(0,6,0,7),Foreground=B("#CDBBA7")});var t=new TextBox{Text=value,Padding=new(12),Background=B("#241A12"),Foreground=Foreground,BorderBrush=B("#775233"),Margin=new(0,0,0,9)};form.Children.Add(t);return t;}
 PasswordBox Password(string label){form.Children.Add(new TextBlock{Text=label,Margin=new(0,6,0,7),Foreground=B("#CDBBA7")});var p=new PasswordBox{Padding=new(12),Background=B("#241A12"),Foreground=Foreground,BorderBrush=B("#775233"),Margin=new(0,0,0,9)};form.Children.Add(p);return p;}
 void Note(string text)=>form.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=B("#BAAA97"),Margin=new(0,8,0,10),LineHeight=21});
 void Button(string title,Func<Task> action,bool primary=false){var b=new Button{Content=title,Padding=new(14,11,14,11),Margin=new(0,7,0,0),HorizontalContentAlignment=HorizontalAlignment.Center,Background=B(primary?"#D7985D":"#261B13"),Foreground=B(primary?"#20130A":"#FFF2E1"),BorderBrush=B("#805832"),FontWeight=FontWeights.SemiBold};b.Click+=async(_,_)=>{if(busy)return;busy=true;b.IsEnabled=false;message.Text="";try{if(preview)throw new Exception("Design preview — no account requests are sent");await action();}catch(Exception e){message.Text=e.Message;}finally{busy=false;b.IsEnabled=true;}};form.Children.Add(b);}
 static void CheckPassword(string p){if(p.Length<12)throw new Exception("Use a password with at least 12 characters");}
 void SignIn(){Page("Welcome back");Note("Sign in to manage your license and installation.");var e=Input("Email address",email);var p=Password("Password");Button("Sign in",async()=>{email=e.Text.Trim();api.Accept(await api.Request("/auth/v1/token?grant_type=password",new{email,password=p.Password}));api.Save();await Account();},true);Button("Create an account",()=>{Signup();return Task.CompletedTask;});Button("Forgot password?",async()=>{email=e.Text.Trim();flow="recovery";await api.Request("/auth/v1/recover",new{email});Verify();});}
 void Signup(){Page("Create your account");var e=Input("Email address");var p=Password("Password · 12 characters minimum");Button("Send verification code",async()=>{CheckPassword(p.Password);email=e.Text.Trim();await api.Request("/auth/v1/signup",new{email,password=p.Password});flow="signup";Verify();},true);Button("Back to sign in",()=>{SignIn();return Task.CompletedTask;});}
 void Verify(){Page("Check your inbox");Note("Enter the six-digit verification code sent to "+email+".");var c=Input("Verification code");Button("Verify email",async()=>{if(c.Text.Length!=6||!c.Text.All(char.IsDigit))throw new Exception("Enter a six-digit code");api.Accept(await api.Request("/auth/v1/verify",new{email,token=c.Text,type=flow}));api.Save();if(flow=="recovery")ChangePassword();else await Account();},true);Button("Back",()=>{SignIn();return Task.CompletedTask;});}
 async Task Account(){var state=await api.Action("status");if(state["licensed"]?.GetValue<bool>()!=true){Page("Activate Latte");Note("Your account is verified. Enter your purchased license key to continue.");var key=Input("License key");Button("Activate license",async()=>{await api.Action("redeem",key.Text.Trim());await Account();},true);Note("One attempt per minute. License sharing and unauthorized redistribution may result in revocation after review.");Button("Sign out",Logout);return;}
  Page("Ready when you are");Note(api.Email??email);Note("License active  •  "+(state["device_matches"]?.GetValue<bool>()==true?"This device is remembered":"Another device is remembered"));
  Button(System.IO.File.Exists(Installer.Exe)?"Update Latte":"Install Latte",async()=>{await Installer.Install(await api.Action("download"));Installer.SetupLauncher();await Account();message.Text="Installed. Your Latte shortcut is on the desktop.";},true);
  Button("Launch Latte",async()=>{await api.Action("status");if(!System.IO.File.Exists(Installer.Exe))throw new Exception("Install Latte first");Process.Start(new ProcessStartInfo(Installer.Exe){WorkingDirectory=Installer.AppDir,UseShellExecute=true});});
  Button("Account & device settings",()=>{Settings(state["next_change"]?.ToString()??"");return Task.CompletedTask;});Button("Uninstall Latte",async()=>{if(MessageBox.Show("Remove Latte’s installed application files? Your account and license will remain.","Uninstall Latte",MessageBoxButton.YesNo)==MessageBoxResult.Yes){Installer.Uninstall();await Account();}});Button("Sign out",Logout);Note("After 30 days without launching Latte, its installed files are removed at the next cleanup. Reinstall here anytime.");
 }
 void Settings(string next){Page("Account & device");Note("Device changes are available once every seven days. Next available: "+next);Button("Remember this device",async()=>{await api.Action("device");await Account();});var name=Input("Display name");Button("Save display name",async()=>{await api.Request("/auth/v1/user",new{data=new{display_name=name.Text.Trim()}},HttpMethod.Put,true);message.Text="Display name saved";});Button("Change password",()=>{ChangePassword();return Task.CompletedTask;});Button("Back",Account);}
 void ChangePassword(){Page("Choose a new password");var p=Password("New password");Button("Save password",async()=>{CheckPassword(p.Password);await api.Request("/auth/v1/user",new{password=p.Password},HttpMethod.Put,true);await Account();message.Text="Password updated";},true);}
 async Task Logout(){try{await api.Request("/auth/v1/logout",new{},auth:true);}finally{api.Forget();SignIn();}}
}
