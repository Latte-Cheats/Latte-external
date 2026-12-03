using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace LatteLicensing;
public sealed class UpdateScreen:Window
{
 readonly TextBlock heading=new(){Text="Checking for updates",FontSize=28,FontWeight=FontWeights.SemiBold};readonly TextBlock status=new(){Text="Contacting Latte’s private GitHub release service…",TextWrapping=TextWrapping.Wrap,Margin=new(0,15,0,22)};readonly ProgressBar bar=new(){Height=10,IsIndeterminate=true,Foreground=new SolidColorBrush(Color.FromRgb(242,179,97)),Background=new SolidColorBrush(Color.FromRgb(51,32,18))};readonly Button retry=new(){Content="Retry",Visibility=Visibility.Collapsed,Margin=new(0,20,0,0),Padding=new(15,8,15,8)};readonly string product;bool transferring;public bool Restarting;
 public UpdateScreen(string product){this.product=product;Title="Latte Update";Width=510;Height=310;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=new LinearGradientBrush(Color.FromRgb(48,29,18),Color.FromRgb(18,12,8),45);Foreground=new SolidColorBrush(Color.FromRgb(255,234,207));FontFamily=new("Segoe UI");var panel=new StackPanel{Margin=new(30)};panel.Children.Add(new TextBlock{Text="LATTE  /  AUTOMATIC UPDATE",Foreground=new SolidColorBrush(Color.FromRgb(240,180,106)),Margin=new(0,0,0,20)});panel.Children.Add(heading);panel.Children.Add(status);panel.Children.Add(bar);panel.Children.Add(retry);Content=panel;Loaded+=async(_,_)=>await Check();retry.Click+=async(_,_)=>await Check();Closing+=(_,e)=>{if(transferring)e.Cancel=true;};}
 async Task Check(){retry.Visibility=Visibility.Collapsed;bar.IsIndeterminate=true;try{var offer=await AutoUpdate.Check(product);if(offer==null){DialogResult=true;return;}heading.Text="Updating "+(product=="app"?"Latte External":"Latte Launcher");status.Text="Downloading version "+offer.Version;bar.IsIndeterminate=false;transferring=true;var path=await AutoUpdate.Download(offer,new Progress<double>(p=>{bar.Value=p;status.Text=$"Version {offer.Version} · {p:0}%";}));status.Text="Verified · Restarting with the latest version";AutoUpdate.Handoff(path,offer);Restarting=true;transferring=false;DialogResult=false;}catch(Exception e){transferring=false;bar.IsIndeterminate=false;status.Text=e.Message;retry.Visibility=Visibility.Visible;}}
 public static bool Run(string product){var screen=new UpdateScreen(product);return screen.ShowDialog()==true;}
}
