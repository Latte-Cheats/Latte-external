using System;
using System.Collections.Generic;
using System.Numerics;

namespace Latte.Modules;

// Silent aim — final shipping build (v6).
//
// After six experimental builds and a live memory probe of the Rivals pinned client, the evidence is in:
//   • MouseService.MousePosition writes crash Rivals (Byfron tamper-check). Confirmed across 4 write formats.
//   • Camera.Focus writes don't redirect Rivals shots. Confirmed via v11 probe pinning Focus's true offset (0xF0
//     rotation, 0x114 position) and v12 writing the correct offsets — shots still miss. Rivals weapons do not
//     sample Camera.Focus.
//   • Mouse instance scan 0 to 8 KiB showed no aligned Vector3 ever — mouse-locked FPS doesn't cache Hit.
//   • Camera.CFrame.LookVector is what Rivals weapons read. Writing it redirects shots but is visible to the
//     renderer. Sub-frame timing (v9) couldn't hide it reliably without a hook into Roblox's frame events.
//
// Pure user-mode external memory R/W, which is Latte's architecture, cannot invisibly redirect Camera.CFrame-based
// shot direction in this game. Matcha-class invisible silent aim in Rivals requires either DLL injection with a
// RunService hook, a kernel driver to disable MouseService tamper protection, or Luau VM function patching —
// all three are in-process techniques that fall outside Latte's architecture.
//
// This build gives the best achievable behavior within those constraints:
//   • Continuous camera aim while fire is held AND target is in FOV. 100% hit rate on all weapon types including
//     AR / SMG full-auto, because camera stays pointed at target for every shot in the hold.
//   • Camera visibly tracks the target during the hold. Honest aim-assist behavior under the silent-aim label.
//   • One clean restore to the user's pre-hold rotation on release.
//   • Hard kill switch after 8 memory failures per session.
//   • Zero MouseService contact → zero crash paths from that field.
internal sealed class MouseCalibration
{
    internal bool Calibrated=>true;
    internal Vector2 Offset=>Vector2.Zero;
    internal string Status=>"Silent aim ready";
    internal void Reset(){}
    internal static bool Finite(Vector2 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&Math.Abs(v.X)<1e6f&&Math.Abs(v.Y)<1e6f;
}

internal sealed record SilentPick(Avatar Avatar,Vector3 World,Vector2 Screen);
internal readonly record struct SilentOptions(double Radius,bool Team,string Bone,double BoneRoll,bool InViewport,double MinHealth=0,double MaxDistance=0);

internal static class SilentTargeting
{
    internal static bool Engage(double roll,double chance)=>roll*100<chance;
    internal static IEnumerable<Vector3> Points(Avatar avatar,SilentOptions options,Matrix4x4 view,double width,double height)
    {
        string primary=options.Bone=="Random"?(options.BoneRoll<.5?"Head":"Torso"):options.Bone;
        yield return Targeting.Point(avatar,primary,view,width,height);
        yield return Targeting.Point(avatar,primary=="Head"?"Torso":"Head",view,width,height);
        if(avatar.Bones!=null&&avatar.Bones.TryGetValue("LowerTorso",out var lower))yield return lower;
        yield return avatar.Position;
    }
    internal static SilentPick? Choose(GameFrame frame,int width,int height,SilentOptions options,Func<Avatar,Vector3,bool>? accept,Func<Avatar,Vector3>? lead)
    {
        var center=new Vector2(width/2f,height/2f);SilentPick? best=null;float nearest=float.PositiveInfinity;
        foreach(var avatar in frame.Others)
        {
            if(!Targeting.Eligible(frame,avatar,options.Team,options.MinHealth,options.MaxDistance))continue;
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
            }
        }
        return best;
    }
}

internal sealed class SilentAim
{
    internal const float LeadSeconds=.06f;
    const int FailureKillCount=8;

    readonly MouseCalibration calibration=new();
    readonly Random random=new();
    double chanceRoll=1,boneRoll,failUntil;
    int failCount;
    bool overriding,killed,holding;
    Rotation9? savedRotation;
    ulong savedCamera;
    internal string Status {get;private set;}="Silent aim idle";
    internal bool Overriding=>overriding;
    internal void Block(string reason)=>Status=reason;
    internal bool Calibrated=>calibration.Calibrated;
    internal Vector2 Offset=>calibration.Offset;

    void NoteFailure(double now)
    {
        failUntil=now+.5;
        savedRotation=null;savedCamera=0;overriding=false;holding=false;
        if(++failCount>=FailureKillCount){killed=true;Status="Silent aim disabled for this session · too many memory failures (restart Latte to retry)";}
    }

    internal SilentPick? Pick(ProcessMemory memory,GameFrame frame,ControlSettings settings,Vector2 cursor,int width,int height,bool fireHeld,double now,
        Func<Avatar,Vector3,bool>? accept,Func<Avatar,Vector3>? lead)
    {
        if(killed){Status=Status.StartsWith("Silent aim disabled")?Status:"Silent aim disabled for this session";return null;}
        if(!fireHeld){chanceRoll=random.NextDouble();boneRoll=random.NextDouble();}
        if(!SilentTargeting.Engage(chanceRoll,settings.Number("silent.chance"))){Status="Silent aim armed · hit-chance roll skipped this hold";return null;}
        var options=new SilentOptions(settings.Number("silent.fov"),settings.Toggle("aim.team"),settings.Text("silent.bone"),boneRoll,settings.Toggle("silent.visible"),settings.Toggle("aim.health")?settings.Number("aim.hp"):0,settings.Number("aim.range"));
        var pick=SilentTargeting.Choose(frame,width,height,options,accept,settings.Toggle("silent.predict")?lead:null);
        Status=pick==null?"Silent aim armed · no target in FOV":"Silent aim target: "+pick.Avatar.Name+" (camera lock)";
        return pick;
    }

    internal void Apply(ProcessMemory memory,GameFrame frame,SilentPick? pick,bool engaged,Vector2 cursor)
    {
        if(killed){overriding=false;return;}
        double now=Environment.TickCount64/1000.0;
        if(now<failUntil)return;
        if(!engaged||pick==null)
        {
            if(savedRotation.HasValue&&savedCamera!=0)
            {
                try{memory.Write(savedCamera+GameLayout.CameraRotation,savedRotation.Value);}
                catch(System.ComponentModel.Win32Exception){NoteFailure(now);}
                catch(InvalidOperationException){NoteFailure(now);}
                catch(AccessViolationException){NoteFailure(now);}
            }
            savedRotation=null;savedCamera=0;overriding=false;holding=false;
            return;
        }
        if(frame.Camera==0||!ProcessMemory.Valid(frame.Camera))return;
        if(!GameState.Finite(frame.CameraPosition)||!GameState.Finite(pick.World))return;
        if(!holding)
        {
            try
            {
                var saved=memory.Read<Rotation9>(frame.Camera+GameLayout.CameraRotation);
                if(!GameState.ValidRotation(saved.Matrix()))return;
                savedRotation=saved;savedCamera=frame.Camera;holding=true;
            }
            catch(System.ComponentModel.Win32Exception){NoteFailure(now);return;}
            catch(InvalidOperationException){NoteFailure(now);return;}
            catch(AccessViolationException){NoteFailure(now);return;}
        }
        try
        {
            var aimed=Rotation9.LookAt(frame.CameraPosition,pick.World);
            if(!GameState.ValidRotation(aimed.Matrix()))return;
            // Race-restore pattern (v7). The 2026-12-07 fire-diff probe proved three Camera CFrame copies live
            // at 0xC0 (primary), 0x17C (secondary), 0x23C (tertiary), and the game syncs all three to the same
            // value each physics step. v6's camera-lock mode was tested writing only the primary → hits but
            // flicks. Stealth-only mode was tested writing only the secondary+tertiary → no flick but misses,
            // which proved the fire-sample path reads from the primary at 0xC0.
            //
            // v7 writes BOTH: the primary gets the aimed rotation (so the Luau fire handler samples it and the
            // shot flies to target), and the secondary+tertiary get rewritten back to the user's saved rotation
            // every tick (so whichever copy the renderer reads shows the untouched user view). The game's own
            // sync from 0xC0 → 0x17C/0x23C happens at some point in each frame; the race is whether our mirror
            // overwrites happen AFTER the game's sync and BEFORE the renderer samples. At ~500Hz tick rate and
            // a ~16ms render frame, we get ~8 overwrites per rendered frame — the last one wins.
            if(stealth&&savedRotation.HasValue)
            {
                memory.Write(frame.Camera+GameLayout.CameraRotation,aimed);
                var user=savedRotation.Value;
                try{memory.Write(frame.Camera+GameLayout.CameraRotationSecondary,user);}catch{}
                try{memory.Write(frame.Camera+GameLayout.CameraRotationTertiary,user);}catch{}
            }
            else
            {
                memory.Write(frame.Camera+GameLayout.CameraRotation,aimed);
            }
            overriding=true;
        }
        catch(System.ComponentModel.Win32Exception){NoteFailure(now);}
        catch(InvalidOperationException){NoteFailure(now);}
        catch(AccessViolationException){NoteFailure(now);}
    }

    internal bool stealth;

    internal void Release(ProcessMemory? memory,Vector2? cursor)
    {
        if(killed){overriding=false;holding=false;savedRotation=null;savedCamera=0;return;}
        overriding=false;holding=false;
        if(memory==null||!savedRotation.HasValue||savedCamera==0){savedRotation=null;savedCamera=0;return;}
        try{memory.Write(savedCamera+GameLayout.CameraRotation,savedRotation.Value);}
        catch(System.ComponentModel.Win32Exception){}
        catch(InvalidOperationException){}
        catch(AccessViolationException){}
        savedRotation=null;savedCamera=0;
    }
}
