using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
namespace Latte;
public sealed class LaunchNotice:Window
{
 static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
 public LaunchNotice(string title,string detail){
  Title="Latte External";Width=460;Height=310;ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new("Segoe UI");Foreground=B("#FFF0DE");Topmost=true;
  if(title=="Roblox is not open"||title=="Latte is already running"){
   var watcher=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
   watcher.Tick+=(_,_)=>{foreach(var name in new[]{"RobloxPlayerBeta","RobloxPlayer"})foreach(var process in System.Diagnostics.Process.GetProcessesByName(name))using(process)try{if(process.MainWindowHandle!=IntPtr.Zero){watcher.Stop();Close();return;}}catch(InvalidOperationException){}};
   Loaded+=(_,_)=>watcher.Start();Closed+=(_,_)=>watcher.Stop();
  }
  var logo=new BitmapImage(new Uri("pack://application:,,,/Latte;component/BrandIcon.png"));Icon=BitmapFrame.Create(logo);
  var stack=new StackPanel{Margin=new(28,22,28,24)};
  Content=new Border{Margin=new(8),CornerRadius=new(20),BorderBrush=B("#AF7745"),BorderThickness=new(1),Background=new LinearGradientBrush(((SolidColorBrush)B("#342219")).Color,((SolidColorBrush)B("#120E0B")).Color,65),Effect=new DropShadowEffect{BlurRadius=14,ShadowDepth=3,Opacity=.4},Child=stack};
  var header=new DockPanel{Margin=new(0,0,0,18)};header.MouseLeftButtonDown+=(_,_)=>DragMove();
  var close=new Button{Content="×",FontSize=22,Background=Brushes.Transparent,Foreground=B("#DEC4AA"),BorderThickness=new(0),Padding=new(6,0,0,0)};DockPanel.SetDock(close,Dock.Right);close.Click+=(_,_)=>Close();header.Children.Add(close);
  var image=new Image{Source=logo,Width=38,Height=38,Margin=new(0,0,12,0)};DockPanel.SetDock(image,Dock.Left);header.Children.Add(image);header.Children.Add(new Image{Source=new CroppedBitmap(new BitmapImage(new Uri("pack://application:,,,/Latte;component/ExternalWordmark.png")),new Int32Rect(43,99,2084,511)),Width=180,Height=38,HorizontalAlignment=HorizontalAlignment.Left});stack.Children.Add(header);
  stack.Children.Add(new TextBlock{Text=title,FontSize=25,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,10)});
  stack.Children.Add(new TextBlock{Text=detail,FontSize=14,LineHeight=22,Foreground=B("#CDBAA6"),TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,22)});
  var button=new Button{Content="Got it",IsDefault=true,Padding=new(18,10,18,10),Foreground=B("#29170B"),Background=new LinearGradientBrush(((SolidColorBrush)B("#FFCD88")).Color,((SolidColorBrush)B("#BB753D")).Color,90),BorderBrush=B("#F9C087"),FontWeight=FontWeights.SemiBold,FontSize=15};
  var template=new ControlTemplate(typeof(Button));var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetValue(Border.PaddingProperty,new Thickness(12));var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);border.AppendChild(presenter);template.VisualTree=border;button.Template=template;button.Click+=(_,_)=>Close();stack.Children.Add(button);KeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};
 }
 public static void Show(string title,string detail)=>new LaunchNotice(title,detail).ShowDialog();
}
