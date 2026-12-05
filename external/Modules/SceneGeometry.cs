using System;
using System.Collections.Generic;
using System.Numerics;

namespace Latte.Modules;

internal sealed record ScenePart(ulong Instance,ulong Primitive,Vector3 Position,Vector3 Size,Matrix4x4 Rotation,
    bool Collidable,float Transparency,bool ExactBox);
internal sealed record SceneItem(ulong Instance,ulong Part,ulong Primitive,string Name,Vector3 Position);
internal sealed record ScenePrompt(ulong Instance,Vector3 Position,float Range,float Hold,int Key,bool LineOfSight,ulong Host=0);
internal sealed record SceneSnapshot(ulong Model,ulong Workspace,double Captured,bool Complete,bool HasTerrain,
    ScenePart[] Parts,SceneItem[] Items,ScenePrompt[] Prompts,string Diagnostic="")
{
    internal bool Fresh(GameFrame frame,double now)=>Model==frame.Model&&Workspace==frame.Workspace&&now>=Captured&&now-Captured<=.35;
}
internal readonly record struct SceneHit(ScenePart Part,Vector3 Point,Vector3 Normal,float Distance);

internal static class SceneGeometry
{
    internal static bool Ray(Matrix4x4 view,float x,float y,int width,int height,out Vector3 origin,out Vector3 direction)
    {
        origin=direction=default;
        if(width<=0||height<=0||!float.IsFinite(x)||!float.IsFinite(y)||x<0||y<0||x>=width||y>=height||!Matrix4x4.Invert(view,out var inverse))return false;
        inverse=Matrix4x4.Transpose(inverse);
        bool Unproject(float z,out Vector3 point)
        {
            var v=Vector4.Transform(new Vector4(2*x/width-1,1-2*y/height,z,1),inverse);
            point=default;if(!float.IsFinite(v.W)||Math.Abs(v.W)<1e-10f)return false;
            point=new Vector3(v.X,v.Y,v.Z)/v.W;return GameState.Finite(point);
        }
        // Avoid the far endpoint: reverse/infinite-Z projection can map it to infinity.
        if(!Unproject(.25f,out var a)||!Unproject(.75f,out var b))return false;
        var delta=b-a;if(delta.LengthSquared()<1e-10f)return false;
        // Select forward using the stored clip-W gradient, independent of depth ordering.
        var forward=new Vector3(view.M41,view.M42,view.M43);
        if(Vector3.Dot(delta,forward)<0)delta=-delta;
        origin=a;direction=Vector3.Normalize(delta);return GameState.Finite(direction);
    }
    internal static bool Box(ScenePart part,Vector3 origin,Vector3 direction,float maximum,out SceneHit hit)
    {
        hit=default;
        if(!GameState.Finite(origin)||!GameState.Finite(direction)||!float.IsFinite(maximum)||maximum<=0
            ||Math.Abs(direction.LengthSquared()-1)>.01f||!ValidPart(part))return false;
        var x=new Vector3(part.Rotation.M11,part.Rotation.M21,part.Rotation.M31);
        var y=new Vector3(part.Rotation.M12,part.Rotation.M22,part.Rotation.M32);
        var z=new Vector3(part.Rotation.M13,part.Rotation.M23,part.Rotation.M33);
        var relative=origin-part.Position;
        var o=new Vector3(Vector3.Dot(relative,x),Vector3.Dot(relative,y),Vector3.Dot(relative,z));
        var d=new Vector3(Vector3.Dot(direction,x),Vector3.Dot(direction,y),Vector3.Dot(direction,z));
        var half=part.Size*.5f;
        float near=0,far=maximum;Vector3 nearNormal=default,farNormal=default;
        for(int axis=0;axis<3;axis++)
        {
            float p=axis==0?o.X:axis==1?o.Y:o.Z,v=axis==0?d.X:axis==1?d.Y:d.Z,h=axis==0?half.X:axis==1?half.Y:half.Z;
            var basis=axis==0?x:axis==1?y:z;
            if(Math.Abs(v)<1e-7f){if(p<-h||p>h)return false;continue;}
            float enter=(-h-p)/v,exit=(h-p)/v;var en=-basis;var ex=basis;
            if(enter>exit){(enter,exit)=(exit,enter);(en,ex)=(ex,en);}
            if(enter>near){near=enter;nearNormal=en;}
            if(exit<far){far=exit;farNormal=ex;}
            if(near>far)return false;
        }
        bool inside=nearNormal==default;
        float distance=inside?far:near;var normal=inside?farNormal:nearNormal;
        if(distance<0||distance>maximum||normal==default)return false;
        hit=new(part,origin+direction*distance,normal,distance);return true;
    }
    internal static bool ValidPart(ScenePart part)
    {
        if(!GameState.Finite(part.Position)||!GameState.Finite(part.Size)||part.Size.X<=0||part.Size.Y<=0||part.Size.Z<=0
            ||part.Size.X>100000||part.Size.Y>100000||part.Size.Z>100000||!float.IsFinite(part.Transparency)||part.Transparency is <0 or >1)return false;
        return GameState.ValidRotation(part.Rotation);
    }
    internal static SceneHit? Cast(SceneSnapshot scene,Vector3 origin,Vector3 direction,float maximum,bool collisionOnly,ulong ignore=0)
    {
        SceneHit? best=null;
        foreach(var part in scene.Parts)
        {
            if(part.Instance==ignore)continue;
            if(collisionOnly?!part.Collidable:part.Transparency>=.95f)continue;
            if(Box(part,origin,direction,best?.Distance??maximum,out var hit))best=hit;
        }
        return best;
    }
    internal static bool Visible(SceneSnapshot scene,Vector3 origin,Vector3 target,ulong ignore=0)
    {
        if(!scene.Complete||!GameState.Finite(origin)||!GameState.Finite(target))return false;
        var delta=target-origin;float distance=delta.Length();
        return distance>.02f&&Cast(scene,origin,delta/distance,Math.Max(.001f,distance-.1f),false,ignore)==null;
    }
    internal static bool Landing(SceneSnapshot scene,SceneHit hit,Vector3 avatarSize,out Vector3 destination)
    {
        destination=default;
        // Bounding surfaces of meshes/unions are not their physical triangles.
        if(!scene.Complete||!hit.Part.ExactBox||hit.Normal.Y<.65f||!GameState.Finite(avatarSize)||avatarSize.Y<=0)return false;
        destination=hit.Point+Vector3.UnitY*(avatarSize.Y*.5f+.15f);
        foreach(var part in scene.Parts)
        {
            if(!part.Collidable||part.Instance==hit.Part.Instance)continue;
            // Conservative clearance: transformed world AABB expanded by the avatar half-size.
            var extent=WorldExtent(part)+avatarSize*.5f;
            var difference=Vector3.Abs(destination-part.Position);
            if(difference.X<extent.X&&difference.Y<extent.Y&&difference.Z<extent.Z)return false;
        }
        return GameState.Finite(destination);
    }
    internal static Vector3 WorldExtent(ScenePart part)
    {
        var r=part.Rotation;var s=part.Size*.5f;
        return new Vector3(Math.Abs(r.M11)*s.X+Math.Abs(r.M12)*s.Y+Math.Abs(r.M13)*s.Z,
            Math.Abs(r.M21)*s.X+Math.Abs(r.M22)*s.Y+Math.Abs(r.M23)*s.Z,
            Math.Abs(r.M31)*s.X+Math.Abs(r.M32)*s.Y+Math.Abs(r.M33)*s.Z);
    }
}
