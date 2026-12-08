using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace Latte.Modules;

internal readonly record struct RageStep(bool Begin,bool Aim,bool Fire,bool Restore);
internal readonly record struct RageOptions(string Order,string Bone,bool Team,double MinHealth,double MaxDistance,Func<Avatar,bool>? Skip=null);
internal sealed record RagePick(Avatar Avatar,Vector3 World);

// Rage mode, pure timing: every shot is one window. The camera is pointed at the target (Begin, then Aim every tick), the
// click is requested Lead seconds in so the game has a frame with the new look vector, and the window closes with Restore.
// Shots repeat at the requested rate. The window is never shorter than the click needs.
internal sealed class RageController
{
    internal const double Lead=.012,ClickTail=.035;
    bool active,fired;
    double start,nextShot;
    internal bool Active=>active;
    internal void Reset(){active=fired=false;start=nextShot=0;}
    // The click was held back (aim not confirmed): allow the next tick inside the same window to ask again.
    internal void Retry(){if(active)fired=false;}
    internal RageStep Step(double now,bool enabled,bool hasTarget,double rate,double hold)
    {
        hold=Math.Max(hold,Lead+ClickTail);
        if(active)
        {
            if(!enabled||!hasTarget){active=false;nextShot=now;return new(false,false,false,true);}
            if(now>=start+hold){active=false;nextShot=start+Math.Max(1/Math.Clamp(rate,1,60),hold);return new(false,false,false,true);}
            bool fire=!fired&&now>=start+Lead;if(fire)fired=true;
            return new(false,true,fire,false);
        }
        if(!enabled||!hasTarget||now<nextShot)return default;
        active=true;fired=false;start=now;
        return new(true,true,false,false);
    }
}

internal static class RageTargeting
{
    // Hit Scan walks head, torso, lower torso, then the root, and takes the first point the accept filter passes. Any other
    // bone is a single point. Without a filter Hit Scan is the head.
    internal static IEnumerable<Vector3> Points(Avatar avatar,string bone,Matrix4x4 view,double width,double height)
    {
        if(bone!="Hit Scan"){yield return Targeting.Point(avatar,bone,view,width,height);yield break;}
        yield return Targeting.Point(avatar,"Head",view,width,height);
        yield return Targeting.Point(avatar,"Torso",view,width,height);
        if(avatar.Bones!=null&&avatar.Bones.TryGetValue("LowerTorso",out var lower))yield return lower;
        yield return avatar.Position;
    }
    // No FOV and no screen test: a ragebot also takes targets behind the camera. Order is Closest, Lowest Health or Crosshair
    // (smallest angle to the look direction). The previous target is kept while it stays eligible so a window never swaps mid-shot.
    // lead is the optional per-avatar prediction offset (world units); a non-finite offset is dropped, not trusted.
    internal static RagePick? Choose(GameFrame frame,int width,int height,RageOptions options,ulong prefer,Func<Avatar,Vector3,bool>? accept,Func<Avatar,Vector3>? lead=null)
    {
        var forward=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);
        RagePick? best=null;double bestScore=double.PositiveInfinity;
        foreach(var avatar in frame.Others)
        {
            if(options.Skip?.Invoke(avatar)==true)continue;
            if(!Targeting.Eligible(frame,avatar,options.Team,options.MinHealth,options.MaxDistance))continue;
            var offset=lead?.Invoke(avatar)??Vector3.Zero;
            if(!GameState.Finite(offset))offset=Vector3.Zero;
            Vector3? chosen=null;
            foreach(var point in Points(avatar,options.Bone,frame.ViewProjection,width,height))
            {
                var world=point+offset;
                if(!GameState.Finite(world))continue;
                if(accept!=null&&!accept(avatar,world))continue;
                chosen=world;break;
            }
            if(chosen==null)continue;
            var aim=chosen.Value;
            if(avatar.Player==prefer)return new(avatar,aim);
            var to=aim-frame.CameraPosition;float distance=to.Length();
            if(!float.IsFinite(distance)||distance<.5f)continue;
            double score=options.Order switch
            {
                "Lowest Health"=>avatar.Health,
                "Crosshair"=>Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(forward),to/distance),-1f,1f)),
                _=>distance
            };
            if(score<bestScore){bestScore=score;best=new(avatar,aim);}
        }
        return best;
    }
}

// Hands the camera back after a shot window without throwing away the player's own mouse movement.
// Rotations are column-vector 3x3 (columns right, up, back), the same layout Rotation9.LookAt writes.
// saved = the rotation before the window, aimed = the last pose Latte wrote, current = what the camera holds now.
// If the game kept our pose as its base (current close to aimed) the player's turn since is current * aimed^T, re-applied
// on top of saved. If current is far from aimed the game rebuilt its own camera meanwhile, so there is nothing of ours
// left to undo and the result is null: write nothing.
internal static class RageCamera
{
    internal const float MinimumAlignment=.94f; // cosine of about 20 degrees
    static float[,] Rows(Rotation9 r)=>new[,]{{r.M11,r.M12,r.M13},{r.M21,r.M22,r.M23},{r.M31,r.M32,r.M33}};
    static float[,] Multiply(float[,] a,float[,] b)
    {
        var result=new float[3,3];
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)for(int k=0;k<3;k++)result[i,j]+=a[i,k]*b[k,j];
        return result;
    }
    static float[,] Transpose(float[,] a)
    {
        var result=new float[3,3];
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)result[j,i]=a[i,j];
        return result;
    }
    // Gram-Schmidt on the columns so repeated hand-backs never accumulate scale or skew. back = right x up.
    static Rotation9? Orthonormal(float[,] m)
    {
        var up=new Vector3(m[0,1],m[1,1],m[2,1]);var back=new Vector3(m[0,2],m[1,2],m[2,2]);
        if(!GameState.Finite(up)||!GameState.Finite(back)||back.LengthSquared()<1e-8f)return null;
        back=Vector3.Normalize(back);
        var right=Vector3.Cross(up,back);if(right.LengthSquared()<1e-8f)return null;
        right=Vector3.Normalize(right);up=Vector3.Cross(back,right);
        return new Rotation9{M11=right.X,M12=up.X,M13=back.X,M21=right.Y,M22=up.Y,M23=back.Y,M31=right.Z,M32=up.Z,M33=back.Z};
    }
    internal static Rotation9? Handback(Rotation9 saved,Rotation9 aimed,Rotation9 current)
    {
        var s=Rows(saved);var a=Rows(aimed);var c=Rows(current);
        float trace=0;
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)trace+=a[i,j]*c[i,j];
        float alignment=(trace-1)/2;
        if(!float.IsFinite(alignment)||alignment<MinimumAlignment)return null;
        return Orthonormal(Multiply(Multiply(c,Transpose(a)),s));
    }
}

// Keeps the shot window's camera pose in game memory at a far higher rate than the 4 ms frame clock can. A game that
// rebuilds its camera every frame overwrites a single write within one frame, so a weapon script that reads the look
// vector later in that frame sees the player's own aim; rewriting every ~100 microseconds leaves it only the gap
// between two writes. Writes happen under one lock, so End() returning means no write is in flight and none follows.
// The loop stops by itself at the deadline, so a stalled caller can never leave it writing. Not run against Roblox.
internal sealed class RageHold:IDisposable
{
    internal const double WriteInterval=.0001,Grace=.02;
    readonly object gate=new();
    readonly ManualResetEventSlim wake=new(false);
    readonly Stopwatch clock=Stopwatch.StartNew();
    Thread? thread;
    Func<Rotation9,bool>? write;
    Rotation9 pose;
    long deadline,writes;
    bool running,disposed;
    string? failure;
    internal bool Active{get{lock(gate)return running;}}
    internal long Writes{get{lock(gate)return writes;}}
    internal string? TakeFailure(){lock(gate){var f=failure;failure=null;return f;}}
    // write returns false to stop. Any exception it throws also stops the loop and is kept for TakeFailure.
    internal void Begin(Func<Rotation9,bool> write,Rotation9 first,double seconds)
    {
        lock(gate)
        {
            if(disposed)return;
            this.write=write;pose=first;writes=0;failure=null;
            deadline=clock.ElapsedTicks+(long)((Math.Max(seconds,0)+Grace)*Stopwatch.Frequency);
            running=true;
            thread??=Start();
        }
        wake.Set();
    }
    internal void Update(Rotation9 next){lock(gate)if(running)pose=next;}
    internal void End(){lock(gate){running=false;write=null;}}
    Thread Start()
    {
        var t=new Thread(Loop){IsBackground=true,Name="Latte rage hold",Priority=ThreadPriority.AboveNormal};
        t.Start();return t;
    }
    void Loop()
    {
        while(true)
        {
            wake.Wait();
            lock(gate)if(disposed)return;
            while(true)
            {
                lock(gate)
                {
                    if(!running||write==null||clock.ElapsedTicks>=deadline){running=false;if(!disposed)wake.Reset();break;}
                    bool ok;
                    try{ok=write(pose);}
                    catch(Exception e){failure=e.Message;ok=false;}
                    if(!ok){running=false;if(!disposed)wake.Reset();break;}
                    writes++;
                }
                long next=clock.ElapsedTicks+(long)(WriteInterval*Stopwatch.Frequency);
                while(clock.ElapsedTicks<next)Thread.SpinWait(20);
            }
        }
    }
    public void Dispose()
    {
        Thread? t;
        lock(gate){running=false;write=null;disposed=true;t=thread;}
        wake.Set();
        if(t!=null&&t!=Thread.CurrentThread)t.Join(500);
        if(t?.IsAlive!=true)wake.Dispose();
    }
}

// Safety teleport geometry: the hide point is straight above the start position, so the way back is exact and nothing
// about the map has to be known. Height is clamped to the range the settings allow; a non-finite start is refused.
internal static class RageSafety
{
    internal const float MinimumHeight=50,MaximumHeight=50000,EyeHeight=2; // EyeHeight: uncalibrated camera offset above the root
    internal const double Grace=1;
    internal static Vector3? HidePoint(Vector3 home,double height)
    {
        if(!GameState.Finite(home)||!double.IsFinite(height))return null;
        var point=home+new Vector3(0,(float)Math.Clamp(height,MinimumHeight,MaximumHeight),0);
        return GameState.Finite(point)?point:null;
    }
}

// Fire control from the HUD magazine counter. Two facts the old strike ignored: a click only becomes a shot when the weapon is
// ready (cooldown, not mid-reload, rounds left), and the one signal that a shot really left is the counter dropping. The model
// watches the counter, says when the weapon should be ready, and learns the cooldown from outcomes: a strike whose click never
// dropped the counter was a dud (gap grows), a clean first-click shot near the boundary lets it shrink. A drop of 1 to 3 is a
// shot; any rise or a bigger drop is a reload or a weapon swap and restarts the quiet period. An unreadable counter is neither.
internal sealed class RageWeapon
{
    internal const double MinimumGap=.05,MaximumGap=3,InitialGap=.6,ReloadQuiet=.6;
    double gap=InitialGap,lastFire=-100,lastRise=-100,lastClick=-100,gapAtClick=double.PositiveInfinity;
    int? previous;
    int fires;
    internal double Gap=>gap;
    internal int Fires=>fires;
    internal bool Known=>previous.HasValue;
    internal void Reset(){gap=InitialGap;lastFire=lastRise=lastClick=-100;gapAtClick=double.PositiveInfinity;previous=null;fires=0;}
    internal void Update(double now,int? magazine)
    {
        if(magazine==null)return;
        if(previous.HasValue)
        {
            int delta=previous.Value-magazine.Value;
            if(delta>=1&&delta<=3){fires++;lastFire=now;}
            else if(delta!=0)lastRise=now;
        }
        previous=magazine;
    }
    // first = the opening click of a strike; retries only refresh the click time.
    internal void Clicked(double now,bool first)
    {
        if(first)gapAtClick=now-lastFire;
        lastClick=now;
    }
    internal bool Ready(double now,out string why)
    {
        why="";
        if(previous.HasValue)
        {
            if(previous.Value<=0){why="empty";return false;}
            if(now<lastRise+ReloadQuiet){why="reloading";return false;}
            if(now<lastFire+gap){why="cooling "+((lastFire+gap-now)*1000).ToString("F0",System.Globalization.CultureInfo.InvariantCulture)+" ms";return false;}
            return true;
        }
        if(now<lastClick+Math.Max(gap,.8)){why="cooling (counter unreadable)";return false;}
        return true;
    }
    // fired = the counter dropped during the strike; clicks = presses it took.
    internal void Resolve(bool fired,int clicks)
    {
        if(!fired)gap=Math.Min(MaximumGap,gap*1.35+.05);
        else if(clicks>1)gap=Math.Min(MaximumGap,gap+.05);
        else if(gapAtClick<=gap*1.6)gap=Math.Max(MinimumGap,gap*.92);
    }
}

// How long the server takes to answer, measured, not guessed: the longest of the last few click-to-event times, scaled and
// clamped. Used for the retry spacing (counter latency) and for how long a strike waits for the health drop.
internal sealed class RageLatency
{
    readonly Queue<double> recent=new();
    readonly int capacity;
    internal RageLatency(int capacity=8)=>this.capacity=Math.Max(1,capacity);
    internal int Count=>recent.Count;
    internal double Max=>recent.Count==0?0:recent.Max();
    internal void Reset()=>recent.Clear();
    internal void Add(double seconds)
    {
        if(!double.IsFinite(seconds)||seconds<0||seconds>5)return;
        recent.Enqueue(seconds);
        while(recent.Count>capacity)recent.Dequeue();
    }
    internal double Window(double initial,double floor,double ceiling,double scale)=>recent.Count==0?initial:Math.Clamp(Max*scale,floor,ceiling);
}

// Standoff between the eye and the aim point. Rays that start inside a box do not register it in Roblox, so a distance under the
// hitbox half size (1 stud for the 2-stud head box) can never hit the head. Arms are tried in order; an arm that keeps firing
// without a hit hands over to the next. Three fired misses in a row, or two against two different targets, move on; any hit
// keeps the arm.
internal sealed class RageReach
{
    internal static readonly float[] Arms={2f,3.2f,1.3f,5f,.3f};
    readonly HashSet<ulong> victims=new();
    int arm,streak;
    internal float Distance=>Arms[arm];
    internal int Arm=>arm;
    internal void Reset(){arm=streak=0;victims.Clear();}
    internal void Hit(){streak=0;victims.Clear();}
    internal bool FiredNoHit(ulong target)
    {
        streak++;victims.Add(target);
        if(streak<3&&!(streak>=2&&victims.Count>=2))return false;
        arm=(arm+1)%Arms.Length;streak=0;victims.Clear();return true;
    }
}

// Velocity of a remote avatar for aiming ahead of it. The reported velocity field is used when it says anything; otherwise the
// velocity is built from how far the replicated position moved since it last changed (replication updates far less often than
// the 4 ms tick, so an unchanged position is "no new data", not "stopped"). With no change for 0.2 s the avatar counts as still.
// A jump of more than 150 studs/s between updates is a teleport or respawn and is not a velocity.
internal sealed class RageMotion
{
    readonly Dictionary<ulong,(Vector3 Pos,double At,Vector3 Vel)> seen=new();
    internal void Reset()=>seen.Clear();
    internal Vector3 Update(ulong id,Vector3 position,double now,Vector3 reported)
    {
        if(!GameState.Finite(position))return Vector3.Zero;
        Vector3 estimate=Vector3.Zero;
        if(seen.TryGetValue(id,out var last))
        {
            estimate=last.Vel;
            if(position!=last.Pos)
            {
                double dt=now-last.At;
                if(dt>=.002&&dt<=.25)
                {
                    var raw=(position-last.Pos)/(float)dt;
                    estimate=raw.Length()>150?Vector3.Zero:Vector3.Lerp(last.Vel,raw,.5f);
                }
                else estimate=Vector3.Zero;
                seen[id]=(position,now,estimate);
            }
            else if(now-last.At>.2)estimate=Vector3.Zero;
        }
        else seen[id]=(position,now,Vector3.Zero);
        if(GameState.Finite(reported)&&reported.Length()>1&&reported.Length()<150)return reported;
        return estimate;
    }
}

// How far ahead of the replicated position to aim at a moving target. What the server tests is the target where the server has
// it when the shot arrives, which is ahead of what this client draws by about the round trip plus the interpolation delay. That
// delay is not readable, so it is searched: the first arm comes from the measured click-to-damage time, and two fired misses
// on a moving target in a row move to the next arm. A hit keeps the arm; a still target never counts against it.
internal sealed class RageForesight
{
    internal static readonly double[] Arms={.18,.24,.12,.30,.06,.36,0};
    internal const float MovingSpeed=5,MaxOffset=14;
    int arm,streak;
    bool seeded;
    internal double Seconds=>Arms[arm];
    internal int Arm=>arm;
    internal void Reset(){arm=streak=0;seeded=false;}
    internal void Hit(){streak=0;}
    // The first measured click-to-damage time picks the nearest arm, once, while nothing has been learned the hard way.
    internal void Seed(double measured)
    {
        if(seeded||!double.IsFinite(measured)||measured<=0)return;
        seeded=true;int best=0;double distance=double.MaxValue;
        for(int i=0;i<Arms.Length-1;i++){double d=Math.Abs(Arms[i]-Math.Clamp(measured,.06,.36));if(d<distance){distance=d;best=i;}}
        arm=best;streak=0;
    }
    internal bool MovingMiss()
    {
        seeded=true;
        if(++streak<2)return false;
        arm=(arm+1)%Arms.Length;streak=0;return true;
    }
    internal Vector3 Offset(Vector3 velocity)
    {
        if(!GameState.Finite(velocity)||velocity.Length()>300)return Vector3.Zero;
        var offset=velocity*(float)Seconds;
        return offset.Length()>MaxOffset?Vector3.Normalize(offset)*MaxOffset:offset;
    }
}

// Teleport Strike timing, pure. One strike = move the root next to the target on the player's own look ray (so the head sits
// on the crosshair with no turning), wait Settle for the camera to follow and the position to replicate, click once the
// camera read-back is on the head, stay Tail so the shot leaves from there, optionally step Away (the hide point) for a
// moment, then Home. Nothing here moves anything; the caller performs the returned action and pins the pose on Hold.
internal enum StrikeAction { None, Strike, Hold, Click, Away, Home }

internal sealed class RageStrike
{
    internal const double AlignTimeout=.5,AbortCooldown=.2;
    enum Phase { Idle, Strike, Away }
    Phase phase;
    double start,clickAt,awayStart,nextShot;
    bool clicked;
    int shots;
    internal int Shots=>shots;
    internal bool Active=>phase!=Phase.Idle;
    internal bool Away=>phase==Phase.Away;
    internal bool Clicked=>clicked;
    internal void Reset(){phase=Phase.Idle;start=clickAt=awayStart=nextShot=0;clicked=false;shots=0;}
    // A strike that never reached the click waits longer before the next one, so a moving target is not chased in a loop.
    StrikeAction Finish(double now,double rate){double gap=1/Math.Clamp(rate,1,30);if(!clicked)gap=Math.Max(gap,AbortCooldown);phase=Phase.Idle;clicked=false;shots=0;nextShot=now+gap;return StrikeAction.Home;}
    // The caller could not start the strike it was just told to begin.
    internal void Cancel(double now,double rate)=>Finish(now,rate);
    StrikeAction Leave(double now,double rate,double away,bool useAway)
    {
        if(useAway&&away>0){phase=Phase.Away;awayStart=now;return StrikeAction.Away;}
        return Finish(now,rate);
    }
    // Verified strike. Nothing here leaves on a timer once the click is out. After the first click it waits for fired (the weapon
    // reported the shot), clicks again every retryEvery while that has not happened and the camera is still on the target, and
    // once the shot is out waits up to hitWindow after the click for hit (the target's health dropped). It leaves on the hit, on
    // the end of that window, on a lost target, or on stay, the hard cap on the whole visit. A visit that never clicked is the
    // same abort as before.
    internal StrikeAction Verify(double now,bool enabled,bool hasTarget,bool aligned,double rate,double settle,double away,bool useAway,bool fired,bool hit,double retryEvery,double hitWindow,double stay)
    {
        switch(phase)
        {
            case Phase.Idle:
                if(!enabled||!hasTarget||now<nextShot)return StrikeAction.None;
                phase=Phase.Strike;start=now;clicked=false;shots=0;return StrikeAction.Strike;
            case Phase.Strike:
                if(!enabled||!hasTarget&&!clicked)return Finish(now,rate);
                bool over=stay>0&&now>=start+stay;
                if(!clicked)
                {
                    if(now>=start+settle&&aligned){clicked=true;clickAt=now;shots=1;return StrikeAction.Click;}
                    return over||now>=start+settle+AlignTimeout?Finish(now,rate):StrikeAction.Hold;
                }
                if(hit||!hasTarget||over||fired&&now>=clickAt+hitWindow)return Leave(now,rate,away,useAway);
                if(!fired&&aligned&&now>=clickAt+retryEvery){clickAt=now;shots++;return StrikeAction.Click;}
                return StrikeAction.Hold;
            default:
                if(!enabled||now>=awayStart+away)return Finish(now,rate);
                return StrikeAction.Hold;
        }
    }
    // confirm/hit/retries: after the tail the strike waits up to confirm seconds for the target's health to drop (hit); with no drop it
    // clicks again while still aligned, up to retries extra clicks. confirm 0 keeps the single-shot behaviour.
    internal StrikeAction Step(double now,bool enabled,bool hasTarget,bool aligned,double rate,double settle,double tail,double away,bool useAway,double confirm=0,bool hit=false,int retries=0,double stay=0)
    {
        switch(phase)
        {
            case Phase.Idle:
                if(!enabled||!hasTarget||now<nextShot)return StrikeAction.None;
                phase=Phase.Strike;start=now;clicked=false;return StrikeAction.Strike;
            case Phase.Strike:
                if(!enabled||!hasTarget&&!clicked)return Finish(now,rate);
                // stay is a hard cap on the time spent at the target: the strike leaves when it runs out, shot or not.
                bool over=stay>0&&now>=start+stay;
                if(!clicked)
                {
                    if(now>=start+settle&&aligned){clicked=true;clickAt=now;shots=1;return StrikeAction.Click;}
                    return over||now>=start+settle+AlignTimeout?Finish(now,rate):StrikeAction.Hold;
                }
                if(!over&&now<clickAt+tail)return StrikeAction.Hold;
                if(over){}
                else if(confirm>0&&hasTarget&&!hit&&shots<=retries)
                {
                    if(now<clickAt+confirm)return StrikeAction.Hold;
                    if(aligned){clickAt=now;shots++;return StrikeAction.Click;}
                    if(now<clickAt+confirm+.25)return StrikeAction.Hold;
                }
                else if(confirm>0&&hasTarget&&!hit&&now<clickAt+confirm)return StrikeAction.Hold;
                if(useAway&&away>0){phase=Phase.Away;awayStart=now;return StrikeAction.Away;}
                return Finish(now,rate);
            default:
                if(!enabled||now>=awayStart+away)return Finish(now,rate);
                return StrikeAction.Hold;
        }
    }
}

// Mouse Lock: the game's own camera script turns, driven by relative mouse input, so a game that rebuilds its camera every
// frame cannot undo it (the camera-write method loses to such a game). These are the pure parts: where to push when the
// target is behind the camera, how close the crosshair has to be before a click, and the on-target test.
internal static class RageMouseLock
{
    internal const float TurnPixels=400,MinimumTolerance=4,MaximumTolerance=30,FallbackTolerance=10;
    // Behind the camera there is no screen position; push sideways toward whichever side the target is on until it comes round.
    internal static Vector2 TurnError(Vector3 cameraRight,Vector3 toTarget)=>new(Vector3.Dot(toTarget,cameraRight)>=0?TurnPixels:-TurnPixels,0);
    // About 80% of the projected head radius: the head point and a point 0.8 studs above it, in pixels.
    internal static float Tolerance(Vector2 spot,Vector2? above)
    {
        if(above==null)return FallbackTolerance;
        float radius=Vector2.Distance(spot,above.Value)*.8f;
        return float.IsFinite(radius)?Math.Clamp(radius,MinimumTolerance,MaximumTolerance):FallbackTolerance;
    }
    internal static bool OnTarget(Vector2 error,float tolerance)=>MouseCalibration.Finite(error)&&error.Length()<=tolerance;
}

// Aim confirmation: the click is only sent when the camera, read back from game memory just before it, really points at
// the aim point. A game that rebuilt its camera between our write and the click fails this, and the shot is held, not fired
// into whatever the player was looking at.
internal static class RageAim
{
    internal const double ConfirmDegrees=2;
    // Perpendicular distance in studs from the target to the camera's look ray (infinite when the target is behind the camera or
    // the pose is invalid); vector points from the ray to the target.
    internal static float Miss(Rotation9 camera,Vector3 eye,Vector3 target,out Vector3 vector)
    {
        vector=Vector3.Zero;
        var forward=-new Vector3(camera.M13,camera.M23,camera.M33);var to=target-eye;
        // The eye is inside the target point (Strike Distance near 0): every direction passes through it.
        if(GameState.Finite(to)&&to.LengthSquared()<.15f*.15f)return 0;
        if(!GameState.Finite(forward)||!GameState.Finite(to)||forward.LengthSquared()<1e-8f)return float.PositiveInfinity;
        forward=Vector3.Normalize(forward);float along=Vector3.Dot(forward,to);
        if(!(along>0))return float.PositiveInfinity;
        vector=target-(eye+forward*along);return vector.Length();
    }
    internal static bool Aligned(Rotation9 camera,Vector3 eye,Vector3 target,double degrees)
    {
        var forward=-new Vector3(camera.M13,camera.M23,camera.M33);var to=target-eye;
        if(!GameState.Finite(forward)||!GameState.Finite(to)||forward.LengthSquared()<1e-8f||to.LengthSquared()<1e-8f)return false;
        return Vector3.Dot(Vector3.Normalize(forward),Vector3.Normalize(to))>=Math.Cos(degrees*Math.PI/180);
    }
}

// A game that aims from the cursor reads the pixel under it, so after the camera is pointed at the target the cursor
// has to sit where the target now projects: the viewport centre. These rules keep that jump from fighting the player:
// it only happens when the cursor is not already there, and the cursor is only put back if the player has not moved it.
internal static class RageCursor
{
    internal const int Tolerance=3;
    internal static bool NeedsCentering(int x,int y,int centerX,int centerY)=>Math.Abs(x-centerX)>Tolerance||Math.Abs(y-centerY)>Tolerance;
    internal static bool ShouldRestore(int x,int y,int centerX,int centerY)=>!NeedsCentering(x,y,centerX,centerY);
}
