from pathlib import Path
p=Path(r'C:/Users/Jayden Pan/Latte - Codex/launcher/LauncherWindow.cs');s=p.read_text(encoding='utf-8-sig')
s=s.replace('new Int32Rect(1146,195,255,830)','new Int32Rect(1146,195,255,535)')
s=s.replace('Height=compact?30:50','Height=compact?36:50').replace('new(){Width=new(155)}','new(){Width=new(190)}')
s=s.replace('FontSize=compact?14:19','FontSize=compact?13:19')
s=s.replace('Text="Change available: "+next','Text="Change available: "+next')
a=s.index(' void Activation(){');b=s.index(' void Page(',a)
s=s[:a]+''' void Activation(){Page("Verify your license key");root.ColumnDefinitions[0].Width=new(0);panel.MaxWidth=740;panel.HorizontalAlignment=HorizontalAlignment.Center;heading.TextAlignment=TextAlignment.Center;
 Note("Enter your license key to activate Latte and unlock full access.");
 var parent=form;var card=new StackPanel{Margin=new(32)};form.Children.Add(new Border{CornerRadius=new(24),BorderBrush=B("#CE8B4B"),BorderThickness=new(1),Margin=new(0,20,0,0),Background=(Brush)Resources["Glass"],Child=card});form=card;
 card.Children.Add(new TextBlock{Text="\\uE8D7",FontFamily=new("Segoe MDL2 Assets"),FontSize=72,Foreground=B("#FFCE7E"),HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,0,0,26)});
 var key=Input("License key");Button("Verify & Activate",async()=>{await api.Action("redeem",key.Text.Trim());await Account();},true);Note("One attempt per minute. Enter the key supplied with your purchase.");
 Button("Get a license",()=>{message.Text="License purchases have not been connected yet. Contact Latte support for a key.";return Task.CompletedTask;});form=parent;Button("Sign out",Logout);
 }
''' +s[b:]
s=s.replace('void Page(string title){','void Page(string title){heading.TextAlignment=TextAlignment.Left;')
s=s.replace('Note("Change available: "+next);Button("Remember this device"','Note("Next device change: "+next);Button("Use this device"')
s=s.replace('Button("Download / Reinstall"','Button("Download / Reinstall"')
s=s.replace('Note(api.Email??(preview?"jayden_pan@example.com":email));','var address=Input("Email address",api.Email??(preview?"jayden_pan@example.com":email));address.IsReadOnly=true;')
s=s.replace('Note(System.IO.File.Exists(Installer.Exe)?"Status: Installed":"Status: Not installed");','Note(System.IO.File.Exists(Installer.Exe)?"Status: Installed":"Status: Not installed");')
# Keep the account screen within its default height using more horizontal space.
s=s.replace('root.ColumnDefinitions[0].Width=new(300);','root.ColumnDefinitions[0].Width=new(title=="Manage your account"?270:370);')
s=s.replace('Height=810','Height=850')
p.write_text(s,encoding='utf-8-sig')
t=p.parent/'LauncherTheme.xaml';x=t.read_text();x=x.replace('EndPoint=".2,1"','EndPoint="0,1"');t.write_text(x)
