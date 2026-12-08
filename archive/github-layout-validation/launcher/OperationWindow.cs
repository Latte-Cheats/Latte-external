using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace LatteLauncher;
public sealed class OperationWindow:Window
{
 readonly ProgressBar bar=new(){Minimum=0,Maximum=100,Height=10,Foreground=new SolidColorBrush(Color.FromRgb(239,177,110)),Background=new SolidColorBrush(Color.FromRgb(58,41,28))};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,FontSize=14,Margin=new(0,10,0,20)};
 readonly Button go=new(){Padding=new(16,12,16,12),FontSize=15,FontWeight=FontWeights.SemiBold};bool running,completed;
 static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
 public OperationWindow(Window? owner,string title,string detail,Func<IProgress<Installer.InstallProgress>,Task> action,bool confirm){
  Owner=owner;Title=title;Width=470;Height=355;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=owner is null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;WindowStyle=WindowStyle.None;AllowsTransparency=false;Background=B("#160F0C");FontFamily=new("Segoe UI");Foreground=B("#FFF0DE");
  Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/LatteLauncher;component/LauncherTheme.xaml",UriKind.Relative)});Icon=BitmapFrame.Create(new Uri("pack://application:,,,/LatteLauncher;component/Assets/Latte.ico"));
  var panel=new StackPanel{Margin=new(28)};Content=new Border{CornerRadius=new(20),BorderBrush=B("#B47D48"),BorderThickness=new(1),Background=new LinearGradientBrush(System.Windows.Media.Color.FromRgb(53,36,26),System.Windows.Media.Color.FromRgb(22,15,12),45),Child=panel};
  var header=new DockPanel();header.MouseLeftButtonDown+=(_,_)=>{if(!running)DragMove();};var close=new Button{Content="×",Background=Brushes.Transparent,Foreground=Foreground,BorderThickness=new(0),Width=32};DockPanel.SetDock(close,Dock.Right);close.Click+=(_,_)=>{if(!running)Close();};header.Children.Add(close);header.Children.Add(new Image{Source=Icon,Width=38,Height=38,HorizontalAlignment=HorizontalAlignment.Center,Margin=new(32,0,0,0)});panel.Children.Add(header);
  panel.Children.Add(new TextBlock{Text=title,FontSize=25,FontWeight=FontWeights.SemiBold,Margin=new(0,14,0,10)});panel.Children.Add(new TextBlock{Text=detail,FontSize=14,LineHeight=21,TextWrapping=TextWrapping.Wrap,Foreground=B("#CDBAA6"),Margin=new(0,0,0,20)});panel.Children.Add(bar);panel.Children.Add(status);go.Background=(Brush)Resources["Copper"];go.Foreground=B("#29170B");go.Content=confirm?"Uninstall Latte":"Install Latte";panel.Children.Add(go);
  Closing+=(_,e)=>{if(running)e.Cancel=true;};go.Click+=async(_,_)=>{if(completed){DialogResult=true;return;}await Start();};
  if(!confirm)Loaded+=async(_,_)=>await Start();
  async Task Start(){if(running)return;running=true;go.IsEnabled=false;status.Text="Preparing…";try{var progress=new Progress<Installer.InstallProgress>(p=>{if(completed)return;bar.IsIndeterminate=double.IsNaN(p.Percent);if(!bar.IsIndeterminate)bar.Value=Math.Min(99,p.Percent);status.Text=double.IsNaN(p.Percent)?p.Stage:$"{p.Stage} · {Math.Min(99,p.Percent):0}%";});await action(progress);await Task.Yield();bar.IsIndeterminate=false;bar.Value=100;status.Text="Completed · 100%";go.Content="Done";completed=true;}catch(Exception e){status.Text=e.Message;go.Content="Try again";}finally{running=false;go.IsEnabled=true;}}
 }
 public static bool Run(Window? owner,string title,string detail,Func<IProgress<Installer.InstallProgress>,Task> action,bool confirm=false)=>new OperationWindow(owner,title,detail,action,confirm).ShowDialog()==true;
}
