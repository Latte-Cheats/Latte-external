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
    // Pre-attach race: a fast poller runs the whole session, grabs the Roblox handle within ~100ms of process start,
    // before Hyperion's DACL locks down. Connect() consumes whatever the race left here instead of opening fresh.
    Thread? raceThread;
    volatile bool raceStop;
    ProcessMemory? racedMemory;
    int racedPid;
    readonly object raceLock=new();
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
    readonly LuauProbe probe=new();
    readonly FireDiffProbe fireDiff=new();
    bool probeLatch;
    bool fireDiffLatch;
    double nextProbeAt;
    readonly RageController rage=new();
    readonly KeyActivation rageKey=new();
    readonly TriggerPulse ragePulse=new(TriggerInput.Button);
    readonly RageHold rageHold=new();
    ulong ragePrefer;
    string rageStatus="Rage idle";
    bool rageWallSkipped;
    Rotation9? flickSaved,flickAimed;
    ulong flickCamera;
    (int X,int Y)? rageCursorSaved;
    Vector3? rageHome;
    ulong rageHomePrimitive;
    double rageSeen=-10;
    int rageHeld;
    string lastRestoreMessage="";
    double lastRestoreAt=-10;
    readonly MouseAimController rageMouse=new();
    readonly RageStrike strike=new();
    Vector3 strikeSpot,awaySpot,strikeForward,strikeEye,strikeBias,strikeBiasCam;double strikeStart,strikeClickAt,learnedWait=.08;int firstStreak,strikeAmmo=-1;
    // Verified strike state: the weapon model (counter, cooldown), measured server latencies, the reach arm, and the shot being tracked.
    readonly RageWeapon weapon=new();readonly RageReach reach=new();readonly RageLatency hitLatency=new(),ammoLatency=new();
    int strikeFireBase,strikeClicks,statHits,statFiredMiss,statDud;bool strikeFired;double strikeFiredAt,strikeFirstClickAt;
    // A fired shot judged "no hit" stays watched for a late health drop: the server can answer after the hit window, and a late hit
    // both corrects the count and teaches the window to be longer.
    bool lateOpen;ulong lateTarget;float lateBase;double lateClickAt,lateUntil;
    // Moving targets: the velocity of the avatar being struck and how far ahead of its replicated position the strike aims.
    readonly RageForesight foresight=new();readonly RageMotion targetMotion=new();float strikeSpeed;
    // The shot being watched for damage; it outlives the strike so the player can leave the moment the click is done.
    bool pendOpen,pendHit;string pendName="";ulong pendTarget;double pendClickAt;float pendBase;int pendShots,pendAmmo;
    readonly Dictionary<ulong,(double At,string? Why)> shieldCache=new();readonly Dictionary<ulong,string> shieldSeen=new();readonly Dictionary<ulong,double> noHitUntil=new();readonly Dictionary<ulong,int> noHitStreak=new();ulong strikeTarget;string strikeName="";
    // Seconds a freshly-seen enemy is treated as spawn-immune. Uncalibrated: an approximation of the server-side
    // ForceField the real client applies on spawn; we have no verified ForceField offset for this build.
    const double SpawnImmunity=5;
    readonly Dictionary<ulong,double> rageFirstSeen=new();
    bool liveRage,liveRageBusy,liveAim,liveTrigger;
    float lastLocalHp=float.NaN;bool autoSafe;
    bool levelPending;double levelUntil,holdOffUntil;int levelSign=-1,abortStreak;float levelPrev=float.NaN;
    float strikeHealth=float.NaN,bestDamage;bool strikeHit;int statStrikes,statFirst,statRetry,statNone;
    readonly HashSet<string> rageIgnore=Targeting.Ignored;bool rageIgnoreLoaded;
    bool rageArmedLogged;string rageIdleWhy="";
    bool skyHold,reloading,reloadKeyDown;int reloadCode,returnFailures;double noTargetSince;double reloadNext,reloadRelease,ammoAt,notFacingSince;ulong faceTarget;AmmoReader.Ammo? ammo;
    // The one fixed place every strike returns to: where the player stood when rage was armed (or after a respawn).
    Vector3? safeSpawn;ulong safeSpawnPrimitive;bool teamNoted;
    double rageNextShot,rageLockLog;
    string rageLockState="";
    (int X,int Y) rageCursorCenter;
    bool triggerWallSkipped;
    InputEdges? input;
    long inputTarget;
    bool inputPrimed;
    bool aimLatched;
    float? walkSpeed;
    float? walkSpeedMirror,lastSpeedWrite;
    bool speedRejected;
    // flightWanted is the user's switch: only the flight key, disabling the flight option or Movement, or shutdown clear it.
    // flying is the live state and drops whenever movement is restored (focus loss, respawn, a retry), then re-arms.
    bool flying,flightWanted,writeBlocked;
    double lastFlightSkip=-10;
    readonly KeyActivation aimKey=new(),triggerKey=new();
    // Noclip and walk-speed each run through their own KeyActivation gate so Always / Toggle / Hold work the same
    // way they do for Aim and Rage. Enabled in the card means armed; the key decides whether the write fires this tick.
    readonly KeyActivation noclipKey=new(),moveSpeedKey=new();
    double blockedUntil;
    bool visibilitySkipped;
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
    // Humanization state. humanRng is seeded once per session so patterns don't correlate across runs.
    // reactionUntil is in seconds since clock start; when > clock.Elapsed, aim motion is suppressed.
    readonly Random humanRng=new(unchecked((int)DateTime.UtcNow.Ticks));
    double reactionUntil;
    ulong profilePlace;
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool GetCursorPos(out CursorPoint p);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref CursorPoint p);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref CursorPoint p);
    [DllImport("user32.dll")]static extern bool SetCursorPos(int x,int y);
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
        raceThread=new Thread(RaceLoop){IsBackground=true,Name="Latte attach race",Priority=ThreadPriority.Highest};
        raceThread.Start();
        StartWmiProcessWatch();
    }
    // Pre-attach race loop. Polls Roblox process list every 100 ms. A fresh PID — one we haven't opened yet — gets an
    // immediate OpenProcess attempt. Winning requires catching Roblox inside Hyperion's grace window (~500 ms from
    // process start). The resulting ProcessMemory is parked in racedMemory for Connect() to pick up on the worker thread.
    System.Management.ManagementEventWatcher? wmiWatcher;
    // WMI subscription: __InstanceCreationEvent fires within milliseconds of process creation. First one to grab a
    // handle wins Hyperion's grace window. Fires on the WMI worker thread, which is fine — TryAttach is thread-safe
    // through raceLock.
    void StartWmiProcessWatch()
    {
        try
        {
            var query=new System.Management.WqlEventQuery(
                "SELECT * FROM __InstanceCreationEvent WITHIN 0.05 WHERE TargetInstance ISA 'Win32_Process'");
            wmiWatcher=new System.Management.ManagementEventWatcher(query);
            wmiWatcher.EventArrived+=(_,e)=>
            {
                try
                {
                    var target=(System.Management.ManagementBaseObject)e.NewEvent["TargetInstance"];
                    var name=target["Name"] as string;
                    if(name==null)return;
                    bool match=false;
                    foreach(var expected in RobloxProcessNames)if(string.Equals(name,expected+".exe",StringComparison.OrdinalIgnoreCase)){match=true;break;}
                    if(!match)return;
                    var pidValue=target["ProcessId"];
                    if(pidValue==null)return;
                    int pid=Convert.ToInt32(pidValue);
                    TryAttachPid(pid);
                }
                catch{}
            };
            wmiWatcher.Start();
        }
        catch(Exception x){context?.Log("WMI process watch unavailable: "+x.Message+" · race falls back to 10 ms poll");}
    }
    void TryAttachPid(int pid)
    {
        int held;lock(raceLock)held=racedPid;
        if(pid==held)return;
        Process? process=null;
        try{process=Process.GetProcessById(pid);}catch{return;}
        try
        {
            var mem=new ProcessMemory(process);
            ProcessMemory? discard=null;
            lock(raceLock)
            {
                if(racedMemory==null){racedMemory=mem;racedPid=pid;}
                else discard=mem;
            }
            discard?.Dispose();
        }
        catch{process.Dispose();}
    }
    void RaceLoop()
    {
        var seen=new HashSet<int>();
        while(!raceStop&&!disposed)
        {
            try
            {
                int held;lock(raceLock)held=racedPid;
                var current=new HashSet<int>();
                foreach(var name in RobloxProcessNames)
                {
                    Process[] list;try{list=Process.GetProcessesByName(name);}catch{continue;}
                    foreach(var process in list)
                    {
                        current.Add(process.Id);
                        if(process.Id==held||seen.Contains(process.Id)){process.Dispose();continue;}
                        seen.Add(process.Id);
                        try
                        {
                            var mem=new ProcessMemory(process);
                            ProcessMemory? discard=null;
                            lock(raceLock)
                            {
                                if(racedMemory==null){racedMemory=mem;racedPid=process.Id;}
                                else discard=mem;
                            }
                            discard?.Dispose();
                        }
                        catch{process.Dispose();}
                    }
                }
                seen.IntersectWith(current);
                lock(raceLock)
                {
                    if(racedMemory!=null&&!current.Contains(racedPid))
                    {
                        racedMemory.Dispose();racedMemory=null;racedPid=0;
                    }
                }
            }
            catch{}
            Thread.Sleep(10);
        }
    }
    void InitializeWorker()
    {
        // Each setup step is isolated: if one throws, the module degrades (polling fallback, dispatcher fallback)
        // instead of refusing to initialize at all. The user wants Latte to attach even when, e.g., the hot-key
        // keyboard hook or the high-resolution timer fail - those are optional, attach isn't.
        try
        {
            input=new InputEdges(()=>visible&&!disposed&&Volatile.Read(ref inputTarget)!=0&&GetForegroundWindow().ToInt64()==Volatile.Read(ref inputTarget));
            ConfigureInput();
            try{input.Start();}catch(Exception e){context!.Log(e.Message+"; polling fallback active");}
        }
        catch(Exception e){context!.Log("Input edge tracker unavailable: "+e.Message+"; direct polling only");}
        try{frameClock=new HighResolutionTicker(QueueTick);}
        catch(Exception e)
        {
            context!.Log("Precise frame clock unavailable: "+e.Message+"; dispatcher fallback active");
            try{timer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(1)};timer.Tick+=Tick;}
            catch(Exception e2){context!.Log("Dispatcher fallback also failed: "+e2.Message+"; attach will still try on viewport changes");}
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
        if(visible)
        {
            Cadence(true);
            // Safety net: if InitializeWorker couldn't bring either the HighResolutionTicker or the DispatcherTimer
            // up (any Win32 oddness or scheduler lock), there's nothing to drive Tick. Queue a tick directly off the
            // viewport signal so attach at least runs on each viewport update (~120 ms).
            if(frameClock==null&&timer==null)QueueTick();
        }
        else{Cadence(false);Timing(false);SafeRestore();scene.Dispose();held.Clear();input?.Reset();inputPrimed=false;aimLatched=false;stickyTarget=0;trigger.Reset();GameState.Frame=null;}
    }
    void Report(string message)
    {
        GameState.Status=message;
        if(status==message)return;status=message;context?.Log(message);
    }
    static readonly string[] RobloxProcessNames={"RobloxPlayerBeta","Roblox","Windows10Universal","RobloxPlayerLauncher"};
    void Connect()
    {
        if(memory!=null)return;
        // Preferred path: pick up the handle the background daemon has been holding. Works even if Roblox opened
        // before Latte because the daemon has been running since Windows login.
        var daemonHandle=AttachDaemon.TryAcquireHandle();
        if(daemonHandle.HasValue)
        {
            Process? process=null;
            try{process=Process.GetProcessById(daemonHandle.Value.RobloxPid);}catch{}
            if(process!=null)
            {
                try{memory=new(process,daemonHandle.Value.Handle);reader=new(memory);GameState.Memory=memory;GameState.Attached=true;GameState.ProcessPresent=true;Report("Pinned client connected; reading game state");return;}
                catch(Exception e){process.Dispose();daemonHandle.Value.Handle.Dispose();GameState.Attached=false;Report(e.Message);}
            }
            else daemonHandle.Value.Handle.Dispose();
        }
        ProcessMemory? raced=null;
        lock(raceLock){raced=racedMemory;racedMemory=null;}
        if(raced!=null)
        {
            try{memory=raced;reader=new(memory);GameState.Memory=memory;GameState.Attached=true;GameState.ProcessPresent=true;Report("Pinned client connected; reading game state");return;}
            catch(Exception e){raced.Dispose();GameState.Attached=false;Report(e.Message);}
        }
        if(DateTime.UtcNow<nextConnect)return;
        nextConnect=DateTime.UtcNow.AddSeconds(2);
        var processes=new List<Process>();
        foreach(var name in RobloxProcessNames)try{processes.AddRange(Process.GetProcessesByName(name));}catch{}
        GameState.ProcessPresent=processes.Count>0;
        // Fallback: direct open attempt. Only wins if Roblox started AFTER Latte missed the race poll window, or if the
        // DACL on this system is permissive enough to allow a late open.
        foreach(var process in processes)
        {
            try{memory=new(process);reader=new(memory);GameState.Memory=memory;GameState.Attached=true;Report("Pinned client connected; reading game state");return;}
            catch(Exception e){process.Dispose();GameState.Attached=false;Report(e.Message+" · keep Latte open before launching Roblox so the pre-attach race wins");return;}
        }
        GameState.Attached=false;
    }
    void Tick(object? sender,EventArgs args)
    {
        if(!visible||disposed||context!.Lifetime.IsCancellationRequested)return;
        double now=clock.Elapsed.TotalSeconds,dt=Math.Clamp(now-last,0,.1);last=now;
        GameState.Live=new LiveFeatures(liveRage,liveRageBusy,liveAim,liveTrigger,flying,freeCamera.Active);
        liveRage=liveRageBusy=liveAim=liveTrigger=false;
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
            // Always try to attach so the status pill can report "Attached" even when every feature is still off.
            // The expensive bit (ReadFrame) stays gated behind WantsGameData below.
            Connect();
            if(settings==null||!WantsGameData(settings))
            {
                Cadence(false);
                Timing(false);
                SafeRestore();scene.Dispose();GameState.Frame=null;previous=null;Volatile.Write(ref inputTarget,0);
                Report(memory!=null?"Attached · all features off":"All gameplay features off");return;
            }
            Timing(true);
            if(reader==null||memory==null)return;
            Volatile.Write(ref inputTarget,memory.Window.ToInt64());
            var frame=reader.ReadFrame(
                skeleton:settings!.Toggle("esp.skeleton")||settings.Toggle("aim.enabled")||settings.Toggle("rage.enabled"),
                othersWeapon:false);   // ESP weapon-name toggle was removed; OCR handles local weapon detection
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
                LoadRageIgnore();
                if(GetForegroundWindow()==memory!.Window&&Pressed(settings!.Text("rage.ignore")))RageIgnoreNearest(frame);
                // Rage owns the camera while its shot window is open, so the other camera writers wait.
                if(!Rage(frame,now))Aim(frame,(float)dt);
                Trigger(frame,now);
                if(settings!.Toggle("move.enabled"))Move(frame,(float)dt);
                else{flightWanted=false;if(settings.Toggle("move.flight")&&Pressed(settings.Text("move.fly")))context?.Log("Flight key received · enable Movement to use armed flight");Restore(frame);}
            }
            utilities.Tick(frame,settings!,now,UtilityActions.IdleMilliseconds(),Down,!freeCamera.Active,()=>GetForegroundWindow()==memory.Window);
            if(WantsWorld(settings))world.Apply(memory,frame,settings);
            if(diagnostics&&now>=nextDiagnostic)
            {
                nextDiagnostic=now+.1;
                var p=frame.Local.Position;
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"gameplay-diagnostics.csv"),FormattableString.Invariant($"{now:F3},{dt:F4},{flying},{freeCamera.Active},{p.X:F4},{p.Y:F4},{p.Z:F4},{(clock.Elapsed.TotalSeconds-now)*1000:F2},{readMilliseconds:F2},{(clock.Elapsed.TotalSeconds-actionStarted)*1000:F2}\n"));
            }
            // Pure-external Luau runtime probe. Dumps probe.log next to Latte.exe every 10 seconds AND on
            // F7 edge. Always-on so a log lands even when the hotkey is absorbed by the game.
            bool probeKey=Down(0x76);
            string probeStatus="";
            bool probeFire=(probeKey&&!probeLatch)||now>=nextProbeAt;
            if(probeFire&&memory!=null)
            {
                if(probeKey)probeLatch=true;
                nextProbeAt=now+10;
                try
                {
                    string? err=probe.Run(memory,frame);
                    probeStatus=err==null?$" · probe @ {DateTime.Now:HH:mm:ss}":$" · probe failed: {err}";
                    if(err!=null)context?.Log("Probe failed: "+err);
                }
                catch(Exception pe){probeStatus=" · probe exception: "+pe.Message;context?.Log("Probe exception: "+pe);}
            }
            if(!probeKey)probeLatch=false;

            // F8 edge-trigger: fire-diff probe. First press snapshots, user fires, second press snaps + diffs.
            bool diffKey=Down(0x77);
            if(diffKey&&!fireDiffLatch&&memory!=null)
            {
                fireDiffLatch=true;
                try
                {
                    string? err=fireDiff.Trigger(memory,frame);
                    string msg=err==null?$"fire-diff: {fireDiff.State}":$"fire-diff failed: {err}";
                    context?.Log(msg);
                    probeStatus+=" · "+msg;
                }
                catch(Exception de){context?.Log("fire-diff exception: "+de);probeStatus+=" · fire-diff exception";}
            }
            if(!diffKey)fireDiffLatch=false;

            Report($"Live data ready · {frame.Others.Length} remote avatars · "+(freeCamera.Active?"free camera (IJKL / UO / arrows / RMB)":flying?"flight active":"actions ready")+(WantsScene(settings)?" · "+scene.Status:"")+(settings.Toggle("rage.enabled")?" · "+rageStatus:"")+probeStatus);
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException or ArgumentException)
        {
            GameState.Frame=null;writeBlocked=true;blockedUntil=now+1;
            trigger.Reset();aimLatched=false;stickyTarget=0;held.Clear();
            Report("Game access stopped: "+e.Message+" · retrying; press the flight key again");
            SafeRestore();scene.Dispose();memory?.Dispose();memory=null;GameState.Memory=null;reader=null;previous=null;collision.Clear();walkSpeed=null;
        }
    }
    internal static bool WantsWorld(ControlSettings settings)=>settings.Toggle("world.bright")||settings.Toggle("world.fog")||settings.Toggle("world.shadow")||settings.Toggle("world.camera.enabled");
    internal static bool WantsScene(ControlSettings settings)=>settings.Toggle("esp.enabled")&&settings.Toggle("esp.items")
        ||settings.Toggle("aim.enabled")&&settings.Toggle("aim.visible")||settings.Toggle("move.enabled")&&settings.Toggle("move.teleport")
        ||settings.Toggle("trigger.enabled")&&settings.Toggle("trigger.visible")||settings.Toggle("rage.enabled")&&(settings.Toggle("rage.wall")||settings.Text("rage.gate")=="Clear Line")||settings.Toggle("misc.interact");
    internal static bool WantsGameData(ControlSettings settings)=>settings.Toggle("esp.enabled")||settings.Toggle("aim.enabled")||settings.Toggle("move.enabled")||settings.Toggle("trigger.enabled")||settings.Toggle("rage.enabled")||WantsWorld(settings)
        ||settings.Toggle("world.free.enabled")||settings.Toggle("misc.interact")||settings.Toggle("misc.afk");
    void Camera(GameFrame frame,float dt)
    {
        if(settings==null||memory==null||reader==null)return;
        if(!settings.Toggle("world.free.enabled"))
        {freeCamera.Stop(memory,reader);rawMouse.Dispose();return;}
        string freeMode=settings.Text("world.free.mode");int freeCode=KeyCode(settings.Text("world.free"));
        bool freeEdge=Pressed(settings.Text("world.free"));
        if(freeMode=="Toggle")
        {
            if(freeEdge)
            {
                if(freeCamera.Active){freeCamera.Stop(memory,reader);rawMouse.Dispose();return;}
                rawMouse.Start();freeCamera.Start(memory,reader,frame);
            }
        }
        else
        {
            bool want=freeMode=="Always"||freeCode!=0&&Down(freeCode);
            if(!want&&freeCamera.Active){freeCamera.Stop(memory,reader);rawMouse.Dispose();return;}
            if(want&&!freeCamera.Active){rawMouse.Start();freeCamera.Start(memory,reader,frame);}
        }
        if(!freeCamera.Active)return;
        var mouse=rawMouse.Consume();if(!Down(2))mouse=default;
        mouse+=new Vector2((ActiveKey(0x27)?1:0)-(ActiveKey(0x25)?1:0),(ActiveKey(0x28)?1:0)-(ActiveKey(0x26)?1:0))*dt*1000;
        freeCamera.Step(memory,reader,frame,(ActiveKey(0x49)?1:0)-(ActiveKey(0x4b)?1:0),(ActiveKey(0x4c)?1:0)-(ActiveKey(0x4a)?1:0),
            (ActiveKey(0x55)?1:0)-(ActiveKey(0x4f)?1:0),mouse,(float)settings.Number("world.free.speed"),dt);
    }
    void Aim(GameFrame frame,float dt)
    {
        if(settings==null||memory==null||!settings.Toggle("aim.enabled")){stickyTarget=0;aimLatched=false;aimKey.Reset();mouseAim.Reset();return;}
        int aimCode=KeyCode(settings.Text("aim.key"));
        bool aimHeld=aimKey.Update(settings.Text("aim.key.mode"),aimCode!=0&&Down(aimCode),aimCode!=0&&Pressed(settings.Text("aim.key")));
        liveAim=aimHeld;
        if(!aimLatched&&!aimHeld){stickyTarget=0;mouseAim.Reset();return;}
        bool visibility=settings.Toggle("aim.visible");
        // An incomplete scene scan (large maps blow the scan budget) used to stop aiming outright. The visibility filter is
        // skipped for that frame instead, and the skip is logged once per stretch so it is not silent.
        bool sceneReady=visibility&&frame.Scene?.Complete==true;
        if(visibility&&!sceneReady){if(!visibilitySkipped)context?.Log("Aim visibility check skipped: scene scan incomplete on this map");visibilitySkipped=true;}
        else visibilitySkipped=false;
        if(!GetClientRect(memory.Window,out var bounds)){mouseAim.Reset();return;}
        var target=Targeting.Select(frame,bounds.Right,bounds.Bottom,settings.Number("aim.fov"),settings.Toggle("aim.team"),settings.Text("aim.bone"),settings.Toggle("aim.sticky")?stickyTarget:0,
            sceneReady?(_,point)=>SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,point):null,settings.Toggle("aim.health")?settings.Number("aim.hp"):0,settings.Number("aim.range"));
        if(target==null){stickyTarget=0;mouseAim.Reset();return;}
        // Humanization reaction: on a fresh target acquisition (stickyTarget was 0 or a different player), hold aim
        // off for aim.reaction milliseconds so the aim doesn't snap onto a new target the instant the trigger-check
        // allows it. aim.random scales the effective reaction per lock so it's not a fixed metronome.
        if(stickyTarget!=target.Player)
        {
            double reactMs=settings.Number("aim.reaction");
            if(reactMs>0)
            {
                double jitterRatio=1+(settings.Number("aim.random")/100.0)*(humanRng.NextDouble()*2-1)*.4;
                reactionUntil=clock.Elapsed.TotalSeconds+Math.Max(0,reactMs/1000.0)*jitterRatio;
            }
        }
        stickyTarget=target.Player;
        if(clock.Elapsed.TotalSeconds<reactionUntil){mouseAim.Reset();return;}
        var point=Targeting.Point(target,settings.Text("aim.bone"),frame.ViewProjection,bounds.Right,bounds.Bottom);
        if(settings.Text("aim.method")=="Mouse")
        {
            if(!GameState.Project(point,frame.ViewProjection,bounds.Right,bounds.Bottom,out var spot)){mouseAim.Reset();return;}
            var (mx,my)=mouseAim.Step(target.Player,spot-new Vector2(bounds.Right/2f,bounds.Bottom/2f),clock.Elapsed.TotalSeconds,settings.Number("aim.smooth"),settings.Text("aim.type"));
            // Humanization jitter: pixel noise added to each step so the cursor path is not a straight line. Scale
            // falls off when the step is already tiny so we don't jitter a locked-on cursor off the head.
            double jit=settings.Number("aim.jitter"),rand=settings.Number("aim.random");
            if(jit>0||rand>0)
            {
                double mag=Math.Sqrt(mx*mx+my*my);
                double scale=Math.Clamp(mag/8.0,0,1);   // fade jitter down when step is already small
                if(rand>0)
                {
                    double r=1+(humanRng.NextDouble()*2-1)*(rand/100.0)*.6;
                    mx=(int)Math.Round(mx*r);my=(int)Math.Round(my*r);
                }
                if(jit>0&&scale>0)
                {
                    mx+=(int)Math.Round((humanRng.NextDouble()*2-1)*jit*scale);
                    my+=(int)Math.Round((humanRng.NextDouble()*2-1)*jit*scale);
                }
            }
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
        if(turn<(settings.Number("aim.smooth")<=0?.0002f:.0017f))return;
        if(settings.Text("aim.type")!="Instant"&&settings.Number("aim.smooth")>0)
        {
            float limit=MaxTurnPerSecond*Math.Max(dt,.001f);
            if(turn>limit)direction=Vector3.Normalize(Vector3.Lerp(Vector3.Normalize(forward),Vector3.Normalize(direction),limit/turn));
        }
        memory.Write(frame.Camera+GameLayout.CameraRotation,Rotation9.LookAt(frame.CameraPosition,frame.CameraPosition+direction));
    }
    // Radians per second; uncalibrated, chosen so a 90 degree flick takes about a tenth of a second.
    const float MaxTurnPerSecond=15f;
    // Seconds of lead used by RageLead's target-velocity projection; uncalibrated, no latency model.
    const float LeadSeconds=.06f;
    Vector3 Lead(Avatar avatar)
    {
        var velocity=memory!.Read<Vector3>(avatar.Primitive+GameLayout.Velocity);
        return GameState.Finite(velocity)&&velocity.Length()<300?velocity*LeadSeconds:Vector3.Zero;
    }
    // Rage mode: while armed, every shot window points the camera at the best target (no FOV, behind the camera included),
    // keeps that pose in memory from a dedicated thread, requests a click one lead interval later and hands the camera back
    // without discarding the player's own turning. With Cursor=Center the cursor also sits on the viewport centre for the
    // window, for games that aim from the cursor. Whether a given game registers the shot depends on it sampling the camera
    // or cursor inside the window; that is unverified.
    bool Rage(GameFrame frame,double now)
    {
        if(settings==null||memory==null||reader==null)return false;
        bool physical=PhysicalLeftDown();
        if(!settings.Toggle("rage.enabled"))
        {
            if(rage.Active||flickSaved.HasValue&&ragePrefer!=0){RestoreFlick();}
            // The armed latch is deliberately kept: a place change loads a profile with rage off for a moment, and that must not
            // disarm it. Only the rage key changes it.
            rage.Reset();ragePrefer=0;ragePulse.Tick(false,physical,now);
            ReleaseReloadKey();ReturnFromSafety();
            RageLevel(frame,now,!skyHold&&!strike.Active&&!rageHome.HasValue);
            return false;
        }
        int code=KeyCode(settings.Text("rage.key"));
        bool armed=rageKey.Update(settings.Text("rage.key.mode"),code!=0&&Down(code),code!=0&&Pressed(settings.Text("rage.key")));
        liveRage=armed;
        bool usable=armed&&GetForegroundWindow()==memory.Window&&reader.StillCurrent(frame)&&GetClientRect(memory.Window,out _);
        if(armed!=rageArmedLogged){rageArmedLogged=armed;RageLog(armed?"Rage armed (key)":"Rage disarmed (key)");}
        if(armed&&!usable){string why=GetForegroundWindow()!=memory.Window?"the game window is not in front":"the game state changed";if(why!=rageIdleWhy){rageIdleWhy=why;RageLog("Rage armed but waiting: "+why);}}
        else rageIdleWhy="";
        RagePick? pick=null;
        bool strikeMethod=settings.Text("rage.method")=="Teleport Strike";
        // A teleport strike goes round walls by design, so neither line check applies to its target.
        bool strict=settings.Text("rage.gate")=="Clear Line"&&!strikeMethod;
        ClientRect bounds=default;
        bool haveBounds=usable&&GetClientRect(memory.Window,out bounds)&&bounds.Right>0&&bounds.Bottom>0;
        if(haveBounds)
        {
            // Clear Line makes the line check mandatory, hidden or not: no complete scene scan means no shot, never an unchecked one.
            bool check=strict||settings.Toggle("rage.wall")&&!rageHome.HasValue&&!strikeMethod;
            bool wallReady=check&&frame.Scene?.Complete==true;
            if(check&&!wallReady)
            {
                if(!rageWallSkipped)context?.Log(strict?"Rage holding fire: scene scan incomplete on this map (Fire Gate Always fires without the line check)":"Rage wall check skipped: scene scan incomplete on this map");
                rageWallSkipped=true;
            }
            else rageWallSkipped=false;
            if(!strict||wallReady)
            {
                // Teleport Strike measures the range from the spawn, not from the camera: from the sky every enemy is thousands of
                // studs from the camera and a camera-based limit dropped them all.
                double range=settings.Number("aim.range");var origin=safeSpawn??frame.Local.Position;
                // Spawn-immunity proxy: a player we have not seen for at least SpawnImmunity seconds is treated as freshly
                // spawned / just joined and skipped. We have no confirmed ForceField offset for this build, so this is a
                // behavioural heuristic, not a read of the game's own immunity flag.
                foreach(var av in frame.Others)if(!rageFirstSeen.ContainsKey(av.Player))rageFirstSeen[av.Player]=now;
                var seen=rageFirstSeen; // capture for the closure
                var options=new RageOptions(settings.Text("rage.order"),settings.Text("rage.bone"),settings.Toggle("rage.team"),
                    settings.Toggle("rage.health")?settings.Number("rage.hp"):0,strikeMethod?0:range,
                    a=>strikeMethod&&range>0&&Vector3.Distance(origin,a.Head)>range
                        ||noHitUntil.TryGetValue(a.Player,out var rest)&&now<rest
                        ||RageShielded(a,now,false)!=null
                        ||seen.TryGetValue(a.Player,out var firstAt)&&now-firstAt<SpawnImmunity);
                pick=RageTargeting.Choose(frame,bounds.Right,bounds.Bottom,options,ragePrefer,
                    wallReady?(avatar,world)=>SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,world):null,
                    settings.Toggle("rage.predict")?RageLead:null);
            }
        }
        double window=Math.Max(settings.Number("rage.hold")/1000,RageController.Lead+RageController.ClickTail);
        if(pick!=null)rageSeen=now;
        bool hide=usable&&settings.Toggle("rage.safe")&&now<rageSeen+RageSafety.Grace;
        if(hide&&strict&&!rageHome.HasValue)
        {
            // Only hide where the shot survives it: the hide point itself must have a clear line to the target.
            var spot=pick==null||frame.Scene?.Complete!=true?null:RageSafety.HidePoint(frame.Local.Position,settings.Number("rage.safe.height"));
            hide=spot!=null&&SceneGeometry.Visible(frame.Scene!,spot.Value+new Vector3(0,RageSafety.EyeHeight,0),pick!.World);
        }
        if(strikeMethod)hide=false;
        else RageSafe(frame,hide);
        if(strikeMethod)
        {
            if(rage.Active||flickSaved.HasValue&&ragePrefer!=0){RestoreFlick();}
            rage.Reset();
            if((strike.Active||skyHold)&&rageHome.HasValue&&rageHomePrimitive!=frame.Local.Primitive)
            {strike.Reset();skyHold=false;rageHome=null;rageHomePrimitive=0;safeSpawn=null;RageLog("Strike dropped: the avatar was replaced mid-strike");}
            if(!armed&&!strike.Active){safeSpawn=null;autoSafe=false;lastLocalHp=float.NaN;}
            else if(armed&&!strike.Active&&(!safeSpawn.HasValue||safeSpawnPrimitive!=frame.Local.Primitive)&&GameState.Finite(frame.Local.Position))
            {
                safeSpawn=frame.Local.Position;safeSpawnPrimitive=frame.Local.Primitive;
                RageLog($"Safe spawn set at {safeSpawn.Value}; every strike returns here");
            }
            if(armed&&settings.Toggle("rage.team")&&!teamNoted&&!Targeting.TeamsKnown(frame)&&frame.Others.Length>0)
            {
                teamNoted=true;
                RageLog("Team Check cannot exclude anybody: this game exposes no Team object and no distinct TeamColor, so teammates look like enemies");
            }
            RageLevel(frame,now,pick==null&&!skyHold&&!strike.Active&&!rageHome.HasValue);
            return RageStrikeStep(frame,now,physical,usable,pick,haveBounds,bounds);
        }
        if(skyHold)ReturnFromSafety();
        strike.Reset();
        if(settings.Text("rage.method")=="Mouse Lock")
        {
            if(rage.Active||flickSaved.HasValue&&ragePrefer!=0){RestoreFlick();}
            rage.Reset();
            return RageLock(frame,now,physical,pick,haveBounds,bounds,armed);
        }
        rageMouse.Reset();
        var step=rage.Step(now,usable,pick!=null,settings.Number("rage.rate"),window);
        if(step.Restore){RestoreFlick();ragePrefer=0;}
        if(step.Begin&&pick!=null)
        {
            var saved=memory.Read<Rotation9>(frame.Camera+GameLayout.CameraRotation);
            if(!GameState.ValidRotation(saved.Matrix())){rage.Reset();return false;}
            flickSaved=saved;flickCamera=frame.Camera;flickAimed=null;
            if(haveBounds&&settings.Text("rage.cursor")=="Center")CenterRageCursor(bounds);
        }
        if(step.Aim&&pick!=null)
        {
            ragePrefer=pick.Avatar.Player;
            var pose=Rotation9.LookAt(frame.CameraPosition,pick.World);
            flickAimed=pose;
            if(step.Begin)
            {
                memory.Write(frame.Camera+GameLayout.CameraRotation,pose);
                var target=memory;ulong camera=frame.Camera;
                rageHold.Begin(p=>{target.Write(camera+GameLayout.CameraRotation,p);return true;},pose,window);
            }
            else if(rageHold.Active)rageHold.Update(pose);
            else memory.Write(frame.Camera+GameLayout.CameraRotation,pose);
        }
        var holdFailure=rageHold.TakeFailure();
        if(holdFailure!=null)context?.Log("Rage camera hold stopped: "+holdFailure);
        bool fire=step.Fire;
        if(step.Begin)rageHeld=0;
        if(fire&&pick!=null)
        {
            var confirmed=memory.Read<Rotation9>(frame.Camera+GameLayout.CameraRotation);
            if(!RageAim.Aligned(confirmed,frame.CameraPosition,pick.World,RageAim.ConfirmDegrees)){fire=false;rage.Retry();rageHeld++;}
        }
        ragePulse.Tick(fire,physical,now);
        rageStatus="Rage "+(pick==null?(armed?"armed · no target":"idle"):"target "+pick.Avatar.Name)+(rageHome.HasValue?" · hidden":"")+(rageHeld>0?" · held "+rageHeld+" unconfirmed":"");
        return rage.Active;
    }
    // Safety teleport: while a target exists the root is pinned above the start position every tick (zero velocity, so it
    // does not fall between ticks) and written back to the start when the target has been gone for a second, rage is
    // disarmed, focus is lost or the module shuts down. Whether the server accepts or punishes the move is unverified.
    void RageSafe(GameFrame frame,bool want)
    {
        if(memory==null||reader==null||settings==null)return;
        if(rageHome.HasValue&&rageHomePrimitive!=frame.Local.Primitive){rageHome=null;rageHomePrimitive=0;}
        if(!want){ReturnFromSafety();return;}
        if(!rageHome.HasValue)
        {
            var start=memory.Read<PrimitiveMotion>(frame.Local.Primitive+GameLayout.Position);
            if(!GameState.Finite(start.Position))return;
            rageHome=start.Position;rageHomePrimitive=frame.Local.Primitive;
            context?.Log("Safety teleport: hiding above the start position; the server's reaction to the move is not inferred");
        }
        var hide=RageSafety.HidePoint(rageHome.Value,settings.Number("rage.safe.height"));
        if(hide==null){ReturnFromSafety();return;}
        memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=hide.Value,Velocity=Vector3.Zero});
    }
    // The way back must hold: one write can lose a race with the physics step that moved the root, which would strand the avatar
    // in the sky. So the home position is rewritten and read back until it has stayed within 3 studs for five reads (400 ms at most).
    // A return that did not hold keeps its target and is tried again on the next call, up to five times.
    void ReturnFromSafety()
    {
        skyHold=false;
        if(!rageHome.HasValue)return;
        var home=rageHome.Value;ulong primitive=rageHomePrimitive;rageHome=null;rageHomePrimitive=0;
        if(memory==null||reader==null||previous==null||previous.Local.Primitive!=primitive||!reader.AvatarCurrent(previous)){returnFailures=0;return;}
        var watch=System.Diagnostics.Stopwatch.StartNew();int steady=0;bool held=false;
        while(watch.ElapsedMilliseconds<400)
        {
            try
            {
                memory.Write(primitive+GameLayout.Position,new PrimitiveMotion{Position=home,Velocity=Vector3.Zero});
                var at=memory.Read<PrimitiveMotion>(primitive+GameLayout.Position).Position;
                if(GameState.Finite(at)&&Vector3.Distance(at,home)<3){if(++steady>=5){held=true;break;}}else steady=0;
            }
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){steady=0;}
            System.Threading.Thread.Sleep(5);
        }
        if(held){returnFailures=0;levelPending=true;context?.Log("Safety teleport: back on the safe spawn");RageLog("Returned to the spawn "+home);}
        else if(++returnFailures<=5){rageHome=home;rageHomePrimitive=primitive;context?.Log("Safety teleport: the return did not hold, trying again");}
        else{returnFailures=0;context?.Log("Safety teleport: the return never held; reposition manually");}
    }
    // Teleport Strike. The aim needs no turning: the root goes to (target point - look direction * distance), so the player's
    // own crosshair ray passes through the target point. Each phase pins the pose every tick with zero velocity; the click
    // waits for the engine's own camera position and rotation, read back, to be on the point (those are not our writes, so
    // the read-back means something). rageHome holds the start so every exit path returns there: disarm, focus loss, a
    // respawn guard, shutdown. Whether the server accepts the moves and the shot is unverified.
    bool RageStrikeStep(GameFrame frame,double now,bool physical,bool usable,RagePick? pick,bool haveBounds,ClientRect bounds)
    {
        if(memory==null||reader==null||settings==null)return false;
        bool verify=settings.Text("rage.verify")=="On";
        double rate=settings.Number("rage.rate"),settle=settings.Number("rage.strike.settle")/1000,tail=settings.Number("rage.strike.tail")/1000,away=settings.Number("rage.strike.away")/1000;
        // Arrive wait that adapts to the connection: the server has to see the new position before the shot, so unconfirmed strikes lengthen it and clean first-click hits shorten it again.
        if(settings.Text("rage.strike.learn")=="Auto")settle=Math.Max(settle,learnedWait);
        bool safeMode=settings.Toggle("rage.safe")||autoSafe;
        bool useAway=away>0&&safeMode;
        bool clickedBefore=strike.Clicked;int shotsUsed=strike.Shots;
        // Hard cap on the time at the target: the click has to fit inside Max Stay together with the tail.
        double stay=verify?settings.Number("rage.verify.stay")/1000:settings.Number("rage.strike.stay")/1000;
        // Weapon-adaptive stay: when the learned cooldown gap is long (shotgun, sniper, bursts) one shot ends the visit;
        // when the gap is short (AR, SMG, anything sustained) the striker stays and keeps clicking until the target dies
        // or the stay runs out. 0.25 s is the split point and comes from the gap the RageWeapon model learns.
        if(verify&&weapon.Known)
        {
            bool burst=weapon.Gap>.25;
            stay=burst?.5:2.5;
        }
        settle=verify?Math.Min(settle,stay*.4):Math.Min(settle,Math.Max(0,stay-tail-.015));
        // Damage to the local player is logged with where it happened, and the first hit switches the sky return on for the session.
        float lhp=frame.Local.Health;
        if(float.IsFinite(lhp)&&float.IsFinite(lastLocalHp)&&lhp<lastLocalHp-.5f)
        {
            string where=strike.Active?(strike.Away?"at the safe spot":strike.Clicked?"at the enemy after the shot":"at the enemy before the shot"):skyHold?"in the sky":"at the spawn";
            RageLog($"DAMAGE TAKEN {lastLocalHp-lhp:F0} (hp now {lhp:F0}) {where}");
            if(!safeMode){autoSafe=true;safeMode=true;useAway=away>0;RageLog("Auto safety on: you took damage, so strikes now return to the sky until rage is disarmed");}
        }
        lastLocalHp=lhp;
        // Auto reach keeps the eye clear of the head box (a ray that starts inside a box does not register it) and moves to another
        // standoff when shots keep leaving without a hit; the manual Strike Distance applies with Auto Reach off or Verified Strikes off.
        float distance=verify&&settings.Text("rage.strike.auto")=="Auto"?reach.Distance:(float)settings.Number("rage.strike.distance");
        // Aim point: the replicated head position pushed ahead along the target's velocity by the learned foresight (the server tests
        // the target where it is when the shot arrives, ahead of what this client draws). The root, the alignment gate and the ray
        // check all use it, and it is recomputed every tick, so the pose follows a moving target as often as the loop runs.
        Vector3 aim=pick?.World??Vector3.Zero;float speed=0;
        if(pick!=null)
        {
            var reported=Vector3.Zero;
            try{reported=memory.Read<Vector3>(pick.Avatar.Primitive+GameLayout.Velocity);}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
            var velocity=targetMotion.Update(pick.Avatar.Player,pick.World,now,reported);
            speed=velocity.Length();
            if(verify&&settings.Text("rage.strike.lead")=="Auto")aim=pick.World+foresight.Offset(velocity);
        }
        if(reloadKeyDown&&(now>=reloadRelease||!usable))ReleaseReloadKey();
        // Ammunition from the HUD. An empty magazine blocks the next strike; the reload key is pressed at the safe spot.
        var ammoNow=RageAmmo(frame,now);
        bool blocked=false;string ammoNote="";
        if(!strike.Active&&settings.Text("rage.reload")=="Auto"&&ammoNow.HasValue&&ammoNow.Value.Magazine<=0)
        {
            blocked=true;
            if(ammoNow.Value.Reserve==0)ammoNote=" · out of ammo";
            else
            {
                ammoNote=" · reloading";
                if(!reloading){reloading=true;reloadNext=now;RageLog($"Reload: magazine empty (reserve {ammoNow.Value.Reserve}); pressing the reload key at the safe spot");}
                if(usable&&now>=reloadNext){PressReloadKey(now);reloadNext=now+1.2;}
            }
        }
        if(!strike.Active&&now<holdOffUntil){blocked=true;ammoNote=" · waiting: the camera is not following (round change?)";}
        if(reloading&&(!ammoNow.HasValue||ammoNow.Value.Magazine>0)){reloading=false;RageLog("Reload: done, magazine "+(ammoNow.HasValue?ammoNow.Value.Magazine.ToString():"unreadable"));}
        // A strike only starts when the weapon can fire: a click on a weapon in cooldown or mid-reload is no shot, and used to cost a
        // whole trip and a "no damage" mark against a target that was never shot at. The player keeps facing the target meanwhile.
        bool cooling=false;
        if(verify&&!strike.Active&&!blocked&&!weapon.Ready(now,out var weaponWhy)){cooling=true;ammoNote+=" · weapon "+weaponWhy;}
        // Between shots the player waits at the safe spot (the spawn, or the sky with Safety Teleport on) and keeps facing the target.
        bool ready=false;
        if(!strike.Active)
        {
            if(skyHold&&!rageHome.HasValue)skyHold=false;
            if(pick!=null||!skyHold)noTargetSince=now;
            // Stay in the sky while armed. The ground-return branch (once at noTargetSince+1.5 s) was removing the
            // perch between strikes and showing up as "sits on the ground forever" to the user.
            if(skyHold&&(!usable||!safeMode))ReturnFromSafety();
            else if(skyHold)memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=awaySpot,Velocity=Vector3.Zero});
            if(rageHome.HasValue&&!skyHold&&returnFailures>0)ReturnFromSafety();
            if(pick==null||pick.Avatar.Player!=faceTarget){faceTarget=pick?.Avatar.Player??0;notFacingSince=0;rageMouse.Reset();}
            if(pick!=null&&usable&&!blocked)
            {
                bool facing=RageFace(frame,now,pick,haveBounds,bounds);
                if(facing)notFacingSince=0;else if(notFacingSince==0)notFacingSince=now;
                // Facing is the goal; if the camera cannot get there (pitch limit from the sky, a blocked mouse) 150 ms is the most it waits.
                ready=facing||!haveBounds||notFacingSince>0&&now>=notFacingSince+.15;
            }
        }
        if(pendOpen)RageObserve(frame,now);
        if(lateOpen)RageLate(frame,now);
        bool aligned=false;float angleGap=0,camGap=0,missDist=float.PositiveInfinity;
        if(strike.Active&&!strike.Away)
        {
            var camPos=memory.Read<Vector3>(frame.Camera+GameLayout.CameraPosition);
            var camRot=memory.Read<Rotation9>(frame.Camera+GameLayout.CameraRotation);
            // The engine's own rotation is the player's look direction; follow it so the ray keeps passing through the head
            // when the mouse moves during the strike.
            var live=-new Vector3(camRot.M13,camRot.M23,camRot.M33);
            if(GameState.Finite(live)&&live.LengthSquared()>.5f&&GameState.ValidRotation(camRot.Matrix()))strikeForward=Vector3.Normalize(live);
            // The target's own health, read every tick of the strike: the last value before the click is the baseline, a drop after it is a confirmed hit.
            if(pick!=null)
            {
                if(!strike.Clicked){float hp=RageHealth(pick.Avatar);if(float.IsFinite(hp))strikeHealth=hp;}
            }
            if(pick!=null)
            {
                camGap=GameState.Finite(camPos)?Vector3.Distance(camPos,aim):float.PositiveInfinity;
                // The shot lands when the look ray passes through the head, so gate on the ray's miss distance in studs
                // (head radius about 0.5), widening a little once the arrival is overdue.
                missDist=RageAim.Miss(camRot,camPos,aim,out var missVector);
                double limit=now<strikeStart+settle+.04?.4:.55;
                aligned=camGap<=distance+20&&missDist<=limit;
                // Closed loop: the camera follows the root rigidly, so shifting the root by the miss vector walks the ray onto
                // the head. One correction per new camera reading, so a stale reading is never applied twice.
                if(!strike.Clicked&&float.IsFinite(missDist)&&missDist>.08f&&now>=strikeStart+.06&&camPos!=strikeBiasCam)
                {
                    strikeBiasCam=camPos;
                    var bias=strikeBias+missVector*.4f;
                    strikeBias=bias.Length()>3?Vector3.Normalize(bias)*3:bias;
                }
                if(!aligned&&GameState.Finite(camPos))
                {
                    var to=aim-camPos;
                    if(to.LengthSquared()>1e-6f&&live.LengthSquared()>1e-6f)angleGap=MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(live),Vector3.Normalize(to)),-1f,1f))*180/MathF.PI;
                }
            }
        }
        double confirm=settings.Number("rage.strike.confirm")/1000;int retries=(int)settings.Number("rage.strike.retries");
        string? shieldNow=pick!=null&&strike.Active&&!strike.Clicked?RageShielded(pick.Avatar,now,true):null;
        if(shieldNow!=null&&pick!=null)RageLog("Strike held fire: target is "+shieldNow);
        bool wanted=pick!=null&&shieldNow==null&&(strike.Active||ready&&!blocked&&!cooling);
        StrikeAction action;
        if(verify)
        {
            // fired = the magazine counter dropped after the click (or, with the counter unreadable, 0.12 s after it). That is the only
            // sign the weapon really shot; a click that never gets one was a dud and says nothing about the target.
            if(strike.Clicked&&!strikeFired&&(strikeAmmo>=0?weapon.Fires>strikeFireBase:now>=strikeClickAt+.12))
            {
                strikeFired=true;strikeFiredAt=now;
                if(strikeClicks==1&&strikeAmmo>=0)ammoLatency.Add(now-strikeFirstClickAt);
            }
            double retryEvery=Math.Clamp(ammoLatency.Window(.25,.15,.6,1.4),.15,.6);
            double hitWindow=hitLatency.Window(.6,.35,1.2,1.7);
            action=strike.Verify(now,usable,wanted,aligned,rate,settle,away,useAway,strikeFired,strikeHit,retryEvery,hitWindow,stay);
            // The visit is over: settle what the shot did while the evidence is fresh (it no longer waits for the next strike).
            if(pendOpen&&(action==StrikeAction.Away||action==StrikeAction.Home))RageVerdict(now);
        }
        else action=strike.Step(now,usable,wanted,aligned,rate,settle,tail,away,useAway,confirm,strikeHit,retries,stay);
        switch(action)
        {
            case StrikeAction.Strike:
            {
                var motion=memory.Read<PrimitiveMotion>(frame.Local.Primitive+GameLayout.Position);
                var forward=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);
                // Eye offset from the avatar's own head, not the camera: the camera lags a few frames after every teleport.
                var eyeOffset=frame.Local.Head-motion.Position;
                if(!GameState.Finite(eyeOffset)||eyeOffset.Length()>6)eyeOffset=new Vector3(0,1.6f,0);
                // Behind the target: read the target's own PrimitiveRotation and place the strike 0.5 studs opposite to its
                // facing. Fallback to the camera-ray standoff if the rotation is invalid for this frame.
                var behind=TargetBehindOffset(pick!.Avatar,distance,Vector3.Normalize(forward));
                var spot=aim-behind-eyeOffset;
                // Home is always the fixed safe spawn; the current position is only a fallback when none was captured.
                var spawn=safeSpawn??motion.Position;
                if(!GameState.Finite(motion.Position)||!GameState.Finite(spot)||!GameState.Finite(spawn)||Vector3.Distance(spot,spawn)>3000)
                {strike.Cancel(now,rate);RageLog("Strike refused: invalid pose or the target is over 3000 studs from the spawn");break;}
                if(pendOpen)RageFinalize(now);
                strikeFired=false;strikeClicks=0;strikeFireBase=weapon.Fires;strikeFiredAt=0;strikeFirstClickAt=0;lateOpen=false;
                strikeForward=Vector3.Normalize(forward);strikeEye=eyeOffset;strikeStart=now;strikeBias=Vector3.Zero;strikeBiasCam=Vector3.Zero;strikeHit=false;strikeHealth=pick!.Avatar.Health;strikeClickAt=0;strikeTarget=pick.Avatar.Player;strikeName=pick.Avatar.Name;strikeAmmo=ammoNow.HasValue?ammoNow.Value.Magazine:-1;
                rageHome=spawn;rageHomePrimitive=frame.Local.Primitive;strikeSpot=spot;
                // The safe spot: the spawn, or straight above it by Safe Height when Safety Teleport is on.
                awaySpot=safeMode?RageSafety.HidePoint(spawn,settings.Number("rage.safe.height"))??spawn:spawn;
                skyHold=false;rageMouse.Reset();notFacingSince=0;
                memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=spot,Velocity=Vector3.Zero});
                // Eye-to-head camera: write the camera rotation on arrival so the look vector points from where the eye
                // lands (spot + eyeOffset) straight to the target head (aim), then pin that pose at ~10 kHz through the
                // whole visit so the engine's next-frame camera rebuild cannot restore the player's own look.
                var strikeEye3d=spot+eyeOffset;
                var strikePose=Rotation9.LookAt(strikeEye3d,aim);
                memory.Write(frame.Camera+GameLayout.CameraRotation,strikePose);
                var strikeCam=memory;ulong strikeCamAddr=frame.Camera;
                rageHold.Begin(p=>{strikeCam.Write(strikeCamAddr+GameLayout.CameraRotation,p);return true;},strikePose,stay);
                ragePrefer=pick.Avatar.Player;
                RageLog($"Strike begin target={pick.Avatar.Name} from={motion.Position} spawn={spawn} safe={awaySpot} spot={spot} toTarget={Vector3.Distance(spot,aim):F1}"+(verify?$" | speed {speed:F1} lead {(aim-pick.World).Length():F1} studs ({foresight.Seconds*1000:F0} ms) reach {distance:F1} wait {settle*1000:F0} ms gap {weapon.Gap*1000:F0} ms ammo {(strikeAmmo>=0?strikeAmmo.ToString():"?")}":""));
                break;
            }
            case StrikeAction.Hold:
            case StrikeAction.Click:
                if(!strike.Away&&pick!=null)
                {
                    // The target keeps moving and turning: re-read its facing every tick so the strike stays behind it.
                    var behind=TargetBehindOffset(pick.Avatar,distance,strikeForward);
                    var tracked=aim-behind-strikeEye+strikeBias;
                    if(GameState.Finite(tracked))strikeSpot=tracked;
                    // Keep the eye-to-head pose on the moving head; the 10 kHz pin writer picks it up on the next loop tick.
                    if(rageHold.Active)
                    {
                        var liveEye=strikeSpot+strikeEye;
                        var livePose=Rotation9.LookAt(liveEye,aim);
                        if(GameState.ValidRotation(livePose.Matrix()))rageHold.Update(livePose);
                    }
                }
                if(rageHome.HasValue)memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=strike.Away?awaySpot:strikeSpot,Velocity=Vector3.Zero});
                if(action==StrikeAction.Click)
                {
                    strikeClickAt=now;strikeClicks++;weapon.Clicked(now,strike.Shots==1);
                    if(strike.Shots==1){strikeSpeed=speed;strikeFireBase=weapon.Fires;strikeFirstClickAt=now;pendOpen=true;pendHit=false;strikeHit=false;pendTarget=strikeTarget;pendName=strikeName;pendBase=strikeHealth;pendClickAt=now;pendAmmo=strikeAmmo;}
                    pendShots=strike.Shots;RageLog($"Strike click #{strike.Shots} camGap={camGap:F1} miss={missDist:F2} bias={strikeBias.Length():F2} after {(now-strikeStart)*1000:F0} ms");
                }
                break;
            case StrikeAction.Away:
                ragePulse.Reset(physical);
                rageHold.End();
                if(rageHome.HasValue)memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=awaySpot,Velocity=Vector3.Zero});
                RageLog("Strike away");
                break;
            case StrikeAction.Home:
                ragePulse.Reset(physical);
                rageHold.End();
                if(!clickedBefore&&pick!=null&&camGap>8)
                {
                    if(++abortStreak>=3){abortStreak=0;holdOffUntil=now+.3;RageLog("Strike backoff: 3 strikes in a row never saw the camera follow; short 0.3 s pause");}
                }
                else if(clickedBefore)abortStreak=0;
                RageLog(clickedBefore?"Strike home":$"Strike aborted before the click: camGap={camGap:F1} miss={missDist:F2} angleGap={angleGap:F1} deg bias={strikeBias.Length():F2} localHp={frame.Local.Health:F0} camType={CameraTypeNow(frame)} (camera did not follow, or the target left)");
                // Safety Teleport on: stay up at the safe spot (pinned every tick) until the next strike; off: back on the spawn.
                if(safeMode&&usable&&rageHome.HasValue&&now>=holdOffUntil){skyHold=true;memory.Write(rageHomePrimitive+GameLayout.Position,new PrimitiveMotion{Position=awaySpot,Velocity=Vector3.Zero});}
                else ReturnFromSafety();
                ragePrefer=0;
                break;
        }
        // The button stays down through the tail so the game sees a real press, not a one-frame tap.
        // Verified strikes hold it 70 ms: two frames at 30 fps, so a game that polls the button per frame cannot miss the press.
        ragePulse.Tick(action==StrikeAction.Click,physical,now,verify?.07:tail);
        rageStatus="Rage strike "+(pick==null?"· no target":pick.Avatar.Name)+(strike.Active?(strike.Away?" · safe":strike.Clicked?(strikeFired?" · shot out":" · clicking"):" · arriving"):skyHold?" · in the sky":"")
            +(ammoNow.HasValue?$" · ammo {ammoNow.Value.Magazine}/{(ammoNow.Value.Reserve<0?"?":ammoNow.Value.Reserve.ToString())}":"")+ammoNote
            +(rageIgnore.Count>0?" · ignoring "+rageIgnore.Count:"")+(settings.Toggle("rage.team")&&!Targeting.TeamsKnown(frame)&&rageIgnore.Count==0?" · team unknown (press the Ignore Key on a teammate)":"");
        liveRageBusy=strike.Active||skyHold;
        return strike.Active;
    }
    // Turns the game's own camera onto the target with relative mouse input (the method that reaches the target on Rivals) so the
    // player faces the enemy before the teleport; returns whether the look direction is within 10 degrees of the target.
    bool RageFace(GameFrame frame,double now,RagePick pick,bool haveBounds,ClientRect bounds)
    {
        var look=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);var to=pick.World-frame.CameraPosition;
        double angle=180;
        if(GameState.Finite(look)&&look.LengthSquared()>.5f&&GameState.Finite(to)&&to.LengthSquared()>1e-6f)
            angle=Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(look),Vector3.Normalize(to)),-1f,1f))*180/Math.PI;
        bool facing=angle<=10;
        if(!haveBounds||memory==null||GetForegroundWindow()!=memory.Window)return facing;
        var center=new Vector2(bounds.Right/2f,bounds.Bottom/2f);
        var error=GameState.Project(pick.World,frame.ViewProjection,bounds.Right,bounds.Bottom,out var spot)?spot-center
            :RageMouseLock.TurnError(new Vector3(frame.CameraRotation.M11,frame.CameraRotation.M21,frame.CameraRotation.M31),to);
        var (mx,my)=rageMouse.Step(pick.Avatar.Player,error,now,0,"Instant");
        if(mx!=0||my!=0)
            try{TriggerInput.Move(mx,my);}
            catch(Win32Exception e){rageMouse.Reset();context?.Log("Rage mouse input was blocked: "+e.Message);}
        return facing;
    }
    AmmoReader.Ammo? RageAmmo(GameFrame frame,double now)
    {
        if(memory==null)return null;
        // Read fast while a shot is out (the counter is the proof it left), slowly otherwise.
        if(now>=ammoAt+(strike.Active||pendOpen?.025:.08)){ammoAt=now;ammo=AmmoReader.Read(memory,frame);weapon.Update(now,ammo?.Magazine);}
        return ammo;
    }
    void PressReloadKey(double now)
    {
        if(settings==null)return;
        int code=KeyCode(settings.Text("rage.reload.key"));if(code==0)return;
        try{TriggerInput.Key(code,true);reloadCode=code;reloadKeyDown=true;reloadRelease=now+.05;}
        catch(Win32Exception e){context?.Log("Reload key was blocked: "+e.Message);}
    }
    void ReleaseReloadKey()
    {
        if(!reloadKeyDown)return;
        reloadKeyDown=false;
        try{TriggerInput.Key(reloadCode,false);}catch(Win32Exception){}
    }
    void LoadRageIgnore()
    {
        if(rageIgnoreLoaded)return;
        rageIgnoreLoaded=true;
        try
        {
            // The list is per session now: automatic team detection covers teammates, and a saved list once swallowed every player.
            var path=Path.Combine(AppContext.BaseDirectory,"data","rage-ignore.txt");
            if(File.Exists(path))File.Delete(path);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    // Ignore key: the player closest to the crosshair (within 30 degrees, alive or not) is added to, or removed from, the never-target
    // list for this session (it is not saved). A manual backstop for the automatic team detection.
    void RageIgnoreNearest(GameFrame frame)
    {
        var forward=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);
        if(!GameState.Finite(forward)||forward.LengthSquared()<.5f)return;
        forward=Vector3.Normalize(forward);
        Avatar? best=null;double bestAngle=30;
        foreach(var other in frame.Others)
        {
            var to=other.Head-frame.CameraPosition;
            if(!GameState.Finite(to)||to.LengthSquared()<1e-6f)continue;
            double angle=Math.Acos(Math.Clamp(Vector3.Dot(forward,Vector3.Normalize(to)),-1f,1f))*180/Math.PI;
            if(angle<bestAngle){bestAngle=angle;best=other;}
        }
        if(best==null){context?.Log("Rage ignore: nobody within 30 degrees of the crosshair");return;}
        if(!rageIgnore.Contains(best.Name)&&rageIgnore.Count>=Math.Max(1,frame.Others.Length-1)){context?.Log("Rage ignore refused: that would leave no player to target");return;}
        bool added=rageIgnore.Add(best.Name);if(!added)rageIgnore.Remove(best.Name);
        context?.Log("Rage ignore: "+best.Name+(added?" is now never targeted":" is targetable again"));
        RageLog("Ignore "+(added?"added ":"removed ")+best.Name);
    }
    // After a trip to the sky the view can be left pitched down at the floor (the camera was turned onto a target far below).
    // Right after landing or disarming, nudge the mouse until the view is back above -20 degrees; at most 1.2 s, and only when it was below -30.
    void RageLevel(GameFrame frame,double now,bool allowed)
    {
        if(!levelPending&&levelUntil==0)return;
        if(!allowed||memory==null||GetForegroundWindow()!=memory.Window)return;
        if(levelPending){levelPending=false;levelUntil=now+1.2;levelPrev=float.NaN;levelSign=-1;}
        var look=-new Vector3(frame.CameraRotation.M13,frame.CameraRotation.M23,frame.CameraRotation.M33);
        if(!GameState.Finite(look)||look.LengthSquared()<.5f){levelUntil=0;return;}
        float pitch=MathF.Asin(Math.Clamp(Vector3.Normalize(look).Y,-1f,1f))*180/MathF.PI;
        if(float.IsNaN(levelPrev)&&pitch>=-30||pitch>-20||now>=levelUntil)
        {
            if(!float.IsNaN(levelPrev))RageLog($"View levelled: pitch {pitch:F0} deg");
            levelUntil=0;levelPrev=float.NaN;return;
        }
        if(!float.IsNaN(levelPrev)&&pitch<levelPrev-2)levelSign=-levelSign;
        if(float.IsNaN(levelPrev))RageLog($"View pitched down {pitch:F0} deg after the trip; levelling it");
        levelPrev=pitch;
        int dy=levelSign*(int)Math.Clamp((-20-pitch)*6,20,300);
        try{TriggerInput.Move(0,dy);}catch(Win32Exception){levelUntil=0;}
    }
    // Why a target cannot be hurt right now (spawn protection, invincibility, the Katana's ability), or null. Read from the
    // instance tree and cached for 0.2 s; every marker the game uses that this does not recognise is logged once per change.
    string? RageShielded(Avatar avatar,double now,bool fresh)
    {
        if(memory==null||settings==null||settings.Text("rage.shield")!="Auto")return null;
        if(!fresh&&shieldCache.TryGetValue(avatar.Player,out var cached)&&now-cached.At<.2)return cached.Why;
        string? why=null;var seen=new List<string>();
        try
        {
            foreach(var child in memory.Children(avatar.Character,200))
            {
                string cls=memory.Class(child),name=memory.Name(child);
                why??=TargetShield.Classify(cls,name);
                if(!TargetShield.BodyClass(cls)&&!TargetShield.KnownName(name))seen.Add(cls+":"+name);
            }
            foreach(var child in memory.Children(avatar.Humanoid,100))
            {
                string cls=memory.Class(child),name=memory.Name(child);
                if(cls=="Status")
                {
                    foreach(var effect in memory.Children(child,100))
                    {
                        string effectClass=memory.Class(effect),effectName=memory.Name(effect);
                        why??=TargetShield.Classify(effectClass,effectName);
                        seen.Add("Status/"+effectClass+":"+effectName);
                    }
                }
                else
                {
                    why??=TargetShield.Classify(cls,name);
                    if(!TargetShield.BodyClass(cls)&&!TargetShield.KnownName(name))seen.Add("Humanoid/"+cls+":"+name);
                }
            }
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){return shieldCache.TryGetValue(avatar.Player,out var old)?old.Why:null;}
        string note="weapon="+avatar.Weapon+"; "+string.Join(", ",seen);
        if(!shieldSeen.TryGetValue(avatar.Player,out var before)||before!=note)
        {
            shieldSeen[avatar.Player]=note;
            RageLog($"Markers on {avatar.Name}: {note}{(why!=null?" => "+why:"")}");
        }
        shieldCache[avatar.Player]=(now,why);
        return why;
    }
    // Watches the target's health after the click: a drop is a confirmed hit, and the result is settled once the hit shows,
    // or 0.35 s after the click (health reaches the client about 100 ms after the shot).
    void RageObserve(GameFrame frame,double now)
    {
        Avatar? target=null;
        foreach(var other in frame.Others)if(other.Player==pendTarget){target=other;break;}
        float hp=target==null?float.NaN:RageHealth(target);
        bool verify=settings?.Text("rage.verify")=="On";
        if(!pendHit&&float.IsFinite(hp)&&float.IsFinite(pendBase)&&hp<pendBase-.01f)
        {
            pendHit=true;strikeHit=true;float dmg=pendBase-hp;bool best=dmg>=bestDamage*.9f;if(dmg>bestDamage)bestDamage=dmg;
            if(verify)hitLatency.Add(now-strikeClickAt);
            RageLog($"Strike HIT dmg={dmg:F0} (best seen {bestDamage:F0}{(best?", at the max":", below the max: not the head or a falloff")}) {(now-pendClickAt)*1000:F0} ms after the first click, {(now-strikeClickAt)*1000:F0} ms after the last");
        }
        // A target that disappears right after a shot that left is a kill, not a miss (a dead avatar can drop out of the list).
        else if(verify&&!pendHit&&target==null&&strikeFired){pendHit=true;strikeHit=true;hitLatency.Add(now-strikeClickAt);RageLog($"Strike HIT (target gone {(now-strikeClickAt)*1000:F0} ms after the shot: counted as a kill)");}
        // Verified strikes settle when they leave (RageVerdict), never on a clock that can run out before the server answers.
        if(verify)return;
        if(pendHit||now>=pendClickAt+.35||target==null&&now>=pendClickAt+.1)RageFinalize(now);
    }
    void RageLate(GameFrame frame,double now)
    {
        if(!lateOpen)return;
        if(now>=lateUntil){lateOpen=false;return;}
        foreach(var other in frame.Others)
        {
            if(other.Player!=lateTarget)continue;
            float hp=RageHealth(other);
            if(float.IsFinite(hp)&&float.IsFinite(lateBase)&&hp<lateBase-.01f)
            {
                lateOpen=false;hitLatency.Add(now-lateClickAt);
                if(statFiredMiss>0)statFiredMiss--;
                statHits++;noHitStreak.Remove(lateTarget);noHitUntil.Remove(lateTarget);reach.Hit();foresight.Hit();
                RageLog($"Strike HIT (late) dmg={lateBase-hp:F0} {(now-lateClickAt)*1000:F0} ms after the click, after the strike had already left; the hit window now covers it");
            }
            return;
        }
    }
    // Verified strike result, called when the visit ends. Three outcomes, kept apart because they mean different things:
    // HIT (health dropped), FIRED NO HIT (the counter dropped, health did not: the shot left and did nothing, so geometry, position
    // replication or an immune target), DUD (the counter never dropped: the weapon was not ready, nothing about the target).
    // Only the middle one teaches the arrive wait and the reach, and only it counts against the target.
    void RageVerdict(double now)
    {
        if(!pendOpen||settings==null)return;
        pendOpen=false;
        bool fired=strikeFired||pendHit,hit=pendHit;
        statStrikes++;string note="";
        if(hit)
        {
            statHits++;noHitStreak.Remove(pendTarget);noHitUntil.Remove(pendTarget);reach.Hit();foresight.Hit();
            if(hitLatency.Count>0)foresight.Seed(hitLatency.Max);
            if(pendShots<=1&&++firstStreak>=3&&settings.Text("rage.strike.learn")=="Auto"){learnedWait=Math.Max(.03,learnedWait-.02);firstStreak=0;note+=$" | arrive wait {learnedWait*1000:F0} ms";}
        }
        else if(fired)
        {
            statFiredMiss++;firstStreak=0;
            if(settings.Text("rage.strike.learn")=="Auto"){learnedWait=Math.Min(.3,learnedWait+.04);note+=$" | arrive wait {learnedWait*1000:F0} ms";}
            // A miss on a moving target says the foresight is off; a miss on a still one says the standoff is. Never both at once.
            if(strikeSpeed>=RageForesight.MovingSpeed&&settings.Text("rage.strike.lead")=="Auto"){if(foresight.MovingMiss())note+=$" | lead now {foresight.Seconds*1000:F0} ms";}
            else if(settings.Text("rage.strike.auto")=="Auto"&&reach.FiredNoHit(pendTarget))note+=$" | reach now {reach.Distance:F1}";
            if(pendTarget!=0)
            {
                int streak=noHitStreak.TryGetValue(pendTarget,out var seen)?seen+1:1;noHitStreak[pendTarget]=streak;
                if(streak>=2)
                {
                    double rest=.3;noHitUntil[pendTarget]=now+rest;
                    RageLog($"Target {pendName} took no damage from {streak} fired shots in a row; resting it for {rest:F0} s (teammate, spawn protection, or not in the duel)"+(streak==6?" - if this is a teammate, look at them and press the Ignore Key":""));
                }
            }
        }
        else statDud++;
        lateOpen=fired&&!hit&&pendTarget!=0;
        if(lateOpen){lateTarget=pendTarget;lateBase=pendBase;lateClickAt=strikeClickAt;lateUntil=now+1.5;}
        weapon.Resolve(fired,Math.Max(1,pendShots));
        int shots=statHits+statFiredMiss;
        string verdict=hit?"HIT":fired?"FIRED NO HIT":"DUD (weapon did not fire)";
        RageLog($"Strike result: {verdict} | clicks {pendShots}{(fired&&strikeFiredAt>0?$" | counter dropped {(strikeFiredAt-strikeFirstClickAt)*1000:F0} ms after the click":"")} | weapon gap {weapon.Gap*1000:F0} ms{note} | totals {statStrikes} strikes: {statHits} hits, {statFiredMiss} fired no hit, {statDud} duds | fired-shot hit rate {(shots>0?statHits*100.0/shots:0):F0}%");
    }
    void RageFinalize(double now)
    {
        if(!pendOpen||settings==null)return;
        if(settings.Text("rage.verify")=="On"){RageVerdict(now);return;}
        pendOpen=false;
        statStrikes++;if(pendHit){if(pendShots<=1)statFirst++;else statRetry++;}else statNone++;
        string wait="";
        if(settings.Text("rage.strike.learn")=="Auto")
        {
            double before=learnedWait;
            if(pendHit&&pendShots<=1){if(++firstStreak>=2){learnedWait=Math.Max(.03,learnedWait-.02);firstStreak=0;}}
            else{firstStreak=0;learnedWait=Math.Min(.25,learnedWait+(pendHit?.02:.03));}
            if(learnedWait!=before)wait=$" | arrive wait {before*1000:F0}->{learnedWait*1000:F0} ms";
        }
        // A target that keeps taking no damage (a teammate the team scan missed, spawn protection, a player outside the duel) is rested
        // for longer each time, so the shots go to targets that are actually hittable; one hit clears the record.
        if(pendTarget!=0)
        {
            if(pendHit){noHitStreak.Remove(pendTarget);noHitUntil.Remove(pendTarget);}
            else
            {
                int streak=noHitStreak.TryGetValue(pendTarget,out var seen)?seen+1:1;noHitStreak[pendTarget]=streak;
                if(streak>=2)
                {
                    double rest=.3;noHitUntil[pendTarget]=now+rest;
                    RageLog($"Target {pendName} took no damage in {streak} strikes in a row; resting it for {rest:F0} s (teammate, spawn protection, or not in the duel)"+(streak==6?" - if this is a teammate, look at them and press the Ignore Key":""));
                }
            }
        }
        string ammoText=pendAmmo>=0&&ammo.HasValue?$" | ammo {pendAmmo}->{ammo.Value.Magazine}":"";
        RageLog($"Strike result: {(pendHit?"hit":"NO HIT CONFIRMED")} after {pendShots} click(s){ammoText}{wait} | totals {statStrikes} strikes: {statFirst} first-click hits, {statRetry} retry hits, {statNone} unconfirmed");
    }
    int CameraTypeNow(GameFrame frame){try{return memory!.Read<int>(frame.Camera+GameLayout.CameraType);}catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){return -1;}}
    // The target's current health read straight from its humanoid; NaN when unreadable, so a failed read is never a hit.
    float RageHealth(Avatar avatar)
    {
        try{float hp=memory!.Read<float>(avatar.Humanoid+GameLayout.Health);return float.IsFinite(hp)&&hp>=0&&hp<=100000?hp:float.NaN;}
        catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){return float.NaN;}
    }
    void RageLog(string text)
    {
        try
        {
            var path=Path.Combine(AppContext.BaseDirectory,"data","rage-diagnostics.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // A full log is kept as rage-diagnostics.old.log instead of being wiped, so the last session stays readable.
            if(File.Exists(path)&&new FileInfo(path).Length>400_000)File.Move(path,Path.Combine(Path.GetDirectoryName(path)!,"rage-diagnostics.old.log"),true);
            File.AppendAllText(path,FormattableString.Invariant($"[{DateTime.Now:HH:mm:ss.fff}] {text}\n"));
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    // Mouse Lock: while a target exists, relative mouse moves turn the game's own camera onto it every game frame (Instant,
    // closed loop, the same controller Aim Assist's Mouse method uses; its pixels-per-count gain is learned and starts at a
    // cautious guess), and a click is sent whenever the crosshair is within the head's projected radius, at the Shots / sec
    // rate. Returns true while it owns the mouse so Aim Assist stays out. Not run against Roblox.
    bool RageLock(GameFrame frame,double now,bool physical,RagePick? pick,bool haveBounds,ClientRect bounds,bool armed)
    {
        if(memory==null||reader==null||settings==null)return false;
        if(pick==null||!haveBounds)
        {
            rageMouse.Reset();ragePrefer=0;ragePulse.Tick(false,physical,now);
            rageStatus="Rage "+(armed?"armed · no target":"idle")+(rageHome.HasValue?" · hidden":"");
            return false;
        }
        ragePrefer=pick.Avatar.Player;
        var center=new Vector2(bounds.Right/2f,bounds.Bottom/2f);
        bool visible=GameState.Project(pick.World,frame.ViewProjection,bounds.Right,bounds.Bottom,out var spot);
        Vector2 error;float tolerance=RageMouseLock.FallbackTolerance;
        if(visible)
        {
            error=spot-center;
            tolerance=RageMouseLock.Tolerance(spot,GameState.Project(pick.World+new Vector3(0,.8f,0),frame.ViewProjection,bounds.Right,bounds.Bottom,out var above)?above:null);
        }
        else error=RageMouseLock.TurnError(new Vector3(frame.CameraRotation.M11,frame.CameraRotation.M21,frame.CameraRotation.M31),pick.World-frame.CameraPosition);
        if(GetForegroundWindow()!=memory.Window||!reader.StillCurrent(frame)){rageMouse.Reset();ragePulse.Tick(false,physical,now);return false;}
        var (mx,my)=rageMouse.Step(pick.Avatar.Player,error,now,0,"Instant");
        if(mx!=0||my!=0)
            try{TriggerInput.Move(mx,my);}
            catch(Win32Exception e){rageMouse.Reset();context?.Log("Rage mouse input was blocked: "+e.Message);}
        bool onTarget=visible&&RageMouseLock.OnTarget(error,tolerance);
        bool fire=onTarget&&now>=rageNextShot;
        if(fire)rageNextShot=now+1/Math.Clamp(settings.Number("rage.rate"),1,30);
        ragePulse.Tick(fire,physical,now);
        double pixels=error.Length();
        string lockState=!visible?"turning":onTarget?"on target":pixels<60?"closing":"far";
        if(lockState!=rageLockState&&now>=rageLockLog){rageLockState=lockState;rageLockLog=now+.25;RageLog($"Lock {lockState} err={pixels:F0}px tol={tolerance:F0}px gain={rageMouse.PixelsPerCount:F2} mouse=({mx},{my})");}
        rageStatus="Rage lock "+pick.Avatar.Name+" · "+lockState+(rageHome.HasValue?" · hidden":"");
        return true;
    }
    Vector3 RageLead(Avatar avatar)
    {
        try{return Lead(avatar);}
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){return Vector3.Zero;}
    }
    // Vector that, when subtracted from the aim point, lands the striker above the target head looking down.
    // The aim module (FOV 250 / smoothing 0) handles the downward snap; trigger fires when the cursor is over the
    // target. Distance is reused as the vertical height in studs (the UI knob the user already turns). cameraForward
    // is ignored for this geometry but kept in the signature so every caller keeps working.
    Vector3 TargetBehindOffset(Avatar avatar,float distance,Vector3 cameraForward)
    {
        _=avatar;_=distance;_=cameraForward;
        return new Vector3(0,-5f,0); // 5 studs above the head point; uncalibrated against any specific gun's muzzle geometry
    }
    void CenterRageCursor(ClientRect bounds)
    {
        rageCursorSaved=null;
        if(memory==null||!GetCursorPos(out var cursor))return;
        var center=new CursorPoint{X=bounds.Right/2,Y=bounds.Bottom/2};
        if(!ClientToScreen(memory.Window,ref center)||!RageCursor.NeedsCentering(cursor.X,cursor.Y,center.X,center.Y))return;
        if(!SetCursorPos(center.X,center.Y))return;
        rageCursorSaved=(cursor.X,cursor.Y);rageCursorCenter=(center.X,center.Y);
    }
    void RestoreRageCursor()
    {
        if(!rageCursorSaved.HasValue)return;
        var saved=rageCursorSaved.Value;rageCursorSaved=null;
        if(GetCursorPos(out var now)&&RageCursor.ShouldRestore(now.X,now.Y,rageCursorCenter.X,rageCursorCenter.Y))SetCursorPos(saved.X,saved.Y);
    }
    // Shared camera hand-back for Camera Flick and Rage. The hold thread stops first so nothing writes after the restore.
    // Rage records the pose it wrote (flickAimed): the restore then keeps whatever turning the player did during the window,
    // and writes nothing if the game already rebuilt its own camera. Camera Flick has no pose recorded and restores as before.
    void RestoreFlick()
    {
        rageHold.End();
        RestoreRageCursor();
        var aimed=flickAimed;flickAimed=null;
        if(!flickSaved.HasValue)return;
        var saved=flickSaved.Value;flickSaved=null;
        if(memory==null||flickCamera==0)return;
        try
        {
            var restore=saved;
            if(aimed.HasValue)
            {
                var current=memory.Read<Rotation9>(flickCamera+GameLayout.CameraRotation);
                var back=RageCamera.Handback(saved,aimed.Value,current);
                if(back==null)return;
                if(GameState.ValidRotation(back.Value.Matrix()))restore=back.Value;
            }
            memory.Write(flickCamera+GameLayout.CameraRotation,restore);
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){context?.Log("Camera flick restore failed: "+e.Message);}
    }
    void Trigger(GameFrame frame,double now)
    {
        if(settings==null||memory==null)return;
        bool physical=PhysicalLeftDown();clickPulse.Tick(false,physical,now);
        int triggerCode=KeyCode(settings.Text("trigger.key"));
        bool triggerHeld=triggerKey.Update(settings.Text("trigger.key.mode"),triggerCode!=0&&Down(triggerCode),triggerCode!=0&&Pressed(settings.Text("trigger.key")));
        liveTrigger=triggerHeld;
        bool active=settings.Toggle("trigger.enabled")&&triggerHeld&&!physical;
        ulong target=0;
        if(active&&GetClientRect(memory.Window,out var bounds))
        {
            // Wall check needs a complete scene scan; on a big map it is skipped for that frame and logged once.
            bool wallReady=settings.Toggle("trigger.visible")&&frame.Scene?.Complete==true;
            if(settings.Toggle("trigger.visible")&&!wallReady){if(!triggerWallSkipped)context?.Log("Trigger wall check skipped: scene scan incomplete on this map");triggerWallSkipped=true;}
            else triggerWallSkipped=false;
            target=Targeting.UnderCrosshair(frame,bounds.Right,bounds.Bottom,settings.Toggle("trigger.team"),
                wallReady?avatar=>SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,avatar.Head)||SceneGeometry.Visible(frame.Scene!,frame.CameraPosition,avatar.Position):null,
                settings.Toggle("trigger.health")?settings.Number("trigger.hp"):0,settings.Number("aim.range"))?.Player??0;
        }
        if(trigger.Step(target,active,now,settings.Number("trigger.delay")/1000,(int)settings.Number("trigger.burst")))
        {
            if(GetForegroundWindow()==memory.Window&&reader!.StillCurrent(frame))clickPulse.Tick(true,physical,now);
            else trigger.Reset();
        }
        if(!active||target==0)clickPulse.Reset(physical);
    }
    // Polling fallback: any press this module is holding itself must not read as the user's own button, or the pulse
    // would treat its release as the user's and leave the synthetic button down.
    bool PhysicalLeftDown()=>input?.Running==true?input.LeftPhysicalDown:Down(1)&&!clickPulse.Held&&!ragePulse.Held;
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
        // Every rebindable key in the catalog MUST be listed here, or the low-level input hook is deaf to it and
        // Pressed(binding) returns false forever while input.Running==true. The silently-missing bindings so far:
        // aim.toggle (Q), rage.reload.key (R), move.noclip.key (N), move.speed.key (B), easyknife.key (Mouse 2)
        // - user reported noclip-on-E not firing, same cause.
        var keys=new[]{"aim.key","aim.toggle","trigger.key","rage.key","rage.ignore","rage.reload.key",
            "move.fly","move.jump","move.tp","move.noclip.key","move.speed.key",
            "easyknife.key","world.free","misc.key",
            "fish.auto.key","fish.legit.key","fish.tp.key"}.Select(k=>KeyCode(settings.Text(k)));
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
        string flyMode=settings.Text("move.fly.mode");int flyCode=KeyCode(settings.Text("move.fly"));
        bool flyEdge=Pressed(settings.Text("move.fly"));
        if(settings.Toggle("move.flight"))
        {
            bool desired=flyMode switch{"Always"=>true,"Toggle"=>flyEdge?!flightWanted:flightWanted,_=>flyCode!=0&&Down(flyCode)};
            if(desired!=flightWanted){flightWanted=desired;flightPath.Reset();context?.Log("Flight "+(flyMode=="Toggle"?"key received":flyMode.ToLowerInvariant()+" mode")+" · "+(flightWanted?"on":"off"));}
        }
        else{flightWanted=false;flightPath.Reset();}
        flying=flightWanted;
        if(wasFlying&&!flying)RestoreFlight(f);
        if(flying)
        {
            jump.Restore(memory,reader!,f);
            var velocity=FlightVelocity(f.CameraRotation,(ActiveKey(0x57)?1:0)-(ActiveKey(0x53)?1:0),
                (ActiveKey(0x44)?1:0)-(ActiveKey(0x41)?1:0),(ActiveKey(0x20)?1:0)-(ActiveKey(0xa2)?1:0),(float)settings.Number("move.flight.speed"));
            // A new avatar (respawn) has no saved Humanoid state yet; forget the old one so the next step captures the new one.
            if(flightHumanoid!=0&&(flightHumanoid!=f.Local.Humanoid||flightPrimitive!=f.Local.Primitive))
            {flightEvaluate=null;flightPlatform=null;flightHumanoid=0;flightPrimitive=0;flightPath.Reset();flightLast=flightFacing=null;}
            try{FlightStep(f,velocity,dt);}
            catch(Exception e)when(e is InvalidOperationException or Win32Exception)
            {
                // One bad step skips that frame. It no longer tears the whole module down and ends flight.
                double skipNow=clock.Elapsed.TotalSeconds;
                if(skipNow-lastFlightSkip>2)context?.Log("Flight step skipped, still armed: "+e.Message);
                lastFlightSkip=skipNow;
            }
        }
        // Noclip: the card toggle arms it; its own keybind + mode decides whether to write the flags this tick.
        // Always mode → the key field is ignored and noclip runs whenever armed. Toggle/Hold use the bound key.
        int noclipCode=KeyCode(settings.Text("move.noclip.key"));
        bool noclipActive=settings.Toggle("move.noclip")&&noclipKey.Update(settings.Text("move.noclip.key.mode"),noclipCode!=0&&Down(noclipCode),noclipCode!=0&&Pressed(settings.Text("move.noclip.key")));
        if(noclipActive)ApplyNoclip(f);
        else RestoreCollisions(f);
        int speedCode=KeyCode(settings.Text("move.speed.key"));
        bool speedActive=settings.Toggle("move.speed.enabled")&&!speedRejected&&moveSpeedKey.Update(settings.Text("move.speed.key.mode"),speedCode!=0&&Down(speedCode),speedCode!=0&&Pressed(settings.Text("move.speed.key")));
        if(speedActive)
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
            // Characters carrying many accessories or tools can exceed this; stop there instead of failing every feature.
            if(seen.Count>4096)yield break;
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
        // Click TP reliability: the old path was gated on f.Scene.Complete and SceneGeometry.Landing, either of
        // which refused on large maps or sloped surfaces. We now:
        //   * Run the ray cast against whatever scene snapshot we have (partial scans still hit most of the time).
        //   * If Landing refuses, fall back to a direct lift of the avatar to the hit point plus a half-height
        //     clearance, which teleports the user to where they clicked instead of giving up.
        if(memory==null||f.Scene==null){context?.Log("Click TP has no scene snapshot yet");return;}
        if(!f.Scene.Complete&&!teleportIncompleteLogged){context?.Log("Click TP: scene scan still filling, firing against partial scene");teleportIncompleteLogged=true;}
        if(!GetCursorPos(out var point)||!ScreenToClient(memory.Window,ref point)||!GetClientRect(memory.Window,out var bounds)
            ||!SceneGeometry.Ray(f.ViewProjection,point.X,point.Y,bounds.Right,bounds.Bottom,out _,out var direction))return;
        var hit=SceneGeometry.Cast(f.Scene,f.CameraPosition,direction,1500,true);
        if(hit==null){context?.Log("Click TP: no part under the cursor out to 1500 studs (Terrain is unavailable)");return;}
        var sceneReader=new SceneReader(memory);var currentSurface=sceneReader.CurrentPart(hit.Value.Part.Instance);
        // Surface-moved check stays, but only on position drift. A rotated or resized part that the ray still hits
        // is fine — the hit point from the snapshot is close enough for a teleport.
        if(currentSurface.Primitive!=hit.Value.Part.Primitive||Vector3.Distance(currentSurface.Position,hit.Value.Part.Position)>2f)
        {context?.Log("Click TP surface moved too far; retry");return;}
        var minimum=new Vector3(float.PositiveInfinity);var maximum=new Vector3(float.NegativeInfinity);
        foreach(var (part,_) in Parts(f))
        {
            var body=sceneReader.CurrentPart(part);var extent=SceneGeometry.WorldExtent(body);
            if(body.Size.Length()>100)throw new InvalidOperationException("Avatar bounds validation failed");
            minimum=Vector3.Min(minimum,body.Position-extent);maximum=Vector3.Max(maximum,body.Position+extent);
        }
        var avatarSize=maximum-minimum;
        var center=(minimum+maximum)*.5f;
        Vector3 destination;
        if(!SceneGeometry.Landing(f.Scene,hit.Value,avatarSize,out destination))
        {
            // Fallback: place the avatar centre at the hit point, lifted by half the avatar height along the hit
            // normal so we don't intersect the surface. No landing validation — the user clicked here and we go.
            var normal=hit.Value.Normal;
            if(!GameState.Finite(normal)||normal.LengthSquared()<1e-6f)normal=Vector3.UnitY;
            else normal=Vector3.Normalize(normal);
            destination=hit.Value.Point+normal*(avatarSize.Y*.5f+.3f);
            context?.Log("Click TP: landing validator refused, teleporting direct to hit");
        }
        TranslateAvatar(f,destination-center);
    }
    bool teleportIncompleteLogged;
    // Studs; uncalibrated limits chosen from the log where 8 studs of drift was enough to end every flight.
    const float FlightResyncDistance=8,FlightGiveUpDistance=300;
    double lastFlightResync=-10;
    internal void FlightStep(GameFrame f,Vector3 velocity,float dt)
    {
        if(memory==null||reader==null||!reader.StillCurrent(f)||!GameState.Finite(velocity)||velocity.Length()>151||!float.IsFinite(dt))throw new InvalidOperationException("Flight state validation failed");
        // A frame hitch used to stop flight outright; the step is clamped instead so the anchor cannot jump.
        dt=Math.Clamp(dt,0f,.1f);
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
        if(!GameState.Finite(actual))throw new InvalidOperationException("Flight stopped: avatar position was not readable");
        actual=AntiFling(f,actual,dt);
        var error=target-actual;
        // Collisions, server corrections and lag pull the avatar off the integrated anchor. Flight used to give up there
        // and every feature stopped with it. The anchor is re-seeded from where the avatar really is and flight carries on;
        // only a displacement no physics push explains (a teleport or respawn) still ends it.
        if(error.Length()>FlightResyncDistance)
        {
            if(error.Length()>FlightGiveUpDistance)throw new InvalidOperationException("Flight stopped: avatar was moved far from its flight anchor");
            flightPath.Reset();target=flightPath.Step(actual,velocity,dt);error=target-actual;
            double clockNow=clock.Elapsed.TotalSeconds;
            if(clockNow-lastFlightResync>2)context?.Log("Flight re-anchored after the avatar was pushed off its path");
            lastFlightResync=clockNow;
        }
        float gravity=memory.Read<float>(f.Workspace+GameLayout.WorkspaceGravity);
        if(!float.IsFinite(gravity)||gravity is <0 or >1000)throw new InvalidOperationException("Flight gravity validation failed");
        // Drive the assembly velocity instead of rewriting independently simulated
        // body transforms, which can generate large joint-correction impulses.
        var correction=error*12;
        if(correction.Length()>40)correction=Vector3.Normalize(correction)*40;
        // Flight writes velocity once per tick; the server integrates it once more before the next write, so the
        // avatar accrues exactly one step of gravity between our writes. The old *.5f was fine on ground where
        // collision cancelled the leftover; with noclip armed there is no collision and the half-step sank the
        // avatar through the map. Compensate the full step so flight holds height whether noclip is on or off.
        var requested=velocity+correction+Vector3.UnitY*gravity*Math.Clamp(dt,0,.03f);
        memory.Write(f.Local.Primitive+GameLayout.Velocity,requested);
        flightLast=actual;
    }
    // Flight keeps the avatar out of fling exploits: a jump no flight speed can explain is written back, spin is zeroed every
    // step, and a tumbled avatar is stood upright again keeping its heading. Offsets for spin and rotation come from the dump.
    Vector3? flightLast,flightFacing;
    Vector3 AntiFling(GameFrame f,Vector3 actual,float dt)
    {
        var primitive=f.Local.Primitive;
        if(flightLast.HasValue&&(actual-flightLast.Value).Length()>190*dt+6)
        {
            double antiNow=clock.Elapsed.TotalSeconds;
            if(antiNow-lastAntiFling>1)context?.Log($"Anti-fling: reverted a sudden {(actual-flightLast.Value).Length():F0}-stud displacement");
            lastAntiFling=antiNow;
            memory!.Write(primitive+GameLayout.Position,new PrimitiveMotion{Position=flightLast.Value,Velocity=Vector3.Zero});
            actual=flightLast.Value;
        }
        memory!.Write(primitive+GameLayout.AssemblyAngularVelocity,Vector3.Zero);
        var m=memory.Read<Rotation9>(primitive+GameLayout.PrimitiveRotation).Matrix();
        if(GameState.ValidRotation(m))
        {
            var flat=-new Vector3(m.M13,m.M23,m.M33);flat.Y=0;
            if(m.M22>=.98f){if(flat.LengthSquared()>1e-4f)flightFacing=Vector3.Normalize(flat);}
            else
            {
                var facing=flat.LengthSquared()>1e-4f?Vector3.Normalize(flat):flightFacing??-Vector3.UnitZ;
                memory.Write(primitive+GameLayout.PrimitiveRotation,Rotation9.LookAt(Vector3.Zero,facing));
            }
        }
        return actual;
    }
    double lastAntiFling=-10;
    internal void TranslateAvatar(GameFrame f,Vector3 delta)
    {
        ApplyTranslation(f,delta,Vector3.Zero);
        context!.Log("Avatar translation requested; server behavior is not inferred from the local write");
        if(flying){flightPath.Shift(delta);flightLast=null;}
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
            flying=false;flightPath.Reset();flightLast=flightFacing=null;flightEvaluate=null;flightPlatform=null;flightHumanoid=0;flightPrimitive=0;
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
            {
                // Once the game has closed this fires every tick; repeat messages are shown at most every five seconds.
                string message=component+" restoration unavailable: "+e.Message;double stamp=clock.Elapsed.TotalSeconds;
                if(message!=lastRestoreMessage||stamp>=lastRestoreAt+5){lastRestoreMessage=message;lastRestoreAt=stamp;context?.Log(message);}
            }
        }
        Attempt(utilities.Reset,"Input");
        rage.Reset();ragePrefer=0;
        Attempt(ReleaseReloadKey,"Reload key");reloading=false;
        Attempt(ReturnFromSafety,"Safety teleport");
        Attempt(()=>RestoreFlick(),"Rage camera");
        Attempt(()=>ragePulse.Reset(PhysicalLeftDown()),"Rage input");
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
        rawMouse.Dispose();jump.Clear();flying=flightWanted=false;flightPath.Reset();flightLast=flightFacing=null;flightEvaluate=null;flightPlatform=null;flightHumanoid=0;flightPrimitive=0;collision.Clear();walkSpeed=null;walkSpeedMirror=null;lastSpeedWrite=null;world.Clear();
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
        raceStop=true;try{wmiWatcher?.Stop();wmiWatcher?.Dispose();}catch{}try{raceThread?.Join(200);}catch{}
        lock(raceLock){racedMemory?.Dispose();racedMemory=null;racedPid=0;}
        frameClock?.Dispose();timer?.Stop();Timing(false);if(timer!=null)timer.Tick-=Tick;
        SafeRestore();rageHold.Dispose();input?.Dispose();scene.Dispose();memory?.Dispose();memory=null;GameState.Memory=null;GameState.Frame=null;GameState.Paused=false;
    }
}
