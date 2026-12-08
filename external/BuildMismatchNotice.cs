using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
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
  Title="Latte External";Width=560;Height=520;ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new("Segoe UI");Foreground=B("#FFF4E6");Topmost=true;
  try{var logo=new BitmapImage(new Uri("pack://application:,,,/Latte;component/BrandIcon.png"));Icon=BitmapFrame.Create(logo);}catch{}
  var stack=new StackPanel{Margin=new(28,22,28,24)};
  Content=new Border{Margin=new(8),CornerRadius=new(20),BorderBrush=B("#5A3E28"),BorderThickness=new(1),Background=new LinearGradientBrush(((SolidColorBrush)B("#2A1A0E")).Color,((SolidColorBrush)B("#120D09")).Color,65),Effect=new DropShadowEffect{BlurRadius=18,Color=(Color)ColorConverter.ConvertFromString("#FF8C42"),ShadowDepth=0,Opacity=.25},Child=stack};
  var header=new DockPanel{Margin=new(0,0,0,14)};header.MouseLeftButtonDown+=(_,_)=>DragMove();
  var close=new Button{Content="×",FontSize=22,Background=Brushes.Transparent,Foreground=B("#C8B29A"),BorderThickness=new(0),Padding=new(6,0,0,0),Cursor=Cursors.Hand};DockPanel.SetDock(close,Dock.Right);close.Click+=(_,_)=>Close();header.Children.Add(close);
  header.Children.Add(new TextBlock{Text="⚠",FontSize=28,Foreground=B("#FF8C42"),Margin=new(0,0,12,0),VerticalAlignment=VerticalAlignment.Center,Effect=new DropShadowEffect{BlurRadius=10,Color=(Color)ColorConverter.ConvertFromString("#FF8C42"),ShadowDepth=0,Opacity=.7}});
  stack.Children.Add(header);
  stack.Children.Add(new TextBlock{Text="Roblox build does not match Latte",FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,8)});
  stack.Children.Add(new TextBlock{Text="Latte is pinned to one Roblox build. Your installed Roblox is a different build, so it cannot attach. Roblox auto-updates and does not publish per-version installers, so Latte cannot download the correct version for you. Two options:",FontSize=13,LineHeight=20,Foreground=B("#C8B29A"),TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,16)});
  stack.Children.Add(Panel("Expected (what Latte needs)",$"version: {expectedVersion}\nbuild: {expectedBuild}\nimage size: {expectedSize:N0} bytes"));
  stack.Children.Add(Panel("Actual (what is installed)",$"version: {actualVersion??"unknown"}\nimage size: {(actualSize>0?actualSize.ToString("N0"):"unknown")} bytes"));
  var options=new TextBlock{FontSize=13,LineHeight=20,Foreground=B("#C8B29A"),TextWrapping=TextWrapping.Wrap,Margin=new(0,10,0,16)};
  options.Inlines.Add(new Run("1. Wait for a Latte update that targets your Roblox build.\n"));
  options.Inlines.Add(new Run("2. Pin an older Roblox build with a third-party launcher such as "));
  var link=new Hyperlink(new Run("Bloxstrap")){NavigateUri=new Uri("https://github.com/pizzaboxer/bloxstrap/releases"),Foreground=B("#FFA868")};link.RequestNavigate+=(_,e)=>{try{Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri){UseShellExecute=true});}catch{}e.Handled=true;};
  options.Inlines.Add(link);options.Inlines.Add(new Run(" or Fishstrap."));
  stack.Children.Add(options);
  var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
  buttons.Children.Add(MakeButton("Copy details",()=>{try{Clipboard.SetText($"Latte expected build: {expectedBuild}\nLatte expected version: {expectedVersion}\nLatte expected size: {expectedSize}\nInstalled version: {actualVersion??"unknown"}\nInstalled size: {actualSize}");}catch{}},false));
  buttons.Children.Add(MakeButton("Open Bloxstrap",()=>{try{Process.Start(new ProcessStartInfo("https://github.com/pizzaboxer/bloxstrap/releases"){UseShellExecute=true});}catch{}},false));
  buttons.Children.Add(MakeButton("Dismiss",Close,true));
  stack.Children.Add(buttons);
  KeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};
 }
 static Border Panel(string title,string body)
 {
  var inner=new StackPanel{Margin=new(14,10,14,12)};
  inner.Children.Add(new TextBlock{Text=title,FontSize=12,FontWeight=FontWeights.SemiBold,Foreground=B("#FF8C42"),Margin=new(0,0,0,6)});
  inner.Children.Add(new TextBlock{Text=body,FontFamily=new("Cascadia Mono, Consolas"),FontSize=12,Foreground=B("#FFF4E6"),TextWrapping=TextWrapping.Wrap});
  return new Border{CornerRadius=new(10),Background=B("#120D09"),BorderBrush=B("#4A3220"),BorderThickness=new(1),Margin=new(0,0,0,8),Child=inner};
 }
 static Button MakeButton(string text,Action onClick,bool primary)
 {
  var button=new Button{Content=text,Padding=new(16,9,16,9),Margin=new(8,0,0,0),FontWeight=FontWeights.SemiBold,FontSize=13,Cursor=Cursors.Hand,BorderThickness=new(1)};
  if(primary){button.Background=new LinearGradientBrush(((SolidColorBrush)B("#FFDE9D")).Color,((SolidColorBrush)B("#FF8C42")).Color,90);button.Foreground=B("#1A0F08");button.BorderBrush=B("#FFC48A");button.Effect=new DropShadowEffect{BlurRadius=12,Color=(Color)ColorConverter.ConvertFromString("#FF8C42"),ShadowDepth=0,Opacity=.4};}
  else{button.Background=B("#1A1310");button.Foreground=B("#FFF4E6");button.BorderBrush=B("#4A3220");}
  var template=new ControlTemplate(typeof(Button));var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=new(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetValue(Border.BorderThicknessProperty,new Thickness(1));border.SetValue(Border.PaddingProperty,new Thickness(12,8,12,8));var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);border.AppendChild(presenter);template.VisualTree=border;button.Template=template;
  button.Click+=(_,_)=>onClick();return button;
 }
}
