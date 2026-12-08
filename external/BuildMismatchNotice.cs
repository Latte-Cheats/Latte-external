using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
namespace Latte;
// Shown once per session when attach fails because Roblox is a different build than the
// pinned layout pack. Roblox does not publish versioned installers, so no button can
// "download the correct Roblox" - what this does is name the mismatch, offer the copy-
// ready details, and point to tools the user can use to pin or roll back their client.
public sealed class BuildMismatchNotice:Window
{
 static bool shownThisSession;
 static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
 public static void ShowOnce(string expectedBuild,string expectedVersion,long expectedSize,string? actualVersion,long actualSize)
 {
  if(shownThisSession)return;shownThisSession=true;
  Application.Current?.Dispatcher.BeginInvoke(new Action(()=>{try{new BuildMismatchNotice(expectedBuild,expectedVersion,expectedSize,actualVersion,actualSize).Show();}catch{}}));
 }
 BuildMismatchNotice(string expectedBuild,string expectedVersion,long expectedSize,string? actualVersion,long actualSize)
 {
  Title="Latte External";Width=500;Height=440;ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new("Segoe UI");Foreground=B("#FFF4E6");Topmost=true;
  try{var logo=new BitmapImage(new Uri("pack://application:,,,/Latte;component/BrandIcon.png"));Icon=BitmapFrame.Create(logo);}catch{}
  var stack=new StackPanel{Margin=new(22,18,22,18)};
  Content=new Border{Margin=new(4),CornerRadius=new(14),BorderBrush=B("#5A3E28"),BorderThickness=new(1),Background=B("#1A1310"),Child=stack};
  var header=new DockPanel{Margin=new(0,0,0,10)};header.MouseLeftButtonDown+=(_,_)=>DragMove();
  var close=new Button{Content="×",FontSize=20,Background=Brushes.Transparent,Foreground=B("#C8B29A"),BorderThickness=new(0),Padding=new(6,0,0,0),Cursor=Cursors.Hand};DockPanel.SetDock(close,Dock.Right);close.Click+=(_,_)=>Close();header.Children.Add(close);
  header.Children.Add(new TextBlock{Text="⚠",FontSize=22,Foreground=B("#FF8C42"),Margin=new(0,0,10,0),VerticalAlignment=VerticalAlignment.Center});
  header.Children.Add(new TextBlock{Text="Roblox build does not match Latte",FontSize=16,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
  stack.Children.Add(header);
  stack.Children.Add(new TextBlock{Text="Install & Use downloads the pinned Roblox build from setup.rbxcdn.com into a side folder. Your main Roblox install is untouched. Rivals' server may still refuse the older build.",FontSize=12,LineHeight=17,Foreground=B("#C8B29A"),TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,12)});
  stack.Children.Add(Panel("Expected (what Latte needs)",$"version: {expectedVersion}\nbuild: {expectedBuild}\nimage size: {expectedSize:N0} bytes"));
  stack.Children.Add(Panel("Actual (what is installed)",$"version: {actualVersion??"unknown"}\nimage size: {(actualSize>0?actualSize.ToString("N0"):"unknown")} bytes"));
  var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
  buttons.Children.Add(MakeButton("Copy details",()=>{try{Clipboard.SetText($"Latte expected build: {expectedBuild}\nLatte expected version: {expectedVersion}\nLatte expected size: {expectedSize}\nInstalled version: {actualVersion??"unknown"}\nInstalled size: {actualSize}");}catch{}},false));
  buttons.Children.Add(MakeButton("Dismiss",Close,false));
  var installLabel=RobloxInstaller.Installed(expectedBuild)?"Launch pinned Roblox":"Install && Use";
  buttons.Children.Add(MakeButton(installLabel,()=>StartInstall(expectedBuild),true));
  stack.Children.Add(buttons);
  KeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};
 }
 void StartInstall(string hash)
 {
  if(RobloxInstaller.Installed(hash)){try{RobloxInstaller.Launch(hash,Latte.Modules.InjectionController.RivalsPlaceId);Close();}catch(Exception e){ShowError(e.Message);}return;}
  var progress=new InstallProgressWindow(hash){Owner=this};progress.ShowDialog();
  if(progress.LaunchAfter){try{RobloxInstaller.Launch(hash,Latte.Modules.InjectionController.RivalsPlaceId);Close();}catch(Exception e){ShowError(e.Message);}}
 }
 void ShowError(string message)
 {
  MessageBox.Show(this,message,"Latte - install failed",MessageBoxButton.OK,MessageBoxImage.Warning);
 }
 static Border Panel(string title,string body)
 {
  var inner=new StackPanel{Margin=new(12,8,12,10)};
  inner.Children.Add(new TextBlock{Text=title,FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=B("#FF8C42"),Margin=new(0,0,0,4)});
  // TextBox (read-only, borderless, transparent) gives the user text selection + Ctrl+C.
  var selectable=new TextBox{Text=body,FontFamily=new("Cascadia Mono, Consolas"),FontSize=11,Foreground=B("#FFF4E6"),Background=Brushes.Transparent,BorderThickness=new(0),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new(0),Margin=new(0),Cursor=Cursors.IBeam};
  selectable.ContextMenu=null;
  inner.Children.Add(selectable);
  return new Border{CornerRadius=new(8),Background=B("#120D09"),BorderBrush=B("#4A3220"),BorderThickness=new(1),Margin=new(0,0,0,6),Child=inner};
 }
 static Button MakeButton(string text,Action onClick,bool primary)
 {
  var button=new Button{Content=text,Padding=new(14,7,14,7),Margin=new(6,0,0,0),FontWeight=FontWeights.SemiBold,FontSize=12,Cursor=Cursors.Hand,BorderThickness=new(1)};
  if(primary){button.Background=B("#FF8C42");button.Foreground=B("#1A0F08");button.BorderBrush=B("#FFA868");}
  else{button.Background=B("#120D09");button.Foreground=B("#FFF4E6");button.BorderBrush=B("#4A3220");}
  var template=new ControlTemplate(typeof(Button));var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=new(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetValue(Border.BorderThicknessProperty,new Thickness(1));border.SetValue(Border.PaddingProperty,new Thickness(12,8,12,8));var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);border.AppendChild(presenter);template.VisualTree=border;button.Template=template;
  button.Click+=(_,_)=>onClick();return button;
 }
}

sealed class InstallProgressWindow:Window
{
 static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
 readonly CancellationTokenSource cts=new();
 readonly ProgressBar bar=new(){Minimum=0,Maximum=100,Height=10,Background=B("#120D09"),Foreground=new LinearGradientBrush(((SolidColorBrush)B("#FFDE9D")).Color,((SolidColorBrush)B("#FF8C42")).Color,0),BorderBrush=B("#4A3220"),BorderThickness=new(1)};
 readonly TextBlock status=new(){Text="Starting",Foreground=B("#C8B29A"),FontSize=12,Margin=new(0,10,0,0)};
 public bool LaunchAfter;
 public InstallProgressWindow(string hash)
 {
  Title="Latte - installing pinned Roblox";Width=480;Height=220;ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;WindowStartupLocation=WindowStartupLocation.CenterOwner;FontFamily=new("Segoe UI");Foreground=B("#FFF4E6");
  var stack=new StackPanel{Margin=new(22,18,22,18)};
  Content=new Border{Margin=new(4),CornerRadius=new(14),BorderBrush=B("#5A3E28"),BorderThickness=new(1),Background=B("#1A1310"),Child=stack};
  var header=new DockPanel{Margin=new(0,0,0,12)};header.MouseLeftButtonDown+=(_,_)=>DragMove();
  header.Children.Add(new TextBlock{Text="Installing pinned Roblox",FontSize=16,FontWeight=FontWeights.SemiBold});
  stack.Children.Add(header);
  var hashLabel=new TextBox{Text=hash,FontFamily=new("Cascadia Mono, Consolas"),FontSize=11,Foreground=B("#FFA868"),Background=Brushes.Transparent,BorderThickness=new(0),IsReadOnly=true,Padding=new(0),Margin=new(0,0,0,14),Cursor=Cursors.IBeam};
  stack.Children.Add(hashLabel);
  stack.Children.Add(bar);stack.Children.Add(status);
  var cancelButton=new Button{Content="Cancel",Padding=new(14,7,14,7),Margin=new(0,18,0,0),HorizontalAlignment=HorizontalAlignment.Right,Background=B("#1A1310"),Foreground=B("#FFF4E6"),BorderBrush=B("#4A3220"),Cursor=Cursors.Hand};cancelButton.Click+=(_,_)=>{cts.Cancel();Close();};
  stack.Children.Add(cancelButton);
  Loaded+=async(_,_)=>await Run(hash);
  Closed+=(_,_)=>cts.Cancel();
 }
 async Task Run(string hash)
 {
  var progress=new Progress<RobloxInstaller.Progress>(p=>Dispatcher.Invoke(()=>{bar.Value=p.Percent;status.Text=p.Message;}));
  try
  {
   await Task.Run(()=>RobloxInstaller.Install(hash,progress,cts.Token));
   LaunchAfter=true;
   Close();
  }
  catch(OperationCanceledException){}
  catch(Exception e)
  {
   status.Text="Failed: "+e.Message;status.Foreground=B("#E24A3A");bar.Foreground=B("#E24A3A");
  }
 }
}
