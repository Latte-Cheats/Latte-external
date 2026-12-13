using System;
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;

namespace Latte.Modules;

internal static class EspDrawing
{
    internal static void Draw(DrawingContext dc,ControlSettings settings,GameFrame? frame,double width,double height,double dpi)
    {
        if(frame==null||!settings.Toggle("esp.enabled"))return;
        if(settings.Toggle("esp.items")&&frame.Scene!=null)
            foreach(var item in frame.Scene.Items)
            {
                float meters=Vector3.Distance(frame.Local.Position,item.Position)*.28f;
                if(meters>settings.Number("esp.range")||!GameState.Project(item.Position,frame.ViewProjection,width,height,out var screen)
                    ||screen.X<0||screen.Y<0||screen.X>width||screen.Y>height)continue;
                var brush=new SolidColorBrush(Palette("Mint"));
                dc.DrawEllipse(null,new Pen(brush,1.5),new Point(screen.X,screen.Y),4,4);
                var text=new FormattedText($"{item.Name} · {meters:0} m",CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),12,brush,dpi);
                dc.DrawText(text,new Point(screen.X-text.Width/2,screen.Y+7));
            }
        if(!settings.Toggle("esp.players"))return;
        bool teamOn=settings.Toggle("esp.team.on"),outline=settings.Toggle("esp.outline");
        bool chams=settings.Toggle("esp.chams"),tracers=settings.Toggle("esp.tracers"),head=settings.Toggle("esp.head");
        double cx=width/2,cy=height;   // tracer origin: bottom-center of the screen
        foreach(var avatar in frame.Others)
        {
            if(avatar.Health<=0)continue;
            bool teammate=Targeting.Teammate(frame,avatar);
            if(teammate&&!teamOn)continue;   // Team-members toggle: skip teammates entirely when off
            float meters=Vector3.Distance(frame.Local.Position,avatar.Position)*.28f;
            if(meters>settings.Number("esp.range"))continue;
            if(!GameState.Project(avatar.Head+new Vector3(0,.8f,0),frame.ViewProjection,width,height,out var top)
                ||!GameState.Project(avatar.Position-new Vector3(0,3.2f,0),frame.ViewProjection,width,height,out var bottom))continue;
            double boxHeight=Math.Abs(bottom.Y-top.Y);if(boxHeight<3||boxHeight>height*3)continue;
            double boxWidth=boxHeight*.5,x=top.X-boxWidth/2,y=Math.Min(top.Y,bottom.Y);
            var color=Palette(settings.Text(teammate?"esp.team":"esp.enemy"));
            var brush=new SolidColorBrush(color);var pen=new Pen(brush,1.5);
            var bounds=new Rect(x,y,boxWidth,boxHeight);
            // Chams (external approximation): a translucent filled overlay in the player's color. True shader-level
            // chams need an internal DLL - we don't inject. This renders a wall-visible silhouette inside the box
            // which is the closest an overlay can get. The 70-alpha fill is heavy enough to stand out against most
            // walls without wiping the ESP box edges.
            if(chams)dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70,color.R,color.G,color.B)),null,bounds);
            if(settings.Toggle("esp.box"))
            {
                string style=settings.Text("esp.style");
                if(style=="Filled")dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40,color.R,color.G,color.B)),pen,bounds);
                else if(style=="Full")dc.DrawRectangle(null,pen,bounds);
                else
                    foreach(var corner in new[]{new Point(x,y),new Point(x+boxWidth,y),new Point(x,y+boxHeight),new Point(x+boxWidth,y+boxHeight)})
                    {
                        double dx=corner.X==x?1:-1,dy=corner.Y==y?1:-1;
                        dc.DrawLine(pen,corner,new Point(corner.X+dx*boxWidth*.28,corner.Y));
                        dc.DrawLine(pen,corner,new Point(corner.X,corner.Y+dy*boxHeight*.18));
                    }
            }
            if(settings.Toggle("esp.health"))
            {
                double fraction=Math.Clamp(avatar.Health/avatar.MaxHealth,0,1);
                dc.DrawRectangle(Brushes.Black,null,new Rect(x-7,y,4,boxHeight));
                dc.DrawRectangle(Brushes.LightGreen,null,new Rect(x-6,y+boxHeight*(1-fraction),2,boxHeight*fraction));
            }
            // Tracer: thin line from the bottom-center of the screen up to the player's head. Draws under the box so
            // the box can draw on top. Alpha-reduced from the main color so the screen isn't covered in bright lines
            // when a lobby is full.
            if(tracers)
            {
                var tracer=new Pen(new SolidColorBrush(Color.FromArgb(170,color.R,color.G,color.B)),1.2);
                dc.DrawLine(tracer,new Point(cx,cy-2),new Point(top.X,Math.Max(top.Y,y)));
            }
            // Head dot: filled circle at the projected head position. Radius scales with distance so distant players
            // still get a visible marker.
            if(head&&GameState.Project(avatar.Head,frame.ViewProjection,width,height,out var hp))
            {
                double radius=Math.Max(2,Math.Min(5,80/Math.Max(meters,1)));
                dc.DrawEllipse(brush,null,new Point(hp.X,hp.Y),radius,radius);
            }
            // Look direction: 3-stud line projected from the head along the HRP's forward basis so the user can see
            // where each enemy is facing before they turn. Length is fixed in world space so distant players get a
            // shorter visual line, matching perspective. Forward==default when the rotation read failed; we silently
            // skip in that case rather than draw garbage.
            if(settings.Toggle("esp.look")&&avatar.Forward!=default
                &&GameState.Project(avatar.Head,frame.ViewProjection,width,height,out var lookA)
                &&GameState.Project(avatar.Head+avatar.Forward*3,frame.ViewProjection,width,height,out var lookB))
            {
                var lookPen=new Pen(new SolidColorBrush(Color.FromArgb(210,color.R,color.G,color.B)),1.6);
                dc.DrawLine(lookPen,new Point(lookA.X,lookA.Y),new Point(lookB.X,lookB.Y));
            }
            void Text(string text,double textY)
            {
                var formatted=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),12,brush,dpi);
                var at=new Point(top.X-formatted.Width/2,textY);
                if(outline)
                {
                    var geom=formatted.BuildGeometry(at);
                    dc.DrawGeometry(null,new Pen(Brushes.Black,2.5){LineJoin=PenLineJoin.Round},geom);
                }
                dc.DrawText(formatted,at);
            }
            if(settings.Toggle("esp.names"))Text(avatar.Name,y-18);
            if(settings.Toggle("esp.distance"))Text($"{meters:0} m",y+boxHeight+3);
            if(settings.Toggle("esp.skeleton")&&avatar.Bones!=null)
            {
                var links=new[]{("Head","UpperTorso"),("UpperTorso","LowerTorso"),("LowerTorso","HumanoidRootPart"),
                    ("UpperTorso","LeftUpperArm"),("LeftUpperArm","LeftLowerArm"),("LeftLowerArm","LeftHand"),
                    ("UpperTorso","RightUpperArm"),("RightUpperArm","RightLowerArm"),("RightLowerArm","RightHand"),
                    ("LowerTorso","LeftUpperLeg"),("LeftUpperLeg","LeftLowerLeg"),("LeftLowerLeg","LeftFoot"),
                    ("LowerTorso","RightUpperLeg"),("RightUpperLeg","RightLowerLeg"),("RightLowerLeg","RightFoot"),
                    ("Head","Torso"),("Torso","Left Arm"),("Torso","Right Arm"),("Torso","Left Leg"),("Torso","Right Leg")};
                foreach(var (a,b) in links)
                    if(avatar.Bones.TryGetValue(a,out var from)&&avatar.Bones.TryGetValue(b,out var to)
                        &&GameState.Project(from,frame.ViewProjection,width,height,out var start)&&GameState.Project(to,frame.ViewProjection,width,height,out var end))
                        dc.DrawLine(pen,new Point(start.X,start.Y),new Point(end.X,end.Y));
            }
        }
    }
    internal static Color Palette(string name)=>name switch
    {
        "Mint"=>Color.FromRgb(146,232,172),"Copper"=>Color.FromRgb(234,159,87),
        "Lavender"=>Color.FromRgb(192,163,255),"Cream"=>Color.FromRgb(255,229,174),_=>Color.FromRgb(255,121,121)
    };
}
