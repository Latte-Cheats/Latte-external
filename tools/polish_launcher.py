from pathlib import Path
import shutil
p=Path(r'C:/Users/Jayden Pan/Latte - Codex')
f=p/'launcher/LauncherWindow.cs';s=f.read_text(encoding='utf-8-sig')
s=s.replace('body.Children.Add(art);','''// Use only an empty background strip from the supplied artwork; controls remain native.
  var backgroundPhoto=new BitmapImage(new Uri("pack://application:,,,/LatteLauncher;component/Assets/activation-reference.png"));
  body.Background=new ImageBrush(new CroppedBitmap(backgroundPhoto,new Int32Rect(1146,195,255,830)))){Stretch=Stretch.Fill};'''.replace('830))))','830)))'))
s=s.replace('var rail=new Grid{Background=Gradient("#160F0B","#382015")};','var rail=new Grid{Background=new ImageBrush(new CroppedBitmap(new BitmapImage(new Uri("pack://application:,,,/LatteLauncher;component/Assets/reference.png")),new Int32Rect(44,112,55,905))){Stretch=Stretch.Fill}};')
s=s.replace('Opacity=.7,IsHitTestVisible=false','Opacity=.9,OpacityMask=new LinearGradientBrush(new GradientStopCollection{new GradientStop(Colors.Transparent,0),new GradientStop(Colors.White,.2),new GradientStop(Colors.White,.8),new GradientStop(Colors.Transparent,1)},new Point(0,0),new Point(1,0)),IsHitTestVisible=false')
s=s.replace('var t=new TextBox{Text=value,','var t=new TextBox{Height=compact?30:50,FontSize=16,Text=value,')
s=s.replace('var p=new PasswordBox{Padding=', 'var p=new PasswordBox{Height=compact?30:50,FontSize=16,Padding=')
s=s.replace('Padding=new(compact?7:14)','Padding=new(compact?5:12)')
s=s.replace('HorizontalContentAlignment=HorizontalAlignment.Center,Background=', 'FontSize=compact?14:19,HorizontalContentAlignment=HorizontalAlignment.Center,Background=')
s=s.replace('Margin=new(0,7,0,0),HorizontalContentAlignment', 'Margin=new(0,compact?7:16,0,0),HorizontalContentAlignment')
s=s.replace('form=inner;build();form=parent;', '''form=inner;build();form=parent;
  row.ColumnDefinitions.Add(new(){Width=new(155)});var actions=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(16,0,0,0)};Grid.SetColumn(actions,2);row.Children.Add(actions);
  foreach(var button in inner.Children.OfType<Button>().ToArray()){inner.Children.Remove(button);actions.Children.Add(button);}
''')
s=s.replace('Page("Manage your account");','Page("Manage your account");side.Children[1].Visibility=Visibility.Collapsed;side.Children[2].Visibility=Visibility.Collapsed;side.Children[3].Visibility=Visibility.Collapsed;side.Children[5].Visibility=Visibility.Collapsed;')
s=s.replace('compact=title=="Manage your account";', 'compact=title=="Manage your account";foreach(UIElement child in side.Children)child.Visibility=Visibility.Visible;')
s=s.replace('void Activation(){Page("Verify your license key");', '''void Activation(){Page("Verify your license key");root.ColumnDefinitions[0].Width=new(0);panel.MaxWidth=740;panel.HorizontalAlignment=HorizontalAlignment.Center;''')
s=s.replace('void Page(string title){', 'void Page(string title){root.ColumnDefinitions[0].Width=new(300);panel.MaxWidth=double.PositiveInfinity;panel.HorizontalAlignment=HorizontalAlignment.Stretch;')
s=s.replace('heading.FontSize=compact?30:38','heading.FontSize=compact?32:42')
f.write_text(s,encoding='utf-8-sig')
shutil.copyfile(r'C:/Users/Jayden Pan/AppData/Local/Temp/codex-clipboard-ea55e209-f58f-4a98-9d8a-02c3c55b1332.png',p/'launcher/Assets/activation-reference.png')
proj=p/'launcher/LatteLauncher.csproj';t=proj.read_text();t=t.replace('</ItemGroup>','<Resource Include="Assets/activation-reference.png" /></ItemGroup>');proj.write_text(t)
