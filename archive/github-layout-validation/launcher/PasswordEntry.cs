using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
namespace LatteLauncher;
public sealed class PasswordEntry:Grid
{
 readonly PasswordBox masked;readonly TextBox clear;readonly Button eye;readonly Path slash;bool shown;
 public bool IsRevealed=>shown;
 public string Value=>shown?clear.Text:masked.Password;
 public PasswordEntry(double fontSize,Brush fill){Background=fill;ColumnDefinitions.Add(new());ColumnDefinitions.Add(new(){Width=new(36)});var ink=new SolidColorBrush(Color.FromRgb(255,236,209));masked=new(){FontSize=fontSize,PasswordChar='●',VerticalContentAlignment=VerticalAlignment.Center,Foreground=ink,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,BorderThickness=new(0),Padding=new(7,0,7,0)};clear=new(){FontSize=fontSize,Visibility=Visibility.Collapsed,VerticalContentAlignment=VerticalAlignment.Center,Foreground=ink,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,BorderThickness=new(0),Padding=masked.Padding};Children.Add(masked);Children.Add(clear);
 var drawing=new Grid{Width=23,Height=19};drawing.Children.Add(new Path{Data=Geometry.Parse("M1,9 C6,1 17,1 22,9 C17,17 6,17 1,9 Z M14,9 A3,3 0 1 1 8,9 A3,3 0 1 1 14,9"),Stroke=ink,StrokeThickness=1.5});slash=new Path{Data=Geometry.Parse("M2,1 L21,18"),Stroke=ink,StrokeThickness=2};drawing.Children.Add(slash);eye=new(){Content=drawing,Padding=new(2),Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Focusable=true};Grid.SetColumn(eye,1);Children.Add(eye);UpdateHint();eye.Click+=(_,_)=>Reveal(!shown);LostKeyboardFocus+=(_,_)=>{Dispatcher.BeginInvoke(new Action(()=>{if(!IsKeyboardFocusWithin)Reveal(false);}));};}
 void UpdateHint(){slash.Visibility=shown?Visibility.Collapsed:Visibility.Visible;eye.ToolTip=shown?"Hide password":"Show password";System.Windows.Automation.AutomationProperties.SetName(eye,shown?"Hide password":"Show password");}
 public void Reveal(bool reveal){if(shown==reveal)return;if(reveal)clear.Text=masked.Password;else{masked.Password=clear.Text;clear.Clear();}shown=reveal;masked.Visibility=shown?Visibility.Collapsed:Visibility.Visible;clear.Visibility=shown?Visibility.Visible:Visibility.Collapsed;UpdateHint();}
}
