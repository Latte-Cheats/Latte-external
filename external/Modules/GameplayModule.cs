using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;

namespace Latte.Modules;

public sealed class GameplayModule : IExternalModule, IOverlayModule
{
    public string Name=>"Gameplay";
    ProcessMemory? memory;
    GameReader? reader;
    GameFrame? previous;
    ControlSettings? settings;
    ModuleContext? context;
    DispatcherTimer? timer;
    HighResolutionTicker? frameClock;
    int tickQueued;
    Dispatcher? workerDispatcher;
    Thread? workerThread;
    readonly ManualResetEventSlim workerReady=new();
    Exception? workerFailure;
    bool coreStopped;
    volatile bool workerStopped;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Dictionary<int,bool> held=new();
    readonly Dictionary<ulong,(ulong Primitive,bool Collidable)> collision=new();
    readonly FlightPath flightPath=new();
    readonly JumpOverride jump=new();
    readonly TriggerSequence trigger=new();
    readonly TriggerPulse clickPulse=new(TriggerInput.Button);
    readonly WorldOverrides world=new();
    readonly SceneSampler scene=new();
    readonly UtilityActions utilities=new(new DesktopUtilityInput());
    readonly FreeCamera freeCamera=new();
    readonly RawMouse rawMouse=new();
    readonly SilentAim silent=new();
    readonly TriggerPulse silentPulse=new(TriggerInput.Button);
    readonly TriggerSequence silentSequence=new();
    double silentGrace;
    InputEdges? input;
    long inputTarget;
    bool inputPrimed;
    bool aimLatched;
    float? walkSpeed;
    float? walkSpeedMirror,lastSpeedWrite;
    bool speedRejected;
    bool flying,writeBlocked;
    double blockedUntil;
    readonly MouseAimController mouseAim=new();
    byte? flightEvaluate,flightPlatform;
    ulong flightHumanoid,flightPrimitive;
    volatile bool visible,disposed;
    DateTime nextConnect;
    double last;
    double nextDiagnostic;
    readonly bool diagnostics=Array.IndexOf(Environment.GetCommandLineArgs(),"--diagnostics")>=0;
    bool preciseTiming,timingUnavailable;
    string status="";
    ulong stickyTarget;
    ulong profilePlace;
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool GetCursorPos(out CursorPoint p);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref CursorPoint p);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out ClientRect r);
    [DllImport("winmm.dll")]static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")]static extern uint timeEndPeriod(uint period);
    [StructLayout(LayoutKind.Sequential)]struct CursorPoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct ClientRect{public int Left,Top,Right,Bottom;}

    public void Initialize(ModuleContext context)
    {
        var ui=Dispatcher.CurrentDispatcher;
        this.context=context with{Log=message=>
        {
            if(ui.CheckAccess())context.Log(message);
            else if(!ui.HasShutdownStarted)ui.BeginInvoke(new Action(()=>context.Log(message)),DispatcherPriority.Background);
        }};
        settings=context.InitialSettings;
        workerThread=new Thread(()=>
        {
            bool published=false;
            try
            {
                workerDispatcher=Dispatcher.CurrentDispatcher;
                InitializeWorker();workerReady.Set();published=true;Dispatcher.Run();
            }
            catch(Exception e){workerFailure=e;if(!published)workerReady.Set();else this.context.Log("Gameplay worker stopped: "+e.Message);}
            finally{try{StopCore();}finally{workerStopped=true;}}
        }){IsBackground=true,Name="Latte gameplay"};
        workerThread.SetApartmentState(ApartmentState.STA);workerThread.Start();workerReady.Wait();
        if(workerFailure!=null)throw new InvalidOperationException("Gameplay worker could not initialize",workerFailure);
    }
    void InitializeWorker()
    {
        input=new InputEdges(()=>visible&&!disposed&&Volatile.Read(ref inputTarget)!=0&&GetForegroundWindow().ToInt64()==Volatile.Read(ref inputTarget));
        ConfigureInput();
        try{input.Start();}catch(InvalidOperationException e){context!.Log(e.Message+"; polling fallback active");}
        try{frameClock=new HighResolutionTicker(QueueTick);}
        catch(Win32Exception e)
        {
            context!.Log("Precise frame clock unavailable: "+e.Message+"; dispatcher fallback active");
            timer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(1)};timer.Tick+=Tick;
        }
        Report("Waiting for a supported live experience");
    }
    void QueueTick()
    {
        if(disposed||!visible||workerDispatcher==null||workerDispatcher.HasShutdownStarted||Interlocked.Exchange(ref tickQueued,1)!=0)return;
        try{workerDispatcher.BeginInvoke(new Action(()=>{try{Tick(null,EventArgs.Empty);}finally{Volatile.Write(ref tickQueued,0);}}),DispatcherPriority.Input);}
        catch(InvalidOperationException){Volatile.Write(ref tickQueued,0);}
    }
    void Cadence(bool enabled){frameClock?.SetEnabled(enabled);if(enabled)timer?.Start();else timer?.Stop();}
    public void ApplySettings(SettingsChange change)
    {
        if(disposed)return;
        if(workerStopped)throw new InvalidOperationException("Gameplay worker is stopped",workerFailure);
        if(workerDispatcher!=null&&!workerDispatcher.CheckAccess())workerDispatcher.Invoke(()=>ApplyCore(change));else ApplyCore(change);
    }
    void ApplyCore(SettingsChange change)
    {
        settings=change.Settings;profilePlace=change.PlaceId;writeBlocked=false;speedRejected=false;
        ConfigureInput();
        if(settings.Toggle("silent.enabled"))context?.Log("Silent aim armed: mouse writes stay gated until MouseService.MousePosition calibrates against the cursor");
        SafeRestore();scene.Dispose();aimLatched=false;stickyTarget=0;held.Clear();trigger.Reset();inputPrimed=false;
        if(visible)Cadence(true);
    }
    public void SetViewport(OverlayViewport viewport)
    {
        if(disposed)return;
        if(workerStopped)throw new InvalidOperationException("Gameplay worker is stopped",workerFailure);
        visible=viewport.Visible;
        if(workerDispatcher!=null&&!workerDispatcher.CheckAccess())workerDispatcher.BeginInvoke(new Action(()=>ViewportCore(viewport)),DispatcherPriority.Send);
        else ViewportCore(viewport);
    }
    void ViewportCore(OverlayViewport viewport)
    {
        if(disposed)return;
        visible=viewport.Visible;
        if(visible)Cadence(true);
        else{Cadence(false);Timing(false);SafeRestore();scene.Dispose();held.Clear();input?.Reset();inputPrimed=false;aimLatched=false;stickyTarget=0;trigger.Reset();GameState.Frame=null;}
    }
    void Report(string message)
    {
        GameState.Status=message;
        if(status==message)return;status=message;context?.Log(message);
    }
    void Connect()
    {
        if(memory!=null||DateTime.UtcNow<nextConnect)return;
        nextConnect=DateTime.UtcNow.AddSeconds(2);
        foreach(var process in Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            try{memory=new(process);reader=new(memory);Report("Pinned client connected; reading game state");return;}
            catch{process.Dispose();throw;}
        }
    }
    void Tick(object? sender,EventArgs args)
    {
        if(!visible||disposed||context!.Lifetime.IsCancellationRequested)return;
        double now=clock.Elapsed.TotalSeconds,dt=Math.Clamp(now-last,0,.1);last=now;
        try
        {
            input?.BeginFrame();
            if(settings!=null)
            {
                bool pressed=Pressed(settings.Text("misc.key"));
                if(inputPrimed&&pressed){GameState.Paused=!GameState.Paused;SafeRestore();held.Clear();trigger.Reset();aimLatched=false;}
                inputPrimed=true;
                if(GameState.Paused){SafeRestore();scene.Dispose();GameState.Frame=null;Report("Paused · press "+settings.Text("misc.key")+" to resume");return;}
            }
            if(settings==null||!WantsGameData(settings))
            {
                Cadence(false);
                Timing(false);
                SafeRestore();scene.Dispose();GameState.Frame=null;memory?.Dispose();memory=null;reader=null;previous=null;Volatile.Write(ref inputTarget,0);
                Report("All gameplay features off");return;
            }
            Timing(true);
            Connect();if(reader==null||memory==null)return;
            Volatile.Write(ref inputTarget,memory.Window.ToInt64());
            var frame=reader.ReadFrame(settings!.Toggle("esp.skeleton")||settings.Toggle("aim.enabled")||settings.Toggle("silent.enabled"));
            double readMilliseconds=(clock.Elapsed.TotalSeconds-now)*1000;
            if(frame==null){GameState.Frame=null;SafeRestore();Report(reader.Status);return;}
            if(profilePlace!=0&&profilePlace!=frame.PlaceId){SafeRestore();GameState.Frame=null;Report("Waiting for this game's saved settings");return;}
            if(previous!=null&&(previous.Local.Character!=frame.Local.Character||previous.Model!=frame.Model||previous.Camera!=frame.Camera)){SafeRestore();aimLatched=false;stickyTarget=0;trigger.Reset();held.Clear();}
            previous=frame;
            if(WantsScene(settings))frame=frame with{Scene=scene.Update(frame,memory.Id,now)};else scene.Dispose();
            GameState.Frame=frame;
            bool focused=GetForegroundWindow()==memory.Window;
            if(writeBlocked&&now>=blockedUntil)writeBlocked=false;
            if(!focused||writeBlocked)
            {SafeRestore();aimLatched=false;stickyTarget=0;trigger.Reset();held.Clear();input?.Reset();inputPrimed=false;Report("Live data ready · actions inactive");return;}
            if(!reader.StillCurrent(frame)){SafeRestore();trigger.Reset();return;}
            bool cameraWasActive=freeCamera.Active;
            double actionStarted=clock.Elapsed.TotalSeconds;
            Camera(frame,(float)dt);
            if(cameraWasActive!=freeCamera.Active)
            {Restore(frame);utilities.Reset();trigger.Reset();aimLatched=false;stickyTarget=0;GameState.Frame=null;return;}
            if(freeCamera.Active){Restore(frame);trigger.Reset();aimLatched=false;stickyTarget=0;}
            else
            {
                Aim(frame,(float)dt);Silent(frame,now);Trigger(frame,now);
                if(settings!.Toggle("move.enabled"))Move(frame,(float)dt);
                else{if(settings.Toggle("move.flight")&&Pressed(settings.Text("move.fly")))context?.Log("Flight key received · enable Movement to use armed flight");Restore(frame);}
            }
            utilities.Tick(frame,settings!,now,UtilityActions.IdleMilliseconds(),Down,!freeCamera.Active,()=>GetForegroundWindow()==memory.Window);
            if(WantsWorld(settings))world.Apply(memory,frame,settings);
            if(diagnostics&&now>=nextDiagnostic)
            {
                nextDiagnostic=now+.1;
                var p=frame.Local.Position;
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"gameplay-diagnostics.csv"),FormattableString.Invariant($"{now:F3},{dt:F4},{flying},{freeCamera.Active},{p.X:F4},{p.Y:F4},{p.Z:F4},{(clock.Elapsed.TotalSeconds-now)*1000:F2},{readMilliseconds:F2},{(clock.Elapsed.TotalSeconds-actionStarted)*1000:F2}\n"));
            }
            Report($"Live data ready · {frame.Others.Length} remote avatars · "+(freeCamera.Active?"free camera (IJKL / UO / arrows / RMB)":flying?"flight active":"actions ready")+(WantsScene(settings)?" · "+scene.Status:"")+(settings.Toggle("silent.enabled")?" · "+silent.Status:""));
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException or ArgumentException)
        {
            GameState.Frame=null;writeBlocked=true;blockedUntil=now+1;
            trigger.Reset();aimLatched=false;stickyTarget=0;held.Clear();
            Report("Game access stopped: "+e.Message+" · retrying; press the flight key again");
            SafeRestore();scene.Dispose();memory?.Dispose();memory=null;reader=null;previous=null;collision.Clear();walkSpeed=null;
        }
    }
    internal static bool WantsWorld(ControlSettings settings)=>settings.Toggle("world.bright")||settings.Toggle("world.fog")||settings.Toggle("world.shadow")||settings.Toggle("world.camera.enabled");
    internal static bool WantsScene(ControlSettings settings)=>settings.Toggle("esp.enabled")&&settings.Toggle("esp.items")
        ||settings.Toggle("aim.enabled")&&settings.Toggle("aim.visible")||settings.Toggle("move.enabled")&&settings.Toggle("move.teleport")
        ||settings.Toggle("trigger.enabled")&&settings.Toggle("trigger.visible")||settings.Toggle("silent.enabled")&&settings.Toggle("silent.wall")||settings.Toggle("misc.interact");
    internal static bool WantsGameData(ControlSettings settings)=>settings.Toggle("esp.enabled")||settings.Toggle("aim.enabled")||settings.Toggle("move.enabled")||settings.Toggle("trigger.enabled")||settings.Toggle("silent.enabled")||WantsWorld(settings)
        ||settings.Toggle("world.free.enabled")||settings.Toggle("misc.interact")||settings.Toggle("misc.afk");
    void Camera(GameFrame frame,float dt)
    {
        if(settings==null||memory==null||reader==null)return;
        if(!settings.Toggle("world.free.enabled"))
        {freeCamera.Stop(memory,reader);rawMouse.Dispose();return;}
        if(Pressed(settings.Text("world.free")))
        {
            if(freeCamera.Active){freeCamera.Stop(memory,reader);rawMouse.Dispose();return;}
            rawMouse.Start();freeCamera.Start(memory,reader,frame);
        }
        if(!freeCamera.Active)return;
        var mouse=rawMouse.Consume();if(!Down(2))mouse=default;
        mouse+=new Vector2((ActiveKey(0x27)?1:0)-(ActiveKey(0x25)?1:0),(ActiveKey(0x28)?1:0)-(ActiveKey(0x26)?1:0))*dt*1000;
        freeCamera.Step(memory,reader,frame,(ActiveKey(0x49)?1:0)-(ActiveKey(0x4b)?1:0),(ActiveKey(0x4c)?1:0)-(ActiveKey(0x4a)?1:0),
            (ActiveKey(0x55)?1:0)-(ActiveKey(0x4f)?1:0),mouse,(float)settings.Number("world.free.speed"),dt);
    }
    void Aim(GameFrame frame,float dt)
    {
        if(settings==null||memory==null||!settings.Toggle("aim.enabled")){stickyTarget=0;aimLatched=false;mouseAim.Reset();return;}
        if(Pressed(settings.Text("aim.toggle")))aimLatched=!aimLatched;
        if(!aimLatched&&!Down(KeyCode(settings.Text("aim.key")))){stickyTarget=0;mouseAim.Reset();return;}
        bool visibility=settings.Toggle("aim.visible");
        if(visibility&&frame.Scene?.Complete!=true){stickyTarget=0;mouseAim.Reset();return;}
        if(!GetClientRect(memory.Window,out var bounds)){mouseAim.Reset();return;}
        var target=Targeting.Select(frame,bounds.Right,bounds.Bottom,settings.Number("aim.fov"),settings.Toggle("aim.team"),settings.Text("aim.bone"),settings.Toggle("aim.sticky")?stickyTarget:0,
            visibility?(_,point)=>SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,point):null);
        if(target==null){stickyTarget=0;mouseAim.Reset();return;}stickyTarget=target.Player;
        var point=Targeting.Point(target,settings.Text("aim.bone"),frame.ViewProjection,bounds.Right,bounds.Bottom);
        if(settings.Text("aim.method")=="Mouse")
        {
            if(!GameState.Project(point,frame.ViewProjection,bounds.Right,bounds.Bottom,out var spot)){mouseAim.Reset();return;}
            var (mx,my)=mouseAim.Step(target.Player,spot-new Vector2(bounds.Right/2f,bounds.Bottom/2f),clock.Elapsed.TotalSeconds,settings.Number("aim.smooth"),settings.Text("aim.type"));
            if(mx==0&&my==0)return;
            if(GetForegroundWindow()!=memory.Window||!reader!.StillCurrent(frame)){mouseAim.Reset();return;}
            try{TriggerInput.Move(mx,my);}
            catch(Win32Exception e){mouseAim.Reset();context?.Log("Mouse aim input was blocked: "+e.Message);}
            return;
        }
        var forward=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);
        var direction=Targeting.SmoothDirection(forward,point-frame.CameraPosition,settings.Number("aim.smooth"),dt,settings.Text("aim.type"));
        // Angle between the current and requested look; tiny errors are skipped so the camera does not jitter on target,
        // and smoothed modes cap turn speed so a stale frame or a target swap cannot snap the view.
        float turn=MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(forward),Vector3.Normalize(direction)),-1f,1f));
        if(turn<.0017f)return;
        if(settings.Text("aim.type")!="Instant"&&settings.Number("aim.smooth")>0)
        {
            float limit=MaxTurnPerSecond*Math.Max(dt,.001f);
            if(turn>limit)direction=Vector3.Normalize(Vector3.Lerp(Vector3.Normalize(forward),Vector3.Normalize(direction),limit/turn));
        }
        memory.Write(frame.Camera+GameLayout.CameraRotation,Rotation9.LookAt(frame.CameraPosition,frame.CameraPosition+direction));
    }
    // Radians per second; uncalibrated, chosen so a 90 degree flick takes about a tenth of a second.
    const float MaxTurnPerSecond=15f;
    Vector3 Lead(Avatar avatar)
    {
        var velocity=memory!.Read<Vector3>(avatar.Primitive+GameLayout.Velocity);
        return GameState.Finite(velocity)&&velocity.Length()<300?velocity*SilentAim.LeadSeconds:Vector3.Zero;
    }
    void ReleaseSilent(bool physical)
    {
        silentSequence.Reset();silentPulse.Reset(physical);silentGrace=0;
        if(memory!=null&&GetCursorPos(out var point)&&ScreenToClient(memory.Window,ref point))silent.Release(memory,new Vector2(point.X,point.Y));
        else silent.Release(null,null);
    }
    void Silent(GameFrame frame,double now)
    {
        if(settings==null||memory==null)return;
        bool physical=PhysicalLeftDown();
        if(!settings.Toggle("silent.enabled")){ReleaseSilent(physical);return;}
        if(!GetCursorPos(out var point)||!ScreenToClient(memory.Window,ref point)||!GetClientRect(memory.Window,out var bounds)||bounds.Right<=0||bounds.Bottom<=0)
        {ReleaseSilent(physical);return;}
        bool wall=settings.Toggle("silent.wall");
        if(wall&&frame.Scene?.Complete!=true){ReleaseSilent(physical);silent.Block("Silent aim gated: wall check needs a complete scene snapshot");return;}
        var cursor=new Vector2(point.X,point.Y);
        bool autoKey=settings.Toggle("silent.auto")&&Down(KeyCode(settings.Text("silent.key")));
        var pick=silent.Pick(memory,frame,settings,cursor,bounds.Right,bounds.Bottom,physical||autoKey||silentPulse.Held,now,
            wall?(_,world)=>SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,world):null,Lead);
        bool fire=autoKey&&pick!=null&&silentSequence.Step(pick.Avatar.Player,true,now,.03,1);
        if(!autoKey||pick==null)silentSequence.Reset();
        if(fire&&!(GetForegroundWindow()==memory.Window&&reader!.StillCurrent(frame))){silentSequence.Reset();fire=false;}
        silentPulse.Tick(fire,physical,now);
        if(pick!=null&&(physical||silentPulse.Held))silentGrace=now+.03;
        silent.Apply(memory,pick,pick!=null&&(physical||silentPulse.Held||now<silentGrace),cursor);
    }
    void Trigger(GameFrame frame,double now)
    {
        if(settings==null||memory==null)return;
        bool physical=PhysicalLeftDown();clickPulse.Tick(false,physical,now);
        bool active=settings.Toggle("trigger.enabled")&&Down(KeyCode(settings.Text("trigger.key")))&&!physical;
        ulong target=0;
        if(active&&GetClientRect(memory.Window,out var bounds))
            target=Targeting.UnderCrosshair(frame,bounds.Right,bounds.Bottom,settings.Toggle("aim.team"),
                settings.Toggle("trigger.visible")?avatar=>frame.Scene!=null&&SceneGeometry.Visible(frame.Scene,frame.CameraPosition,avatar.Position):null)?.Player??0;
        if(trigger.Step(target,active,now,settings.Number("trigger.delay")/1000,(int)settings.Number("trigger.burst")))
        {
            if(GetForegroundWindow()==memory.Window&&reader!.StillCurrent(frame))clickPulse.Tick(true,physical,now);
            else trigger.Reset();
        }
        if(!active||target==0)clickPulse.Reset(physical);
    }
    bool PhysicalLeftDown()=>input?.Running==true?input.LeftPhysicalDown:Down(1)&&!clickPulse.Held;
    bool Down(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    void Timing(bool enabled)
    {
        if(enabled&&!preciseTiming&&!timingUnavailable)
        {
            preciseTiming=timeBeginPeriod(1)==0;
            if(!preciseTiming){timingUnavailable=true;context?.Log("Precise update timing unavailable");}
        }
        else if(!enabled&&preciseTiming){timeEndPeriod(1);preciseTiming=false;}
    }
    bool ActiveKey(int key)=>Down(key)||input?.Pressed(key)==true;
    void ConfigureInput()
    {
        if(input==null||settings==null)return;
        var keys=new[]{"aim.toggle","move.fly","move.jump","move.tp","world.free","misc.key"}.Select(k=>KeyCode(settings.Text(k)));
        if(settings.Toggle("move.enabled")&&settings.Toggle("move.flight"))keys=keys.Concat(new[]{0x57,0x41,0x53,0x44,0x20,0xa2});
        if(settings.Toggle("world.free.enabled"))keys=keys.Concat(new[]{0x49,0x4b,0x4c,0x4a,0x55,0x4f,0x25,0x26,0x27,0x28});
        input.Configure(keys.Where(k=>k!=0).Distinct().ToArray());
    }
    bool Pressed(string binding)
    {
        int key=KeyCode(binding);if(key==0)return false;
        // Hook edges and asynchronous polling can arrive in different frames.
        // Combining them toggled a single physical press twice. Poll only when
        // event capture failed to start.
        if(input?.Running==true)return input.Pressed(key);
        bool current=Down(key),previous=held.TryGetValue(key,out var old)&&old;held[key]=current;return current&&!previous;
    }
    internal static int KeyCode(string binding)
    {
        if(binding.StartsWith("Mouse ",StringComparison.Ordinal)&&int.TryParse(binding.AsSpan(6),out var mouse))
            return mouse switch{1=>1,2=>2,3=>4,4=>5,5=>6,_=>0};
        return Enum.TryParse<Key>(binding,out var key)&&Enum.IsDefined(key)&&key!=Key.Delete?KeyInterop.VirtualKeyFromKey(key):0;
    }
    void Move(GameFrame f,float dt)
    {
        if(settings==null||memory==null)return;
        bool wasFlying=flying;
        if(Pressed(settings.Text("move.fly"))&&settings.Toggle("move.flight")){flying=!flying;flightPath.Reset();context?.Log("Flight key received · "+(flying?"on":"off"));}
        if(!settings.Toggle("move.flight")){flying=false;flightPath.Reset();}
        if(wasFlying&&!flying)RestoreFlight(f);
        if(flying)
        {
            jump.Restore(memory,reader!,f);
            var velocity=FlightVelocity(f.CameraRotation,(ActiveKey(0x57)?1:0)-(ActiveKey(0x53)?1:0),
                (ActiveKey(0x44)?1:0)-(ActiveKey(0x41)?1:0),(ActiveKey(0x20)?1:0)-(ActiveKey(0xa2)?1:0),(float)settings.Number("move.flight.speed"));
            FlightStep(f,velocity,dt);
        }
        if(settings.Toggle("move.noclip"))ApplyNoclip(f);
        else RestoreCollisions(f);
        if(settings.Toggle("move.speed.enabled")&&!speedRejected)
        {
            walkSpeed??=memory.Read<float>(f.Local.Humanoid+GameLayout.WalkSpeed);
            walkSpeedMirror??=memory.Read<float>(f.Local.Humanoid+GameLayout.WalkSpeedMirror);
            if(!float.IsFinite(walkSpeed.Value)||walkSpeed.Value is <0 or >500||!float.IsFinite(walkSpeedMirror.Value)||Math.Abs(walkSpeedMirror.Value-walkSpeed.Value)>.05f)
                throw new InvalidOperationException("Walk speed fields failed consistency validation");
            float current=memory.Read<float>(f.Local.Humanoid+GameLayout.WalkSpeed);
            if(lastSpeedWrite.HasValue&&Math.Abs(current-lastSpeedWrite.Value)>.1f)
            {
                RestoreSpeed(f);speedRejected=true;
                context?.Log("Speed stopped: the game changed WalkSpeed; re-arm after checking game behavior");
            }
            else
            {
                float desired=walkSpeed.Value*(float)settings.Number("move.speed");
                float requested=current+Math.Clamp(desired-current,-8*dt,8*dt);
                memory.Write(f.Local.Humanoid+GameLayout.WalkSpeed,requested);
                try{memory.Write(f.Local.Humanoid+GameLayout.WalkSpeedMirror,requested);lastSpeedWrite=requested;}
                catch{memory.Write(f.Local.Humanoid+GameLayout.WalkSpeed,current);throw;}
            }
        }
        else if(walkSpeed.HasValue)RestoreSpeed(f);
        jump.Tick(memory,reader!,f,!flying&&settings.Toggle("move.infinitejump")&&Pressed(settings.Text("move.jump")),!flying&&settings.Toggle("move.infinitejump"),clock.Elapsed.TotalSeconds);
        if(Pressed(settings.Text("move.tp"))&&settings.Toggle("move.teleport"))TeleportSurface(f);
    }
    IEnumerable<(ulong Part,ulong Primitive)> Parts(GameFrame f)
    {
        var pending=new Stack<ulong>(memory!.Children(f.Local.Character,256));var seen=new HashSet<ulong>();
        while(pending.Count>0)
        {
            ulong part=pending.Pop();if(!seen.Add(part))continue;
            if(seen.Count>512)throw new InvalidOperationException("Avatar hierarchy exceeds the bounded part traversal");
            string type=memory.Class(part);
            if(SceneReader.IsPart(type))
            {
                ulong primitive=memory.Pointer(part+GameLayout.Primitive);
                if(ProcessMemory.Valid(primitive))yield return(part,primitive);
            }
            // Equipped tools are separate assemblies; do not teleport or noclip their contents.
            if(type!="Tool")foreach(ulong child in memory.Children(part,256))pending.Push(child);
        }
    }
    void ApplyNoclip(GameFrame f)
    {
        foreach(var (part,primitive) in Parts(f))
        {
            byte flags=memory!.Read<byte>(primitive+GameLayout.Flags);
            if(!collision.ContainsKey(part))collision[part]=(primitive,(flags&8)!=0);
            if((flags&8)!=0)memory.Write(primitive+GameLayout.Flags,(byte)(flags&~8));
        }
    }
    void RestoreCollisions(GameFrame f)
    {
        Exception? failure=null;
        foreach(var (part,saved) in collision)
        {
            try
            {
                if(memory!.Pointer(part+GameLayout.Primitive)!=saved.Primitive)continue;
                byte flags=memory.Read<byte>(saved.Primitive+GameLayout.Flags);
                memory.Write(saved.Primitive+GameLayout.Flags,(byte)(saved.Collidable?flags|8:flags&~8));
            }
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}
        }
        collision.Clear();
        if(failure!=null)throw new InvalidOperationException("Some collision states could not be restored",failure);
    }
    void TeleportSurface(GameFrame f)
    {
        if(memory==null||f.Scene?.Complete!=true){context?.Log("Click TP needs a fresh, complete scene snapshot");return;}
        if(!GetCursorPos(out var point)||!ScreenToClient(memory.Window,ref point)||!GetClientRect(memory.Window,out var bounds)
            ||!SceneGeometry.Ray(f.ViewProjection,point.X,point.Y,bounds.Right,bounds.Bottom,out _,out var direction))return;
        var hit=SceneGeometry.Cast(f.Scene,f.CameraPosition,direction,500,true);
        if(hit==null){context?.Log("Click TP found no supported part surface (Terrain is unavailable)");return;}
        var sceneReader=new SceneReader(memory);var currentSurface=sceneReader.CurrentPart(hit.Value.Part.Instance);
        if(currentSurface.Primitive!=hit.Value.Part.Primitive||Vector3.Distance(currentSurface.Position,hit.Value.Part.Position)>.1f
            ||currentSurface.Size!=hit.Value.Part.Size||currentSurface.Rotation!=hit.Value.Part.Rotation)
        {context?.Log("Click TP surface moved; retry with a fresh snapshot");return;}
        var minimum=new Vector3(float.PositiveInfinity);var maximum=new Vector3(float.NegativeInfinity);
        foreach(var (part,_) in Parts(f))
        {
            var body=sceneReader.CurrentPart(part);var extent=SceneGeometry.WorldExtent(body);
            if(body.Size.Length()>100)
                throw new InvalidOperationException("Avatar bounds validation failed");
            minimum=Vector3.Min(minimum,body.Position-extent);maximum=Vector3.Max(maximum,body.Position+extent);
        }
        var avatarSize=maximum-minimum;
        if(!SceneGeometry.Landing(f.Scene,hit.Value,avatarSize,out var destination))
        {context?.Log("Click TP rejected an uncertain/steep surface or blocked landing space");return;}
        TranslateAvatar(f,destination-(minimum+maximum)*.5f);
    }
    internal void FlightStep(GameFrame f,Vector3 velocity,float dt)
    {
        if(memory==null||reader==null||!reader.StillCurrent(f)||!GameState.Finite(velocity)||velocity.Length()>151||dt is <0 or >.1f)throw new InvalidOperationException("Flight state validation failed");
        if(!flightEvaluate.HasValue)
        {
            byte evaluate=memory.Read<byte>(f.Local.Humanoid+GameLayout.EvaluateStateMachine),platform=memory.Read<byte>(f.Local.Humanoid+GameLayout.PlatformStand);
            if(evaluate>1||platform>1)throw new InvalidOperationException("Flight Humanoid state failed validation");
            flightHumanoid=f.Local.Humanoid;flightPrimitive=f.Local.Primitive;
            flightEvaluate=evaluate;flightPlatform=platform;
        }
        if(flightHumanoid!=f.Local.Humanoid||flightPrimitive!=f.Local.Primitive)throw new InvalidOperationException("Flight avatar changed");
        memory.Write(f.Local.Humanoid+GameLayout.PlatformStand,(byte)1);
        memory.Write(f.Local.Humanoid+GameLayout.EvaluateStateMachine,(byte)0);
        var target=flying?flightPath.Step(f.Local.Position,velocity,dt):f.Local.Position+velocity*dt;
        var actual=memory.Read<Vector3>(f.Local.Primitive+GameLayout.Position);
        var error=target-actual;
        if(!GameState.Finite(actual)||error.Length()>8)
            throw new InvalidOperationException("Flight stopped: avatar moved away from its flight anchor");
        float gravity=memory.Read<float>(f.Workspace+GameLayout.WorkspaceGravity);
        if(!float.IsFinite(gravity)||gravity is <0 or >1000)throw new InvalidOperationException("Flight gravity validation failed");
        // Drive the assembly velocity instead of rewriting independently simulated
        // body transforms, which can generate large joint-correction impulses.
        var correction=error*12;
        if(correction.Length()>40)correction=Vector3.Normalize(correction)*40;
        var requested=velocity+correction+Vector3.UnitY*gravity*Math.Clamp(dt,0,.03f)*.5f;
        memory.Write(f.Local.Primitive+GameLayout.Velocity,requested);
    }
    internal void TranslateAvatar(GameFrame f,Vector3 delta)
    {
        ApplyTranslation(f,delta,Vector3.Zero);
        context!.Log("Avatar translation requested; server behavior is not inferred from the local write");
        if(flying)flightPath.Shift(delta);
    }
    void ApplyTranslation(GameFrame f,Vector3 delta,Vector3 velocity)
    {
        if(memory==null||reader==null||!reader.StillCurrent(f)||!GameState.Finite(delta)||delta.Length()>500||!GameState.Finite(velocity))throw new InvalidOperationException("Avatar translation validation failed");
        var original=memory.Read<PrimitiveMotion>(f.Local.Primitive+GameLayout.Position);
        if(!GameState.Finite(original.Position)||!GameState.Finite(original.Velocity))throw new InvalidOperationException("Avatar transform validation failed");
        try
        {
            memory.Write(f.Local.Primitive+GameLayout.Position,new PrimitiveMotion{Position=original.Position+delta,Velocity=velocity});
        }
        catch
        {
            if(reader!.AvatarCurrent(f))
                try{memory.Write(f.Local.Primitive+GameLayout.Position,original);}
                catch(Win32Exception){context!.Log("Teleport rollback could not restore the root");}
            throw;
        }
    }
    internal static Vector3 FlightVelocity(Matrix4x4 rotation,float forwardAxis,float sideAxis,float verticalAxis,float speed)
    {
        if(!float.IsFinite(speed)||speed<0||speed>150)throw new ArgumentException("Invalid flight speed");
        var right=new Vector3(rotation.M11,rotation.M21,rotation.M31);
        var forward=-new Vector3(rotation.M13,rotation.M23,rotation.M33);
        var direction=right*Math.Clamp(sideAxis,-1,1)+forward*Math.Clamp(forwardAxis,-1,1)+Vector3.UnitY*Math.Clamp(verticalAxis,-1,1);
        if(!GameState.Finite(direction))throw new ArgumentException("Invalid flight basis");
        if(direction.LengthSquared()>1)direction=Vector3.Normalize(direction);
        return direction*speed;
    }
    internal static bool TryPlaneTarget(Matrix4x4 view,float x,float y,int width,int height,float plane,out Vector3 target)
    {
        target=default;if(width<=0||height<=0||x<0||y<0||x>=width||y>=height||!Matrix4x4.Invert(view,out var inverse))return false;
        inverse=Matrix4x4.Transpose(inverse);
        Vector3 Unproject(float z)
        {
            var v=Vector4.Transform(new Vector4(2*x/width-1,1-2*y/height,z,1),inverse);
            return Math.Abs(v.W)<1e-6f?new Vector3(float.NaN):new Vector3(v.X,v.Y,v.Z)/v.W;
        }
        var from=Unproject(0);var to=Unproject(1);var direction=to-from;
        if(!GameState.Finite(from)||!GameState.Finite(to)||Math.Abs(direction.Y)<1e-6f)return false;
        float t=(plane-from.Y)/direction.Y;if(t<0)return false;
        target=from+direction*t;return GameState.Finite(target);
    }
    void Restore(GameFrame frame)
    {
        Exception? failure=null;
        void Try(Action action){try{action();}catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}}
        Try(()=>RestoreCollisions(frame));
        Try(()=>RestoreSpeed(frame));
        Try(()=>RestoreFlight(frame));
        Try(()=>jump.Restore(memory!,reader!,frame));
        if(failure!=null)throw new InvalidOperationException("Some movement properties could not be restored",failure);
    }
    void RestoreFlight(GameFrame frame)
    {
        if(memory==null)return;
        Exception? failure=null;
        void Attempt(Action action){try{action();}catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}}
        try
        {
            if(flightHumanoid==frame.Local.Humanoid&&flightPrimitive==frame.Local.Primitive)
            {
                Attempt(()=>memory.Write(frame.Local.Primitive+GameLayout.Velocity,Vector3.Zero));
                if(flightPlatform.HasValue)Attempt(()=>memory.Write(frame.Local.Humanoid+GameLayout.PlatformStand,flightPlatform.Value));
                if(flightEvaluate.HasValue)Attempt(()=>memory.Write(frame.Local.Humanoid+GameLayout.EvaluateStateMachine,flightEvaluate.Value));
            }
        }
        finally
        {
            flying=false;flightPath.Reset();flightEvaluate=null;flightPlatform=null;flightHumanoid=0;flightPrimitive=0;
        }
        if(failure!=null)throw new InvalidOperationException("Flight state could not be completely restored",failure);
    }
    void RestoreSpeed(GameFrame frame)
    {
        if(memory==null)return;
        Exception? failure=null;
        try
        {
            try{if(walkSpeed.HasValue)memory.Write(frame.Local.Humanoid+GameLayout.WalkSpeed,walkSpeed.Value);}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}
            try{if(walkSpeedMirror.HasValue)memory.Write(frame.Local.Humanoid+GameLayout.WalkSpeedMirror,walkSpeedMirror.Value);}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}
        }
        finally{walkSpeed=null;walkSpeedMirror=null;lastSpeedWrite=null;}
        if(failure!=null)throw new InvalidOperationException("Speed fields could not both be restored",failure);
    }
    void SafeRestore()
    {
        void Attempt(Action action,string component)
        {
            try{action();}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException or ArgumentException)
            {context?.Log(component+" restoration unavailable: "+e.Message);}
        }
        Attempt(utilities.Reset,"Input");
        Attempt(()=>ReleaseSilent(PhysicalLeftDown()),"Silent aim");
        Attempt(()=>clickPulse.Reset(PhysicalLeftDown()),"Trigger input");
        if(reader!=null&&memory!=null)
        {
            Attempt(()=>freeCamera.Stop(memory,reader),"Camera");
            if(previous!=null)
            {
                Attempt(()=>{if(reader.AvatarCurrent(previous))Restore(previous);},"Movement");
                Attempt(()=>world.Restore(memory,reader,previous),"World");
            }
        }
        rawMouse.Dispose();jump.Clear();flying=false;flightPath.Reset();flightEvaluate=null;flightPlatform=null;flightHumanoid=0;flightPrimitive=0;collision.Clear();walkSpeed=null;walkSpeedMirror=null;lastSpeedWrite=null;world.Clear();
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        if(workerDispatcher!=null&&!workerStopped&&!workerDispatcher.HasShutdownStarted)
        {
            if(workerDispatcher.CheckAccess()){StopCore();workerDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);}
            else workerDispatcher.Invoke(()=>{StopCore();workerDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);});
        }
        else StopCore();
        if(workerThread!=null&&workerThread!=Thread.CurrentThread)workerThread.Join(2000);
        if(workerThread?.IsAlive!=true)workerReady.Dispose();
    }
    void StopCore()
    {
        if(coreStopped)return;coreStopped=true;
        frameClock?.Dispose();timer?.Stop();Timing(false);if(timer!=null)timer.Tick-=Tick;
        SafeRestore();input?.Dispose();scene.Dispose();memory?.Dispose();memory=null;GameState.Frame=null;GameState.Paused=false;
    }
}
