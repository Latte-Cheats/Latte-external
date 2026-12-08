using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace LatteLicensing;
public sealed class UpdateScreen:Window
{
 static Brush B(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
 readonly TextBlock heading=new(){Text="Checking for updates",FontSize=27,FontWeight=FontWeights.SemiBold};
 readonly TextBlock subtitle=new(){Text="Getting Latte ready for you.",FontSize=14,TextWrapping=TextWrapping.Wrap,Margin=new(0,9,0,24)};
 readonly TextBlock status=new(){Text="Looking for the latest release",FontSize=13,Foreground=B("#CBB59D"),TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,0)};
 readonly TextBlock percent=new(){Text="…",FontSize=28,FontWeight=FontWeights.SemiBold,Foreground=B("#F4BD76"),VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,0,0)};
 readonly ProgressBar bar=new(){Height=10,IsIndeterminate=true,Minimum=0,Maximum=100,Foreground=new LinearGradientBrush(Color.FromRgb(255,215,155),Color.FromRgb(227,154,66),0),Background=B("#170F0B"),BorderThickness=new(0)};
 readonly Button retry=new(){Content="Try again",Visibility=Visibility.Collapsed,Width=108,Padding=new(12,9,12,9),Background=B("#F4BD76"),Foreground=B("#24160D"),BorderBrush=B("#FFDDA8")};
 readonly Button close=new(){Content="×",Width=44,Height=38,FontSize=21,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Foreground=B("#FFF1DF")};
 readonly string product;bool transferring;public bool Restarting;
 public UpdateScreen(string product,bool preview=false){
  this.product=product;Title="Latte Update";WindowStyle=WindowStyle.None;Width=560;Height=430;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new("Segoe UI");Foreground=B("#FFF1DF");Background=B("#170F0B");UseLayoutRounding=true;
  var assembly=System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name;Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/"+assembly+";component/"+(assembly=="LatteLauncher"?"LauncherTheme.xaml":"Theme.xaml"),UriKind.Relative)});
  Icon=BitmapFrame.Create(new Uri("pack://application:,,,/"+assembly+";component/"+(assembly=="LatteLauncher"?"Assets/":"")+"BrandIcon.png"));
  var shell=new Grid();shell.RowDefinitions.Add(new(){Height=new(46)});shell.RowDefinitions.Add(new());
  var titlebar=new DockPanel{LastChildFill=true,Background=new LinearGradientBrush(Color.FromRgb(59,36,23),Color.FromRgb(29,19,13),0)};close.Click+=(_,_)=>Close();DockPanel.SetDock(close,Dock.Right);titlebar.Children.Add(close);titlebar.Children.Add(new TextBlock{Text="Latte Update",FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new(20,0,0,0),VerticalAlignment=VerticalAlignment.Center});titlebar.MouseLeftButtonDown+=(_,_)=>{if(!close.IsMouseOver)try{DragMove();}catch{}};shell.Children.Add(titlebar);
  var panel=new StackPanel{Margin=new(28,24,28,20)};Grid.SetRow(panel,1);shell.Children.Add(panel);
  panel.Children.Add(new Border{Background=B("#2C1C11"),BorderBrush=B("#865B33"),BorderThickness=new(1),CornerRadius=new(11),Padding=new(10,4,10,4),HorizontalAlignment=HorizontalAlignment.Left,Margin=new(0,0,0,16),Child=new TextBlock{Text="AUTOMATIC UPDATE",FontSize=10,FontWeight=FontWeights.SemiBold,Foreground=B("#F4BD76")}});
  panel.Children.Add(heading);subtitle.Foreground=B("#CBB59D");panel.Children.Add(subtitle);
  var content=new StackPanel();var line=new DockPanel();DockPanel.SetDock(percent,Dock.Right);line.Children.Add(percent);var logo=new Image{Source=Icon,Width=42,Height=42,Margin=new(0,0,14,0)};DockPanel.SetDock(logo,Dock.Left);line.Children.Add(logo);var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center};words.Children.Add(new TextBlock{Text=product=="app"?"Latte External":"Latte Launcher",FontSize=18,FontWeight=FontWeights.SemiBold});words.Children.Add(status);line.Children.Add(words);content.Children.Add(line);bar.Margin=new(0,20,0,0);
  bar.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ProgressBar'><Grid x:Name='PART_Track' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><Border Background='{TemplateBinding Background}' CornerRadius='5'/><Border x:Name='PART_Indicator' HorizontalAlignment='Left' Background='{TemplateBinding Foreground}' CornerRadius='5'/></Grid><ControlTemplate.Triggers><Trigger Property='IsIndeterminate' Value='True'><Setter TargetName='PART_Indicator' Property='Width' Value='110'/><Trigger.EnterActions><BeginStoryboard Name='IndeterminatePulse'><Storyboard><DoubleAnimation Storyboard.TargetName='PART_Indicator' Storyboard.TargetProperty='Opacity' From='.3' To='1' Duration='0:0:.7' AutoReverse='True' RepeatBehavior='Forever'/></Storyboard></BeginStoryboard></Trigger.EnterActions><Trigger.ExitActions><StopStoryboard BeginStoryboardName='IndeterminatePulse'/></Trigger.ExitActions></Trigger></ControlTemplate.Triggers></ControlTemplate>");content.Children.Add(bar);
  panel.Children.Add(new Border{Child=content,Padding=new(18),CornerRadius=new(15),Background=new LinearGradientBrush(Color.FromRgb(49,32,23),Color.FromRgb(34,22,16),35),BorderBrush=B("#986638"),BorderThickness=new(1)});
  var footer=new DockPanel{Margin=new(0,20,0,0)};DockPanel.SetDock(retry,Dock.Right);footer.Children.Add(retry);footer.Children.Add(new TextBlock{Text="Verified downloads · Settings preserved",FontSize=12,Foreground=B("#CBB59D"),VerticalAlignment=VerticalAlignment.Center});panel.Children.Add(footer);
  Content=new Border{Child=shell,CornerRadius=new(15),BorderBrush=B("#986638"),BorderThickness=new(1),Background=Background};
  Loaded+=async(_,_)=>{if(preview){heading.Text="Keeping Latte up to date";subtitle.Text="Downloading the latest version for you.";status.Text="Downloading version 3.1.13";bar.IsIndeterminate=false;bar.Value=63;percent.Text="63%";}else await Check();};retry.Click+=async(_,_)=>await Check();Closing+=(_,e)=>{if(transferring)e.Cancel=true;};
 }
 async Task Check(){retry.Visibility=Visibility.Collapsed;bar.IsIndeterminate=true;percent.Text="…";heading.Text="Checking for updates";subtitle.Text="Getting Latte ready for you.";try{var offer=await AutoUpdate.Check(product);if(offer==null){DialogResult=true;return;}heading.Text="Keeping Latte up to date";subtitle.Text="Downloading the latest version for you.";status.Text="Downloading version "+offer.Version;bar.IsIndeterminate=false;transferring=true;close.IsEnabled=false;
  var path=await AutoUpdate.Download(offer,new Progress<double>(p=>{bar.Value=p;percent.Text=$"{p:0}%";status.Text=p>=98?"Verifying download":"Downloading version "+offer.Version;}));bar.Value=100;percent.Text="100%";status.Text="Verified · Restarting Latte";AutoUpdate.Handoff(path,offer);Restarting=true;transferring=false;DialogResult=false;
 }catch(Exception e){transferring=false;close.IsEnabled=true;bar.IsIndeterminate=false;heading.Text="Let's try that again";subtitle.Text="Your current installation has been preserved.";status.Text=e.Message;percent.Text="—";retry.Visibility=Visibility.Visible;}}
 public static bool Run(string product){var screen=new UpdateScreen(product);return screen.ShowDialog()==true;}
}
