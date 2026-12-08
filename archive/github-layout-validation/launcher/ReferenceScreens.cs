using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LatteLicensing;
namespace LatteLauncher;
public sealed partial class LauncherView
{
 Canvas skin=new();double sx,sy;string skinFile="normal-signin.png";
 Brush Surface(double x,double y,double width){var crop=new System.Windows.Media.Imaging.CroppedBitmap(Asset(skinFile),new Int32Rect((int)x,(int)y,(int)width,1));var tiny=new System.Windows.Media.Imaging.TransformedBitmap(crop,new ScaleTransform(3d/crop.PixelWidth,1));var converted=new System.Windows.Media.Imaging.FormatConvertedBitmap(tiny,PixelFormats.Bgra32,null,0);var pixels=new byte[12];converted.CopyPixels(pixels,12,0);var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};for(int i=0;i<3;i++)brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromRgb(pixels[i*4+2],pixels[i*4+1],pixels[i*4]),i/2d));return brush;}

 void Put(UIElement item,double x,double y,double w,double h){if(item is FrameworkElement f){f.Width=w;f.Height=h;}Canvas.SetLeft(item,x-sx);Canvas.SetTop(item,y-sy);skin.Children.Add(item);}
 void Skin(string file,int x,int y,int w,int h){clock.Stop();digits.Clear();sx=x;sy=y;skinFile=file;skin=new Canvas{Width=w,Height=h,ClipToBounds=true};skin.Children.Add(Crop(file,x,y,w,h,w,h));Put(new Image{Source=new System.Windows.Media.Imaging.CroppedBitmap(Asset("LauncherWordmark.png"),new Int32Rect(25,119,2123,475)),Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left},x+27,y+5,245,43);
  Put(new Image{Source=Asset("Wordmark.png"),Stretch=Stretch.Uniform},x+40,y+75,file.Contains("signin")?310:250,105);

  Content=new Viewbox{Stretch=Stretch.Uniform,Child=skin};var scale=file.Contains("account")?.82:.66;MinWidth=650;MinHeight=480;Width=Math.Min(w*scale,SystemParameters.WorkArea.Width-60);Height=Math.Min(h*scale,SystemParameters.WorkArea.Height-60);
  var drag=new Border{Background=Brushes.Transparent};drag.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2)WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else DragMove();};Put(drag,x,y,w-190,54);
  Hit(x+w-190,y+5,60,44,()=>{WindowState=WindowState.Minimized;return Task.CompletedTask;});Hit(x+w-130,y+5,60,44,()=>{WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;return Task.CompletedTask;});Hit(x+w-70,y+5,65,44,()=>{Close();return Task.CompletedTask;});
  if(notice.Parent is Panel p)p.Children.Remove(notice);notice.Text="";notice.FontSize=13;notice.Margin=new(0);Put(notice,x+390,y+h-30,w-430,28);
 }
 void Hit(double x,double y,double w,double h,Func<Task> run){var button=Button("",run);button.Padding=new(0);button.MinHeight=0;button.Background=Brushes.Transparent;button.BorderBrush=Brushes.Transparent;button.ToolTip=null;Put(button,x,y,w,h);}

 TextBox Field(double x,double y,double w,double h,string value="",bool cover=false){var fill=Surface(x,y+3,w);var box=new TextBox{Text=value,FontSize=h>=36?24:19,VerticalContentAlignment=VerticalAlignment.Center,Padding=new(7,0,7,0),Foreground=C("#FFF0DC"),BorderBrush=Brushes.Transparent,Background=cover||value.Length>0?fill:Brushes.Transparent};box.TextChanged+=(_,_)=>box.Background=cover||box.Text.Length>0||box.IsKeyboardFocusWithin?fill:Brushes.Transparent;box.GotKeyboardFocus+=(_,_)=>box.Background=fill;box.LostKeyboardFocus+=(_,_)=>{if(!cover&&box.Text.Length==0)box.Background=Brushes.Transparent;};Put(box,x,y,w,h);return box;}
 Func<string> Secret(double x,double y,double w,double h){var entry=new PasswordEntry(h>=36?24:19,Surface(x+20,y+3,w-20));Put(entry,x,y,w+32,h);return()=>entry.Value;}

 void Live(string text,double x,double y,double w,double h,int size=16){var label=Text(text,size);label.Background=Surface(x,y-5,w);Put(label,x,y,w,h);}
 void BrandLine(string text,double x,double y,double width,double height,int size=20){var label=Text(text,size,"#FFD28D",true);label.VerticalAlignment=VerticalAlignment.Center;Put(new Border{CornerRadius=new(0),Padding=new(12,3,12,3),Background=Brushes.Transparent,Child=label},x,y,width,height);}
 void SignIn(){holiday=false;Skin("normal-signin.png",39,44,1373,986);BrandLine("ROBLOX CHEAT",519,145,680,34,21);BrandLine("ESP  ·  MOVEMENT  ·  AIMBOT",519,278,800,53,21);BrandLine("YOUR ROBLOX EXPERIENCE, SIMPLIFIED",88,692,330,34,16);var address=Field(555,430,736,43,email);var pass=Secret(555,563,696,40);Hit(545,653,755,72,async()=>{email=address.Text.Trim();api.Accept(await api.Request("/auth/v1/token?grant_type=password",new{email,password=pass()}));api.Save();await Account();});Hit(545,746,755,70,()=>{Signup();return Task.CompletedTask;});Hit(793,838,270,47,async()=>{email=address.Text.Trim();flow="recovery";await api.Request("/auth/v1/recover",new{email});Verify();});}
 void Activation(bool offer){holiday=false;Skin(offer?"holiday-offer.png":"normal-license.png",39,42,1373,987);BrandLine("ACTIVATE YOUR LATTE ACCESS",460,135,625,34,20);var key=Field(389,offer?462:572,625,41);key.MaxLength=128;Hit(1015,offer?455:565,50,55,()=>{if(Clipboard.ContainsText())key.Text=Clipboard.GetText().Trim()[..Math.Min(128,Clipboard.GetText().Trim().Length)];return Task.CompletedTask;});Hit(380,offer?528:661,690,75,async()=>{await api.Action("redeem",key.Text.Trim());await Account();});Hit(565,offer?644:821,321,62,()=>{notice.Text="Contact Latte to purchase a manual license key.";return Task.CompletedTask;});if(offer){Hit(539,854,370,56,async()=>{await api.Action("claim");await Account();});Live("Free until 1 January 2027 · Sydney time",543,916,460,25,13);}var signout=Button("Sign out",Logout);signout.Padding=new(14,8,14,8);Put(signout,1200,112,160,42);}
 void AccountPage(){MinWidth=960;MinHeight=700;Width=Math.Min(1180,SystemParameters.WorkArea.Width-64);Height=Math.Min(940,SystemParameters.WorkArea.Height-64);LegacyAccountPage();}
 void RasterAccountPage(){holiday=state?["entitlement"]?.ToString()=="holiday";Skin(holiday?"holiday-account.png":"normal-account.png",holiday?32:33,holiday?29:35,1382,1001);BrandLine("YOUR LATTE ACCOUNT",holiday?405:440,holiday?104:116,640,29,17);
  var name=Field(holiday?755:741,holiday?440:304,holiday?382:375,26,username,true);var address=Field(holiday?755:741,holiday?495:378,holiday?382:375,26,api.Email??email,true);address.IsReadOnly=true;
  Hit(holiday?1178:1160,holiday?454:325,207,54,async()=>{username=name.Text.Trim();await api.Request("/auth/v1/user",new{data=new{display_name=username}},HttpMethod.Put,true);notice.Text="Profile saved";});
  var old=Secret(holiday?755:741,holiday?576:482,holiday?350:335,24);var pass=Secret(holiday?755:741,holiday?629:542,holiday?350:335,24);var confirm=Secret(holiday?755:741,holiday?681:602,holiday?350:335,24);
  Hit(holiday?1178:1160,holiday?615:521,207,54,async()=>{ValidatePassword(pass(),confirm());api.Accept(await api.Request("/auth/v1/token?grant_type=password",new{email=api.Email,password=old()}));api.Save();await api.Request("/auth/v1/user",new{password=pass()},HttpMethod.Put,true);notice.Text="Password updated";});
  Hit(holiday?1176:1148,holiday?749:698,229,53,async()=>{await api.Action("device");await Account();});Live(DeviceDate(state?["next_change"]?.ToString()),holiday?772:747,holiday?790:744,380,25,12);
  var versionPath=Path.Combine(Installer.AppDir,"version.txt");var statusText=Text("Installed version: "+(File.Exists(versionPath)?File.ReadAllText(versionPath).Trim():"—")+"       |       "+(File.Exists(Installer.Exe)?"✓ Installed":"Not installed"),16);statusText.VerticalAlignment=VerticalAlignment.Center;Put(new Border{Background=new LinearGradientBrush(System.Windows.Media.Color.FromRgb(45,28,17),System.Windows.Media.Color.FromRgb(31,19,12),0),Padding=new(8,0,0,0),Child=statusText},772,holiday?832:811,575,44);
  Hit(holiday?744:751,holiday?893:898,318,56,Install);Hit(holiday?1078:1094,holiday?893:898,273,56,Uninstall);
  if(holiday){serverTime=DateTimeOffset.Parse(state!["server_now"]!.ToString());deadline=DateTimeOffset.Parse(state["expires_at"]!.ToString());elapsed.Restart();int i=0;foreach(var x in new[]{878,959,1040,1121}){var d=Text("00",29,"#FFE3A9",true);d.TextAlignment=TextAlignment.Center;d.Background=C("#432108");Put(d,x,300,61,34);digits.Add(d);i++;}TickCountdown();clock.Start();}
  var signout=Button("Sign out",Logout);signout.Padding=new(14,8,14,8);Put(signout,88,970,250,44);
 }
}
