using Latte.Modules;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr window,out Bounds bounds);
    [StructLayout(LayoutKind.Sequential)]struct Bounds{public int Left,Top,Right,Bottom;}
    static void Check(bool pass,string message){if(!pass)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    [STAThread]static void Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--file-build-check"){LayoutChecks.Run();LayoutChecks.ClientFile(args[1]);return;}
        if(args.Contains("--input-edge-smoke")){InputSmoke.Run();return;}
        if(args.Contains("--hidden-menu-input-smoke")){HiddenInputSmoke.Run();return;}
        if(args.Contains("--observe-motion")){MotionObservation.Run();return;}
        if(args.Contains("--live-benchmark"))
        {
            using var benchmarkMemory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var benchmarkReader=new GameReader(benchmarkMemory);
            var times=new List<double>();int players=0;
            for(int i=0;i<40;i++){var watch=Stopwatch.StartNew();var data=benchmarkReader.ReadFrame(true);times.Add(watch.Elapsed.TotalMilliseconds);players=data?.Others.Length??0;}
            times.Sort();Console.WriteLine($"READER BENCHMARK: avatars={players}, minMs={times[0]:F2}, medianMs={times[times.Count/2]:F2}, p95Ms={times[(int)(times.Count*.95)]:F2}, maxMs={times[^1]:F2}");
            times.Clear();
            for(int i=0;i<20;i++){var watch=Stopwatch.StartNew();_ = benchmarkMemory.Window;times.Add(watch.Elapsed.TotalMilliseconds);}
            times.Sort();Console.WriteLine($"WINDOW LOOKUP: medianMs={times[times.Count/2]:F2}, p95Ms={times[(int)(times.Count*.95)]:F2}");return;
        }
        if(args.Contains("--physics-graph")){PhysicsGraph.Run();return;}
        if(args.Contains("--live-scene"))
        {
            using var sceneMemory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());
            var sceneReader=new GameReader(sceneMemory);var sceneFrame=sceneReader.ReadFrame()??throw new InvalidOperationException(sceneReader.Status);
            var sceneClock=Stopwatch.StartNew();var snapshot=new SceneReader(sceneMemory).Read(sceneFrame,0,CancellationToken.None);
            Console.WriteLine($"SCENE: complete={snapshot.Complete}, parts={snapshot.Parts.Length}, exactBlocks={snapshot.Parts.Count(p=>p.ExactBox)}, tools={snapshot.Items.Length}, prompts={snapshot.Prompts.Length}, terrain={snapshot.HasTerrain}, elapsedMs={sceneClock.ElapsedMilliseconds}, diagnostic={snapshot.Diagnostic}");return;
        }
        ulong expectedPlace=123974602339071;
        int placeArgument=Array.IndexOf(args,"--place");
        if(placeArgument>=0&&(placeArgument+1>=args.Length||!ulong.TryParse(args[placeArgument+1],out expectedPlace)||expectedPlace==0))throw new ArgumentException("--place needs a positive place ID");
        if(args.Contains("--physics-pose")){PhysicsPoseProbe.Run(expectedPlace);return;}
        if(args.Contains("--live-flight")){LiveFlight.Run(expectedPlace);return;}
        if(args.Contains("--live-jump")){LiveJump.Run(expectedPlace);return;}
        if(args.Contains("--live-single-jump")){LiveJump.Run(expectedPlace,false);return;}
        if(args.Contains("--live-speed")){LiveSpeed.Run(expectedPlace);return;}
        if(args.Contains("--live-camera")){LiveCamera.Run(expectedPlace);return;}
        if(args.Contains("--live-aim")){LiveAim.Run(expectedPlace);return;}
        if(args.Contains("--live-noclip")){LiveNoclip.Run(expectedPlace);return;}
        if(args.Contains("--live-clock")){LiveClock.Run(expectedPlace);return;}
        if(args.Contains("--live-movement")){LiveMovement.Run(expectedPlace);return;}
        if(args.Contains("--live-world")){LiveWorld.Run(expectedPlace);return;}
        if(args.Contains("--live-world-preview")){LiveWorld.Run(expectedPlace,true);return;}
        LayoutChecks.Run();
        if(args.Contains("--live-read"))
        {
            var liveProcess=Process.GetProcessesByName("RobloxPlayerBeta").FirstOrDefault();
            if(liveProcess==null){Console.WriteLine("BLOCKED: Roblox Player is not running");Environment.ExitCode=2;return;}
            using var live=new ProcessMemory(liveProcess);var reader=new GameReader(live);
            var liveFrame=reader.ReadFrame(true);
            if(liveFrame==null){Console.WriteLine("BLOCKED: "+reader.Status);Environment.ExitCode=2;return;}
            var model=liveFrame.Model;var workspace=liveFrame.Workspace;var camera=liveFrame.Camera;var visual=live.Pointer(live.Image+GameLayout.VisualEngine);
            Console.WriteLine($"CAMERA PROBE: place={live.Read<ulong>(model+GameLayout.PlaceId)}, eye={live.Read<Vector3>(camera+GameLayout.CameraPosition)}, rotation={string.Join(",",Enumerable.Range(0,9).Select(i=>live.Read<float>(camera+GameLayout.CameraRotation+(ulong)i*4)))}, matrix={live.Read<Matrix4x4>(visual+GameLayout.Matrix)}");
            var lighting=live.Find(model,"Lighting",true);
            Console.WriteLine($"WORLD PROBE (supplied layout): fovFloat={live.Read<float>(camera+0x128)}, brightness={live.Read<float>(lighting+0x100)}, ambient={live.Read<Vector3>(lighting+0xb8)}, fogEnd={live.Read<float>(lighting+0x114)}, fogStart={live.Read<float>(lighting+0x118)}, shadowsByte={live.Read<byte>(lighting+0x132)}, clockFloat={live.Read<float>(lighting+0xb0)}, clockDouble={live.Read<double>(lighting+0xb0)}");
            Console.WriteLine($"GRAVITY PROBE: readOnly={live.Read<float>(workspace+0x9f8)}, world={live.Read<float>(live.Pointer(workspace+0x408)+0x210)}");
            Console.WriteLine($"READ PASS: place={liveFrame.PlaceId}, remote avatars={liveFrame.Others.Length}, local health={liveFrame.Local.Health:0}/{liveFrame.Local.MaxHealth:0}");
            Console.WriteLine($"SPEED BASELINE: WalkSpeed={live.Read<float>(liveFrame.Local.Humanoid+GameLayout.WalkSpeed)}, supplied WalkspeedCheck={live.Read<float>(liveFrame.Local.Humanoid+0x39c)}");
            Console.WriteLine($"MOVEMENT STATE: evaluate={live.Read<byte>(liveFrame.Local.Humanoid+GameLayout.EvaluateStateMachine)}, platformStand={live.Read<byte>(liveFrame.Local.Humanoid+GameLayout.PlatformStand)}, rootVelocity={live.Read<Vector3>(liveFrame.Local.Primitive+GameLayout.Velocity)}");
            if(GetClientRect(live.Window,out var rect)&&rect.Right>0&&rect.Bottom>0)
            {
                var control=new Dictionary<string,string>();
                foreach(var key in new[]{"enabled","players","box","names","health","distance","weapons","skeleton"})control["esp."+key]="True";
                var visible=liveFrame.Others.Count(a=>GameState.Project(a.Head,liveFrame.ViewProjection,rect.Right,rect.Bottom,out var screen)&&screen.X>=0&&screen.X<rect.Right&&screen.Y>=0&&screen.Y<rect.Bottom);
                var drawing=new DrawingVisual();using(var dc=drawing.RenderOpen())EspDrawing.Draw(dc,new(control),liveFrame,rect.Right,rect.Bottom,1);
                var bitmap=new RenderTargetBitmap(rect.Right,rect.Bottom,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);
                var liveEncoder=new PngBitmapEncoder();liveEncoder.Frames.Add(BitmapFrame.Create(bitmap));
                using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"live-esp-render.png")))liveEncoder.Save(output);
                Console.WriteLine($"LIVE RENDER: {visible} avatars project inside the {rect.Right}x{rect.Bottom} viewport; own ESP drawing saved (not a game screenshot)");
            }
            Console.WriteLine("Read-only test: no gameplay writes were made.");return;
        }
        CadenceChecks.Run();
        ProfileChecks.Run();
        TriggerPulseChecks.Run();
        SilentChecks.Run();
        RageLoopChecks.Run();
        MouseAimChecks.Run();
        IntPtr allocation=Marshal.AllocHGlobal(64);
        try
        {
            using var memory=new ProcessMemory(Process.GetCurrentProcess(),selfControl:true);
            var address=(ulong)allocation.ToInt64();var input=new Vector3(1.25f,6.5f,-42.125f);
            memory.Write(address,input);Check(memory.Read<Vector3>(address)==input,"ordinary process vector read/write roundtrip in self-owned control memory");
            memory.Write(address+16,(byte)0x2a);Check(memory.Read<byte>(address+16)==0x2a,"single-byte writes stay within their target");
            Check(memory.Read<Vector3>(address)==input,"adjacent state preserved by the byte write");
            try{memory.Read<Vector3>(0);throw new Exception("Invalid read was accepted");}catch(InvalidOperationException){Console.WriteLine("PASS: invalid pointer rejected before access");}
        }
        finally{Marshal.FreeHGlobal(allocation);}
        var view=Matrix4x4.CreateLookAt(new Vector3(0,10,10),Vector3.Zero,Vector3.UnitY);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,1,.1f,100);
        var stored=Matrix4x4.Transpose(view*projection);
        var axisRotation=new Matrix4x4(0,0,-1,0,0,1,0,0,1,0,0,0,0,0,0,1);
        var axisView=Matrix4x4.Transpose(Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitX,Vector3.UnitY)*projection);
        Check(axisView.M11==0&&GameState.ValidCamera(Vector3.Zero,axisView,axisRotation),"valid axis-facing camera with zero M11 remains readable");
        var corrupt=axisView;corrupt.M23=float.NaN;
        Check(!GameState.ValidCamera(Vector3.Zero,corrupt,axisRotation)&&!GameState.ValidCamera(Vector3.Zero,default,axisRotation),"non-finite and singular camera matrices rejected");
        Check(GameState.Project(Vector3.Zero,stored,1000,1000,out var screen)&&Vector2.Distance(screen,new Vector2(500,500))<.1f,"world-to-screen matrix orientation");
        Check(!GameState.Project(new Vector3(0,20,20),stored,1000,1000,out _),"behind-camera points rejected");
        Check(GameplayModule.TryPlaneTarget(stored,500,500,1000,1000,0,out var destination)&&destination.Length()<.02f,"click ray intersects flat ground at expected location");
        Check(!GameplayModule.TryPlaneTarget(stored,-5,500,1000,1000,0,out _),"click teleport rejects cursor outside client");
        Check(!GameplayModule.TryPlaneTarget(default,500,500,1000,1000,0,out _),"singular camera data rejected");
        Check(GameplayModule.KeyCode("Mouse 3")==4&&GameplayModule.KeyCode("Mouse 5")==6&&GameplayModule.KeyCode("F")==70&&GameplayModule.KeyCode("Delete")==0,"bound input names and reserved menu key");
        var values=new Dictionary<string,string>{{"esp.enabled","True"},{"esp.players","True"},{"esp.box","True"},{"esp.names","True"},{"esp.health","True"}};var settings=new ControlSettings(values);
        var local=new Avatar(1,2,3,4,5,"Local",Vector3.Zero,new Vector3(0,2.5f,0),100,100,0);
        var other=local with{Player=6,Name="Render fixture",Position=new Vector3(0,0,-10),Head=new Vector3(0,2.5f,-10)};
        var frame=new GameFrame(1,2,3,4,5,123974602339071,local,new[]{other},Vector3.Zero,
            Matrix4x4.Transpose(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/2,4f/3,.1f,100)),Matrix4x4.Identity);
        SceneChecks.Run(frame);
        RenderTargetBitmap Render(ControlSettings controls,GameFrame data)
        {
            var visual=new DrawingVisual();using(var dc=visual.RenderOpen())EspDrawing.Draw(dc,controls,data,800,600,1);
            var bitmap=new RenderTargetBitmap(800,600,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);return bitmap;
        }
        int Count(RenderTargetBitmap image){var bytes=new byte[800*600*4];image.CopyPixels(bytes,800*4,0);return Enumerable.Range(0,800*600).Count(i=>bytes[i*4+3]>0);}
        var on=Render(settings,frame);Check(Count(on)>100,"ESP produces actual drawing for a projected avatar");
        var itemFrame=frame with{Scene=new SceneSnapshot(frame.Model,frame.Workspace,0,true,false,Array.Empty<ScenePart>(),new[]{new SceneItem(100,101,102,"Dropped fixture",new Vector3(0,0,-10))},Array.Empty<ScenePrompt>())};
        Check(Count(Render(new(new Dictionary<string,string>{{"esp.enabled","True"},{"esp.items","True"}}),itemFrame))>20,"item ESP renders independently of player ESP");
        values["esp.enabled"]="False";Check(Count(Render(new(values),frame))==0,"ESP disable removes all player drawing");
        Check(Count(Render(settings,frame with{Others=new[]{other with{Health=0}}}))==0,"dead avatar filtered from ESP");
        Check(Count(Render(settings,frame with{Others=new[]{other with{Position=new Vector3(0,0,-10000)}}}))==0,"distance limit filters remote avatars");
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(on));
        using(var file=File.Create(Path.Combine(AppContext.BaseDirectory,"esp-render-fixture.png")))encoder.Save(file);
        Check(!settings.Toggle("move.flight")&&!settings.Toggle("move.noclip")&&!settings.Toggle("move.teleport"),"experimental movement starts unarmed");
        Check(!GameplayModule.WantsGameData(new(new Dictionary<string,string>())),"all-off state does not request process data");
        var target=Targeting.Select(frame,800,600,250,false,"Head");
        Check(target?.Player==other.Player,"aim selection uses projected target within FOV");
        Check(Targeting.Select(frame,800,600,1,false,"Head")==null,"aim FOV rejects out-of-radius targets");
        Check(Targeting.Select(frame with{Local=local with{Team=50},Others=new[]{other with{Team=50}}},800,600,250,true,"Head")==null,"team filter rejects teammate");
        Check(Targeting.Point(other,"Nearest",frame.ViewProjection,800,600)==other.Position,"nearest targeting selects torso when closer to crosshair");
        Check(Targeting.UnderCrosshair(frame,800,600,false)?.Player==other.Player,"trigger detects projected avatar at crosshair");
        Check(Targeting.UnderCrosshair(frame with{Others=new[]{other with{Position=new Vector3(20,0,-10),Head=new Vector3(20,2.5f,-10)}}},800,600,false)==null,"trigger rejects off-crosshair avatar");
        var sequence=new TriggerSequence();
        Check(!sequence.Step(6,true,0,.035,3)&&!sequence.Step(6,true,.034,.035,3)&&sequence.Step(6,true,.036,.035,3),"trigger waits configured acquisition delay");
        Check(!sequence.Step(6,true,.05,.035,3)&&sequence.Step(6,true,.09,.035,3)&&sequence.Step(6,true,.15,.035,3),"trigger burst has bounded shot cadence");
        Check(!sequence.Step(6,false,.2,.035,3)&&!sequence.Step(6,true,.21,.035,3),"trigger release cancels pending burst and rearms delay");
        Check(!sequence.Step(7,true,.22,.035,3),"trigger target change resets acquisition delay");
        Check(Marshal.SizeOf<TriggerInput.Input>()==40,"SendInput x64 structure layout is 40 bytes");
        var smooth=Targeting.SmoothDirection(-Vector3.UnitZ,Vector3.UnitX,50,.01,"Smooth");
        var linear=Targeting.SmoothDirection(-Vector3.UnitZ,Vector3.UnitX,50,.01,"Linear");
        Check(Vector3.Distance(smooth,linear)>.01f,"linear and exponential smoothing have distinct responses");
        var look=Rotation9.LookAt(Vector3.Zero,new Vector3(0,0,-10));
        Check(Math.Abs(look.M11-1)<1e-6&&Math.Abs(look.M22-1)<1e-6&&Math.Abs(look.M33-1)<1e-6,"camera look-at preserves Roblox rotation convention");
        Check(float.IsFinite(Rotation9.LookAt(Vector3.Zero,Vector3.UnitY).M11),"vertical aim avoids degenerate basis");
        Check(Marshal.SizeOf<Rotation9>()==36,"camera write covers only nine rotation floats");
        Check(GameplayModule.FlightVelocity(Matrix4x4.Identity,1,0,0,32)==new Vector3(0,0,-32),"flight uses camera forward convention");
        Check(Math.Abs(GameplayModule.FlightVelocity(Matrix4x4.Identity,1,1,1,32).Length()-32)<.001f,"diagonal flight does not exceed configured speed");
        Check(GameplayModule.FlightVelocity(Matrix4x4.Identity,0,0,1,32)==new Vector3(0,32,0),"vertical flight input");
        var path=new FlightPath();var anchor=new Vector3(10,20,30);var observed=anchor;
        bool stableHover=true;
        for(int i=0;i<40;i++){var requested=path.Step(observed,Vector3.Zero,.05f);observed=requested-new Vector3(0,.2f,0);stableHover&=requested==anchor;}
        Check(stableHover,"40-step hover anchor resists cumulative gravity drift");
        path.Shift(new Vector3(2,0,0));Check(path.Step(observed,Vector3.Zero,.05f)==anchor+new Vector3(2,0,0),"teleport updates the active flight anchor");
        path.Reset();Check(path.Step(new Vector3(100,200,300),Vector3.Zero,.05f)==new Vector3(100,200,300),"flight reset does not reuse an old character anchor");
        Console.WriteLine("All checks used self-owned memory and synthetic render data; no live gameplay write was tested.");
    }
}

