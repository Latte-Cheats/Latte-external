using Latte.Modules;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;

internal static class LiveFlight
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace)throw new InvalidOperationException("Wrong test place");
        var originalVelocity=memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Velocity);
        byte evaluate=memory.Read<byte>(initial.Local.Humanoid+GameLayout.EvaluateStateMachine),platform=memory.Read<byte>(initial.Local.Humanoid+GameLayout.PlatformStand);
        if(!GameState.Finite(originalVelocity)||originalVelocity.Length()>1||evaluate!=1||platform!=0)throw new InvalidOperationException("Stationary avatar with normal Humanoid state required");
        using var module=new GameplayModule();module.Initialize(new(new(ControlCatalog.Normalize(new Dictionary<string,string>())),"Bounded flight check",CancellationToken.None,Console.WriteLine));
        void Field(string name,object value)=>typeof(GameplayModule).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(module,value);
        Field("memory",memory);Field("reader",reader);Field("previous",initial);Field("flying",true);
        var watch=Stopwatch.StartNew();double last=0;float drift=0;Vector3? hover=null;int samples=0;
        try
        {
            while(watch.Elapsed.TotalSeconds<5)
            {
                double now=watch.Elapsed.TotalSeconds;float dt=(float)Math.Clamp(now-last,0,.05);last=now;
                var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
                if(frame.Local.Character!=initial.Local.Character||!reader.StillCurrent(frame))throw new InvalidOperationException("Avatar changed");
                if(Vector3.Distance(frame.Local.Position,initial.Local.Position)>8||memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Velocity).Length()>100)throw new InvalidOperationException("Flight exceeded bounded limits");
                if(now>=1.5&&now<3){hover??=frame.Local.Position;drift=Math.Max(drift,Vector3.Distance(frame.Local.Position,hover.Value));}
                module.FlightStep(frame,now<1.5?Vector3.UnitY*2:now>=3&&now<3.5?Vector3.UnitX*2:Vector3.Zero,dt);samples++;
                double until=watch.Elapsed.TotalSeconds+.005;while(watch.Elapsed.TotalSeconds<until)Thread.SpinWait(64);
            }
            var final=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
            float ascent=(hover??final.Local.Position).Y-initial.Local.Position.Y,side=final.Local.Position.X-initial.Local.Position.X;
            bool pass=ascent>1.5&&ascent<4.5&&drift<.4&&side>.6&&side<1.4;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: ascent={ascent:F3}, hover drift={drift:F3}, sideways displacement={side:F3}, samples={samples}");
            if(!pass)Environment.ExitCode=1;
        }
        finally
        {
            typeof(GameplayModule).GetMethod("SafeRestore",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(module,null);
            if(reader.AvatarCurrent(initial))
            {
                if(memory.Read<byte>(initial.Local.Humanoid+GameLayout.EvaluateStateMachine)!=evaluate||memory.Read<byte>(initial.Local.Humanoid+GameLayout.PlatformStand)!=platform)throw new InvalidOperationException("Flight Humanoid state restoration failed");
                memory.Write(initial.Local.Primitive+GameLayout.Velocity,originalVelocity);
            }
            Console.WriteLine("RESTORED: original Humanoid state and root velocity; no body transforms rewritten");
        }
    }
}
