using System;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace Latte;

// User-supplied GLB, baked with its authored skin pose into a local WPF 3D preview.
public sealed class CharacterPreview : Grid
{
    readonly Viewport3D viewport = new();
    readonly Canvas hud = new() { IsHitTestVisible=false };
    readonly Model3DGroup avatar = new();
    readonly AxisAngleRotation3D rotation = new(new Vector3D(0,1,0),-18);
    readonly OrthographicCamera camera = new(new Point3D(0,3.6,12),new Vector3D(0,-.5,-12),new Vector3D(0,1,0),9.2);
    Func<string,string,string> setting;
    Point? drag;
    double zoomFactor=1;
    double ViewWidth=>ActualWidth>0?ActualWidth:326;
    double ViewHeight=>ActualHeight>0?ActualHeight:292;
    public CharacterPreview(Func<string,string,string> setting)
    {
        this.setting=setting; Width=326;Height=292;ClipToBounds=true;
        Background=new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#604127"),(Color)ColorConverter.ConvertFromString("#100D0A"));
        viewport.Camera=camera;Children.Add(viewport);Children.Add(hud);
        var scene=new Model3DGroup();scene.Children.Add(new AmbientLight(System.Windows.Media.Color.FromRgb(100,90,80)));scene.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-2,-3,-5)));scene.Children.Add(new DirectionalLight(System.Windows.Media.Color.FromRgb(230,153,87),new Vector3D(3,-1,2)));
        avatar.Transform=new RotateTransform3D(rotation);scene.Children.Add(avatar);
        LoadSuppliedModel(avatar);
        Cylinder(scene,0,-.12,0,2.7,.09,"#40291B");
        var ring=new MeshGeometry3D();for(int i=0;i<96;i++){double a=i*Math.PI/48;ring.Positions.Add(new Point3D(Math.Cos(a)*2.55,-.06,Math.Sin(a)*2.55));ring.Positions.Add(new Point3D(Math.Cos(a)*2.59,-.06,Math.Sin(a)*2.59));}for(int i=0;i<96;i++){int a=i*2,b=((i+1)%96)*2;foreach(int n in new[]{a,b,b+1,a,b+1,a+1})ring.TriangleIndices.Add(n);}var glow=new EmissiveMaterial(MenuWindow.Color("#FFD1A0"));scene.Children.Add(new GeometryModel3D(ring,glow){BackMaterial=glow});
        viewport.Children.Add(new ModelVisual3D {Content=scene});
        MouseLeftButtonDown+=(_,e)=>{drag=e.GetPosition(this);CaptureMouse();};
        MouseMove+=(_,e)=>{if(drag is Point previous){var p=e.GetPosition(this);rotation.Angle+=(p.X-previous.X)*.7;drag=p;Refresh();}};
        MouseLeftButtonUp+=(_,_)=>{drag=null;ReleaseMouseCapture();};LostMouseCapture+=(_,_)=>drag=null;
        MouseWheel+=(_,e)=>{Zoom(e.Delta>0?.9:1.1);e.Handled=true;};SizeChanged+=(_,_)=>Refresh();
        ToolTip="Drag to rotate · scroll to zoom";Refresh();
    }
    static void LoadSuppliedModel(Model3DGroup group)
    {
        using var data=Application.GetResourceStream(new Uri("pack://application:,,,/Latte;component/assets/preview/model.json")).Stream;
        using var doc=JsonDocument.Parse(data);
        var bitmap=new BitmapImage(new Uri("pack://application:,,,/Latte;component/assets/preview/diffuse.png"));
        var material=new DiffuseMaterial(new ImageBrush(bitmap){Stretch=Stretch.Fill,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,1,1),TileMode=TileMode.Tile});
        foreach(var source in doc.RootElement.GetProperty("meshes").EnumerateArray())
        {
            var geometry=new MeshGeometry3D();var positions=source.GetProperty("positions");var normals=source.GetProperty("normals");var uv=source.GetProperty("uv");
            for(int i=0;i<positions.GetArrayLength();i+=3)geometry.Positions.Add(new Point3D(positions[i].GetDouble(),positions[i+1].GetDouble(),positions[i+2].GetDouble()));
            for(int i=0;i<normals.GetArrayLength();i+=3)geometry.Normals.Add(new Vector3D(normals[i].GetDouble(),normals[i+1].GetDouble(),normals[i+2].GetDouble()));
            for(int i=0;i<uv.GetArrayLength();i+=2)geometry.TextureCoordinates.Add(new Point(uv[i].GetDouble(),uv[i+1].GetDouble()));
            foreach(var index in source.GetProperty("indices").EnumerateArray())geometry.TriangleIndices.Add(index.GetInt32());
            geometry.Freeze();group.Children.Add(new GeometryModel3D(geometry,material){BackMaterial=material});
        }
    }
    static void Cylinder(Model3DGroup group,double x,double y,double z,double r,double height,string color)
    {
        var mesh=new MeshGeometry3D();for(int i=0;i<32;i++){double a=i*Math.PI/16;mesh.Positions.Add(new Point3D(x+r*Math.Cos(a),y-height/2,z+r*Math.Sin(a)));mesh.Positions.Add(new Point3D(x+r*Math.Cos(a),y+height/2,z+r*Math.Sin(a)));}
        mesh.Positions.Add(new Point3D(x,y-height/2,z));mesh.Positions.Add(new Point3D(x,y+height/2,z));for(int i=0;i<32;i++){int a=i*2,b=((i+1)%32)*2;foreach(int n in new[]{a,b,b+1,a,b+1,a+1,64,b,a,65,a+1,b+1})mesh.TriangleIndices.Add(n);}
        var mat=new DiffuseMaterial(MenuWindow.Color(color));group.Children.Add(new GeometryModel3D(mesh,mat){BackMaterial=mat});
    }
    public void Reset(){rotation.Angle=-18;zoomFactor=1;Refresh();}
    public void Rotate(){rotation.Angle+=30;Refresh();}
    public void Zoom(double factor){zoomFactor=Math.Clamp(zoomFactor*factor,.75,1.8);Refresh();}
    bool On(string key,bool fallback=false)=>bool.TryParse(setting(key,fallback.ToString()),out var value)&&value;
    Point Project(Point3D point)
    {
        point=avatar.Transform.Transform(point);var forward=camera.LookDirection;forward.Normalize();var right=Vector3D.CrossProduct(forward,camera.UpDirection);right.Normalize();var up=Vector3D.CrossProduct(right,forward);var delta=point-camera.Position;double scale=ViewWidth/camera.Width;return new Point(ViewWidth/2+Vector3D.DotProduct(delta,right)*scale,ViewHeight/2-Vector3D.DotProduct(delta,up)*scale);
    }
    public void Refresh()
    {
        camera.Width=7.5*zoomFactor*ViewWidth/ViewHeight;
        hud.Children.Clear();string selected=setting("esp.enemy","Rose");var color=MenuWindow.Color(selected switch {"Mint"=>"#90E4B7","Cream"=>"#FFE5AE","Copper"=>"#F6AB65","Lavender"=>"#C2A7FF",_=>"#FF8D87"});
        void Line(Point a,Point b,Brush brush,double weight=1.4){hud.Children.Add(new Line {X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,Stroke=brush,StrokeThickness=weight});}
        void Text(string s,double x,double y,Brush brush,double size=11){var t=new TextBlock{Text=s,Foreground=brush,FontSize=size,FontFamily=new FontFamily("Segoe UI"),Background=MenuWindow.Color("#A00C0907")};Canvas.SetLeft(t,x);Canvas.SetTop(t,y);hud.Children.Add(t);}
        Text("LOCAL ENEMY PREVIEW",9,8,MenuWindow.Color("#E4BD89"),9);
        Text("Drag to rotate · scroll to zoom",80,23,MenuWindow.Color("#C7AD92"),9);
        if(!On("esp.enabled",true)||!On("esp.players",true))return;
        var points=new List<Point>();foreach(double x in new[]{-2.05,2.05})foreach(double y in new[]{0.0,5.7})foreach(double z in new[]{-.9,.9})points.Add(Project(new Point3D(x,y,z)));
        double left=double.MaxValue,top=double.MaxValue,right=double.MinValue,bottom=double.MinValue;foreach(var p in points){left=Math.Min(left,p.X);right=Math.Max(right,p.X);top=Math.Min(top,p.Y);bottom=Math.Max(bottom,p.Y);}
        if(On("esp.box",true)){
            string style=setting("esp.style","Corner");if(style=="Corner"){foreach(var c in new[]{(left,top,1,1),(right,top,-1,1),(left,bottom,1,-1),(right,bottom,-1,-1)}){Line(new Point(c.Item1,c.Item2),new Point(c.Item1+c.Item3*16,c.Item2),color);Line(new Point(c.Item1,c.Item2),new Point(c.Item1,c.Item2+c.Item4*16),color);}}
            else {var rectangle=new Rectangle{Width=right-left,Height=bottom-top,Stroke=color,StrokeThickness=1.4,Fill=style=="Filled"?new SolidColorBrush(System.Windows.Media.Color.FromArgb(28,255,140,130)):Brushes.Transparent};Canvas.SetLeft(rectangle,left);Canvas.SetTop(rectangle,top);hud.Children.Add(rectangle);}}
        if(On("esp.names",true))Text("Enemy_01",ViewWidth/2-29,top-17,color);
        if(On("esp.health",true)){Line(new Point(left-7,bottom),new Point(left-7,top),MenuWindow.Color("#372B25"),4);Line(new Point(left-7,bottom),new Point(left-7,top+(bottom-top)*.18),MenuWindow.Color("#A2D894"),3);Text("82",left-25,top,MenuWindow.Color("#A2D894"),9);}
        if(On("esp.skeleton")){foreach(var (a,b) in new[]{(new Point3D(0,4.7,.9),new Point3D(0,3.8,.6)),(new Point3D(-1.5,3.8,.6),new Point3D(1.5,3.8,.6)),(new Point3D(0,3.8,.6),new Point3D(0,2,.6)),(new Point3D(-1.5,3.8,.6),new Point3D(-1.5,2.1,.6)),(new Point3D(1.5,3.8,.6),new Point3D(1.5,2.1,.6)),(new Point3D(0,2,.6),new Point3D(-.5,.3,.6)),(new Point3D(0,2,.6),new Point3D(.5,.3,.6))})Line(Project(a),Project(b),color,1.7);}
        if(On("esp.distance"))Text("42 m",ViewWidth/2-12,bottom+3,color);
        if(On("esp.weapons",true))Text("Unarmed",ViewWidth/2-24,bottom+(On("esp.distance")?17:3),color,10);
    }
}
