using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
namespace LatteLicensing;
public sealed class UpdateScreen:Window
{
 static Brush B(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
 static Color Hex(string color)=>(Color)ColorConverter.ConvertFromString(color);
 readonly TextBlock heading=new(){Text="Checking for updates",FontSize=27,FontWeight=FontWeights.SemiBold,Foreground=B("#FFF4E6")};
 readonly TextBlock subtitle=new(){Text="Getting Latte ready for you.",FontSize=14,TextWrapping=TextWrapping.Wrap,Margin=new(0,9,0,24),Foreground=B("#C8B29A")};
 readonly TextBlock status=new(){Text="Looking for the latest release",FontSize=13,Foreground=B("#C8B29A"),TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,0)};
 readonly TextBlock percent=new(){Text="…",FontSize=28,FontWeight=FontWeights.SemiBold,Foreground=B("#FF8C42"),VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,0,0),Effect=new DropShadowEffect{Color=Hex("#FF8C42"),BlurRadius=12,ShadowDepth=0,Opacity=.6}};
 readonly ProgressBar bar=new(){Height=10,IsIndeterminate=true,Minimum=0,Maximum=100,Foreground=new LinearGradientBrush(Hex("#FFDE9D"),Hex("#FF8C42"),0),Background=B("#120D09"),BorderThickness=new(0),Effect=new DropShadowEffect{Color=Hex("#FF8C42"),BlurRadius=12,ShadowDepth=0,Opacity=.4}};
 readonly Button retry=new(){Content="Try again",Visibility=Visibility.Collapsed,Width=108,Padding=new(12,9,12,9),Background=B("#FF8C42"),Foreground=B("#1A0F08"),BorderBrush=B("#FFC48A")};
 readonly Button close=new(){Content="×",Width=44,Height=38,FontSize=21,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Foreground=B("#FFF4E6")};
 readonly string product;bool transferring;public bool Restarting;
 public UpdateScreen(string product,bool preview=false){
  this.product=product;Title="Latte Update";WindowStyle=WindowStyle.None;Width=560;Height=430;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new("Segoe UI");Foreground=B("#FFF4E6");Background=B("#120D09");UseLayoutRounding=true;
  var assembly=System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name;Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/"+assembly+";component/"+(assembly=="LatteLauncher"?"LauncherTheme.xaml":"Theme.xaml"),UriKind.Relative)});
  Icon=BitmapFrame.Create(new Uri("pack://application:,,,/"+assembly+";component/"+(assembly=="LatteLauncher"?"Assets/":"")+"BrandIcon.png"));
  var shell=new Grid();shell.RowDefinitions.Add(new(){Height=new(46)});shell.RowDefinitions.Add(new());
  var titlebar=new DockPanel{LastChildFill=true,Background=new LinearGradientBrush(Hex("#2A1A0E"),Hex("#120D09"),0)};close.Click+=(_,_)=>Close();DockPanel.SetDock(close,Dock.Right);titlebar.Children.Add(close);titlebar.Children.Add(new TextBlock{Text="Latte Update",FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new(20,0,0,0),VerticalAlignment=VerticalAlignment.Center,Foreground=B("#FFF4E6")});titlebar.MouseLeftButtonDown+=(_,_)=>{if(!close.IsMouseOver)try{DragMove();}catch{}};shell.Children.Add(titlebar);
  var panel=new StackPanel{Margin=new(28,24,28,20)};Grid.SetRow(panel,1);shell.Children.Add(panel);
  panel.Children.Add(new Border{Background=B("#1A1310"),BorderBrush=B("#FF8C42"),BorderThickness=new(1),CornerRadius=new(11),Padding=new(12,5,12,5),HorizontalAlignment=HorizontalAlignment.Left,Margin=new(0,0,0,16),Effect=new DropShadowEffect{Color=Hex("#FF8C42"),BlurRadius=10,ShadowDepth=0,Opacity=.4},Child=new TextBlock{Text="◆  AUTOMATIC UPDATE",FontSize=10,FontWeight=FontWeights.SemiBold,Foreground=B("#FF8C42")}});
  panel.Children.Add(heading);panel.Children.Add(subtitle);
  var content=new StackPanel();var line=new DockPanel();DockPanel.SetDock(percent,Dock.Right);line.Children.Add(percent);var logo=new Image{Source=Icon,Width=42,Height=42,Margin=new(0,0,14,0),Effect=new DropShadowEffect{Color=Hex("#FF8C42"),BlurRadius=14,ShadowDepth=0,Opacity=.5}};DockPanel.SetDock(logo,Dock.Left);line.Children.Add(logo);var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center};words.Children.Add(new TextBlock{Text=product=="app"?"Latte External":"Latte Launcher",FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=B("#FFF4E6")});words.Children.Add(status);line.Children.Add(words);content.Children.Add(line);bar.Margin=new(0,20,0,0);
  bar.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ProgressBar'><Grid x:Name='PART_Track' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><Border Background='{TemplateBinding Background}' CornerRadius='5'/><Border x:Name='PART_Indicator' HorizontalAlignment='Left' Background='{TemplateBinding Foreground}' CornerRadius='5'/></Grid><ControlTemplate.Triggers><Trigger Property='IsIndeterminate' Value='True'><Setter TargetName='PART_Indicator' Property='Width' Value='110'/><Trigger.EnterActions><BeginStoryboard Name='IndeterminatePulse'><Storyboard><DoubleAnimation Storyboard.TargetName='PART_Indicator' Storyboard.TargetProperty='Opacity' From='.3' To='1' Duration='0:0:.7' AutoReverse='True' RepeatBehavior='Forever'/></Storyboard></BeginStoryboard></Trigger.EnterActions><Trigger.ExitActions><StopStoryboard BeginStoryboardName='IndeterminatePulse'/></Trigger.ExitActions></Trigger></ControlTemplate.Triggers></ControlTemplate>");content.Children.Add(bar);
  panel.Children.Add(new Border{Child=content,Padding=new(18),CornerRadius=new(15),Background=new LinearGradientBrush(Hex("#2A1A0E"),Hex("#1A1310"),35),BorderBrush=B("#4A3220"),BorderThickness=new(1)});
  var footer=new DockPanel{Margin=new(0,20,0,0)};DockPanel.SetDock(retry,Dock.Right);footer.Children.Add(retry);footer.Children.Add(new TextBlock{Text="◈  Verified downloads  ·  Settings preserved",FontSize=12,Foreground=B("#C8B29A"),VerticalAlignment=VerticalAlignment.Center});panel.Children.Add(footer);
  Content=new Border{Child=shell,CornerRadius=new(15),BorderBrush=B("#5A3E28"),BorderThickness=new(1),Background=Background};
  Loaded+=async(_,_)=>{if(preview){heading.Text="Keeping Latte up to date";subtitle.Text="Downloading the latest version for you.";status.Text="Downloading version 3.1.13";bar.IsIndeterminate=false;bar.Value=63;percent.Text="63%";}else await Check();};retry.Click+=async(_,_)=>await Check();Closing+=(_,e)=>{if(transferring)e.Cancel=true;};
 }
 async Task Check(){retry.Visibility=Visibility.Collapsed;bar.IsIndeterminate=true;percent.Text="…";heading.Text="Checking for updates";subtitle.Text="Getting Latte ready for you.";try{var offer=await AutoUpdate.Check(product);if(offer==null){DialogResult=true;return;}heading.Text="Keeping Latte up to date";subtitle.Text="Downloading the latest version for you.";status.Text="Downloading version "+offer.Version;bar.IsIndeterminate=false;transferring=true;close.IsEnabled=false;
  var path=await AutoUpdate.Download(offer,new Progress<double>(p=>{bar.Value=p;percent.Text=$"{p:0}%";status.Text=p>=98?"Verifying download":"Downloading version "+offer.Version;}));bar.Value=100;percent.Text="100%";status.Text="Verified · Restarting Latte";AutoUpdate.Handoff(path,offer);Restarting=true;transferring=false;DialogResult=false;
 }catch(Exception e){transferring=false;close.IsEnabled=true;bar.IsIndeterminate=false;heading.Text="Let's try that again";subtitle.Text="Your current installation has been preserved.";status.Text=e.Message;percent.Text="—";retry.Visibility=Visibility.Visible;}}
 public static bool Run(string product){
  // Dev-build bypass: local builds run version 99.x so AutoUpdate's version compare never offers an
  // update, but Check still awaits SessionLock + DPAPI + a Supabase round-trip that can hang when the
  // process just elevated via UAC (session.bin encrypted under the pre-elevation token may fail to
  // decrypt; session.lock may be held by the pre-elevation Latte). Skip the whole flow for dev builds.
  var ver=System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
  if(ver!=null&&ver.Major>=90)return true;
  var screen=new UpdateScreen(product);return screen.ShowDialog()==true;
 }
}
