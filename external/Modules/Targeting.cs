using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Latte.Modules;

[StructLayout(LayoutKind.Sequential)]
internal struct Rotation9
{
    internal float M11,M12,M13,M21,M22,M23,M31,M32,M33;
    internal Matrix4x4 Matrix()=>new(M11,M12,M13,0,M21,M22,M23,0,M31,M32,M33,0,0,0,0,1);
    internal static Rotation9 LookAt(Vector3 eye,Vector3 target)
    {
        var forward=target-eye;
        if(!GameState.Finite(forward)||forward.LengthSquared()<1e-8f)throw new ArgumentException("Invalid aim direction");
        forward=Vector3.Normalize(forward);
        var reference=Math.Abs(Vector3.Dot(forward,Vector3.UnitY))>.999f?Vector3.UnitZ:Vector3.UnitY;
        var right=Vector3.Normalize(Vector3.Cross(forward,reference));
        var up=Vector3.Normalize(Vector3.Cross(right,forward));var back=-forward;
        return new(){M11=right.X,M12=up.X,M13=back.X,M21=right.Y,M22=up.Y,M23=back.Y,M31=right.Z,M32=up.Z,M33=back.Z};
    }
}

internal static class Targeting
{
    internal static Vector3 Point(Avatar avatar,string bone,Matrix4x4 view,double width,double height)
    {
        var torso=avatar.Bones!=null&&avatar.Bones.TryGetValue("UpperTorso",out var upper)?upper:
            avatar.Bones!=null&&avatar.Bones.TryGetValue("Torso",out var classic)?classic:avatar.Position;
        if(bone=="Torso")return torso;
        if(bone!="Nearest")return avatar.Head;
        var center=new Vector2((float)width/2,(float)height/2);
        float Distance(Vector3 p)=>GameState.Project(p,view,width,height,out var s)?Vector2.DistanceSquared(s,center):float.PositiveInfinity;
        var best=avatar.Head;var nearest=Distance(best);
        if(avatar.Bones!=null)
            foreach(var pair in avatar.Bones)
            {
                if(pair.Key is not ("Head" or "UpperTorso" or "Torso" or "LowerTorso" or "HumanoidRootPart"))continue;
                float distance=Distance(pair.Value);if(distance<nearest){nearest=distance;best=pair.Value;}
            }
        else if(Distance(torso)<nearest)best=torso;
        return best;
    }
    internal static Avatar? Select(GameFrame frame,double width,double height,double radius,bool teamCheck,string bone,ulong sticky=0,Func<Avatar,Vector3,bool>? accept=null)
    {
        Avatar? best=null;double nearest=radius*radius;
        foreach(var other in frame.Others)
        {
            if(other.Health<=0||teamCheck&&frame.Local.Team!=0&&other.Team==frame.Local.Team)continue;
            var point=Point(other,bone,frame.ViewProjection,width,height);
            if(accept!=null&&!accept(other,point))continue;
            if(!GameState.Project(point,frame.ViewProjection,width,height,out var screen))continue;
            double distance=Vector2.DistanceSquared(screen,new Vector2((float)width/2,(float)height/2));
            if(distance>radius*radius)continue;
            if(other.Player==sticky)return other;
            if(distance<=nearest){nearest=distance;best=other;}
        }
        return best;
    }
    internal static Avatar? UnderCrosshair(GameFrame frame,double width,double height,bool teamCheck,Func<Avatar,bool>? accept=null)
    {
        Avatar? target=null;float distance=float.PositiveInfinity;
        foreach(var avatar in frame.Others)
        {
            if(avatar.Health<=0||teamCheck&&frame.Local.Team!=0&&frame.Local.Team==avatar.Team)continue;
            if(accept!=null&&!accept(avatar))continue;
            if(!GameState.Project(avatar.Head+new Vector3(0,.8f,0),frame.ViewProjection,width,height,out var top)
                ||!GameState.Project(avatar.Position-new Vector3(0,3.2f,0),frame.ViewProjection,width,height,out var bottom))continue;
            float h=Math.Abs(bottom.Y-top.Y),w=h*.5f;
            if(h<3||h>height*3||Math.Abs(top.X-width/2)>w/2||height/2<Math.Min(top.Y,bottom.Y)||height/2>Math.Max(top.Y,bottom.Y))continue;
            float d=Vector3.DistanceSquared(frame.CameraPosition,avatar.Position);
            if(d<distance){distance=d;target=avatar;}
        }
        return target;
    }
    internal static Vector3 SmoothDirection(Vector3 old,Vector3 desired,double smoothing,double dt,string mode)
    {
        if(!GameState.Finite(old)||!GameState.Finite(desired)||desired.LengthSquared()<1e-8f)throw new ArgumentException("Invalid target direction");
        if(mode=="Instant"||smoothing<=0||old.LengthSquared()<1e-8f)return Vector3.Normalize(desired);
        float alpha=mode=="Linear"?(float)Math.Clamp((100-smoothing)*Math.Clamp(dt,0,.1),0,1):
            (float)(1-Math.Exp(-Math.Max(1,100-smoothing)*Math.Clamp(dt,0,.1)));
        var direction=Vector3.Lerp(Vector3.Normalize(old),Vector3.Normalize(desired),alpha);
        return direction.LengthSquared()<1e-8f?Vector3.Normalize(desired):Vector3.Normalize(direction);
    }
}
