using System;
using System.Collections.Generic;
using System.Numerics;

namespace Latte.Modules;

// Decides, from desktop cursor samples alone, whether MouseService.MousePosition tracks the physical cursor.
// Screen space: client pixels, origin top-left, +Y down. Offset is stored minus cursor and absorbs any
// top-bar inset the engine adds. Until Calibrated is true nothing is written to the game.
internal sealed class MouseCalibration
{
    internal const float Tolerance=1.5f,MinimumTravel=40,InsetX=4,InsetYMax=80;
    internal const int SettleSamples=12,MismatchLimit=60;
    Vector2 lastCursor,anchorCursor,anchorDelta;
    bool haveCursor,haveRun;
    int still,mismatches;
    float travel;
    internal bool Calibrated {get;private set;}
    internal Vector2 Offset {get;private set;}
    internal string Status {get;private set;}="Silent aim gated: move the cursor over the game window (mouse unlocked) to calibrate the mouse field";
    internal static bool Finite(Vector2 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&Math.Abs(v.X)<1e6f&&Math.Abs(v.Y)<1e6f;
    internal void Reset()
    {
        haveCursor=haveRun=Calibrated=false;still=mismatches=0;travel=0;Offset=default;
        Status="Silent aim gated: move the cursor over the game window (mouse unlocked) to calibrate the mouse field";
    }
    bool Settled(Vector2 cursor)
    {
        if(!haveCursor||cursor!=lastCursor){lastCursor=cursor;haveCursor=true;still=0;return false;}
        still++;return still>=SettleSamples;
    }
    internal void Feed(Vector2 cursor,Vector2 stored)
    {
        if(!Finite(cursor)||!Finite(stored)){haveRun=false;travel=0;if(!Calibrated)Status="Silent aim gated: mouse field read was not finite";return;}
        if(!Settled(cursor))return;
        var delta=stored-cursor;
        bool plausible=Math.Abs(delta.X)<=InsetX&&delta.Y>=-InsetX&&delta.Y<=InsetYMax;
        if(Calibrated)
        {
            if(plausible&&Math.Abs(delta.X-Offset.X)<=Tolerance&&Math.Abs(delta.Y-Offset.Y)<=Tolerance){mismatches=0;return;}
            if(++mismatches>=MismatchLimit){Reset();Status="Silent aim gated: the mouse field stopped following the cursor";}
            return;
        }
        if(!plausible){haveRun=false;travel=0;Status="Silent aim gated: supplied MousePosition does not resemble the cursor on this build";return;}
        if(!haveRun||Math.Abs(delta.X-anchorDelta.X)>Tolerance||Math.Abs(delta.Y-anchorDelta.Y)>Tolerance)
        {anchorCursor=cursor;anchorDelta=delta;haveRun=true;travel=0;Status="Silent aim gated: keep moving the cursor to confirm the mouse field";return;}
        travel=Math.Max(travel,Vector2.Distance(cursor,anchorCursor));
        if(travel<MinimumTravel)return;
        Calibrated=true;Offset=delta;mismatches=0;
        Status=FormattableString.Invariant($"Mouse field calibrated, offset ({delta.X:F1}, {delta.Y:F1})");
    }
}

internal sealed record SilentPick(Avatar Avatar,Vector3 World,Vector2 Screen);
internal readonly record struct SilentOptions(double Radius,bool Team,string Mode,string Bone,double BoneRoll,bool InViewport);

internal static class SilentTargeting
{
    // Hit chance is one decision per hold, not per frame; roll is uniform in [0,1).
    internal static bool Engage(double roll,double chance)=>roll*100<chance;
    internal static IEnumerable<Vector3> Points(Avatar avatar,SilentOptions options,Matrix4x4 view,double width,double height)
    {
        string primary=options.Bone=="Random"?(options.BoneRoll<.5?"Head":"Torso"):options.Bone;
        yield return Targeting.Point(avatar,primary,view,width,height);
        if(options.Mode!="Hit Scan")yield break;
        yield return Targeting.Point(avatar,primary=="Head"?"Torso":"Head",view,width,height);
        if(avatar.Bones!=null&&avatar.Bones.TryGetValue("LowerTorso",out var lower))yield return lower;
        yield return avatar.Position;
    }
    // FOV is measured from the client centre, matching the aim-assist circle. Closest tests only the chosen
    // bone; Hit Scan falls back through the remaining body points until one passes the accept filter.
    internal static SilentPick? Choose(GameFrame frame,int width,int height,SilentOptions options,Func<Avatar,Vector3,bool>? accept,Func<Avatar,Vector3>? lead)
    {
        var center=new Vector2(width/2f,height/2f);SilentPick? best=null;float nearest=float.PositiveInfinity;
        foreach(var avatar in frame.Others)
        {
            if(avatar.Health<=0||options.Team&&frame.Local.Team!=0&&avatar.Team==frame.Local.Team)continue;
            var offset=lead?.Invoke(avatar)??Vector3.Zero;
            foreach(var point in Points(avatar,options,frame.ViewProjection,width,height))
            {
                var world=point+offset;
                if(!GameState.Finite(world)||!GameState.Project(world,frame.ViewProjection,width,height,out var screen))continue;
                if(options.InViewport&&(screen.X<0||screen.Y<0||screen.X>=width||screen.Y>=height))continue;
                float distance=Vector2.DistanceSquared(screen,center);
                if(distance>options.Radius*options.Radius)continue;
                if(accept!=null&&!accept(avatar,world))continue;
                if(distance<nearest){nearest=distance;best=new(avatar,world,screen);}
                break;
            }
        }
        return best;
    }
}

// Redirects the game's own mouse position, so a shot the game aims from the cursor leaves toward the pick.
// Which game scripts read this field, and whether the server accepts the result, is unverified per game.
internal sealed class SilentAim
{
    // Uncalibrated lead for the Prediction option; network latency and interpolation are not modelled.
    internal const float LeadSeconds=.06f;
    readonly MouseCalibration calibration=new();
    readonly Random random=new();
    ulong service,serviceModel;
    double nextResolve,chanceRoll=1,boneRoll;
    bool overriding;
    internal string Status {get;private set;}="Silent aim idle";
    internal bool Overriding=>overriding;
    internal void Block(string reason)=>Status=reason;
    internal bool Calibrated=>calibration.Calibrated;
    internal Vector2 Offset=>calibration.Offset;
    ulong Service(ProcessMemory memory,ulong model,double now)
    {
        if(serviceModel!=model){serviceModel=model;service=0;nextResolve=0;overriding=false;calibration.Reset();}
        if(service!=0)return service;
        if(now<nextResolve)return 0;
        nextResolve=now+2;
        ulong found=memory.Find(model,GameLayout.MouseServiceClass,true);
        if(found!=0&&ProcessMemory.Valid(found))service=found;
        return service;
    }
    internal SilentPick? Pick(ProcessMemory memory,GameFrame frame,ControlSettings settings,Vector2 cursor,int width,int height,bool holding,double now,
        Func<Avatar,Vector3,bool>? accept,Func<Avatar,Vector3>? lead)
    {
        ulong mouse=Service(memory,frame.Model,now);
        if(mouse==0){Status="Silent aim gated: MouseService not found among the DataModel children";return null;}
        if(!overriding)calibration.Feed(cursor,memory.Read<Vector2>(mouse+GameLayout.MouseServicePosition));
        if(!calibration.Calibrated){Status=calibration.Status;return null;}
        if(!holding){chanceRoll=random.NextDouble();boneRoll=random.NextDouble();}
        if(!SilentTargeting.Engage(chanceRoll,settings.Number("silent.chance"))){Status="Silent aim calibrated · hit-chance roll skipped this hold";return null;}
        var options=new SilentOptions(settings.Number("silent.fov"),settings.Toggle("aim.team"),settings.Text("silent.mode"),settings.Text("silent.bone"),boneRoll,settings.Toggle("silent.visible"));
        var pick=SilentTargeting.Choose(frame,width,height,options,accept,settings.Toggle("silent.predict")?lead:null);
        Status=pick==null?"Silent aim calibrated · no target in FOV":"Silent aim target: "+pick.Avatar.Name;
        return pick;
    }
    internal void Apply(ProcessMemory memory,SilentPick? pick,bool engaged,Vector2 cursor)
    {
        if(service==0||!calibration.Calibrated){overriding=false;return;}
        if(engaged&&pick!=null)
        {
            var value=pick.Screen+calibration.Offset;
            if(!MouseCalibration.Finite(value))throw new InvalidOperationException("Silent aim target position failed validation");
            memory.Write(service+GameLayout.MouseServicePosition,value);overriding=true;return;
        }
        Release(memory,cursor);
    }
    // Puts the physical cursor back; the engine overwrites the field again on the next real mouse event.
    internal void Release(ProcessMemory? memory,Vector2? cursor)
    {
        if(!overriding)return;
        overriding=false;
        if(memory==null||service==0||cursor==null||!MouseCalibration.Finite(cursor.Value))return;
        memory.Write(service+GameLayout.MouseServicePosition,cursor.Value+calibration.Offset);
    }
}
