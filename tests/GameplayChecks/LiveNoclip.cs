using Latte.Modules;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;

internal static class LiveNoclip
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace||memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Velocity).Length()>1)throw new InvalidOperationException("Stationary target place required");
        var snapshot=new SceneReader(memory).Read(initial,0,CancellationToken.None);
        var floor=SceneGeometry.Cast(snapshot,initial.Local.Position,-Vector3.UnitY,5,true);
        if(!snapshot.Complete||floor==null||!floor.Value.Part.ExactBox){Console.WriteLine("BLOCKED: no supported block floor beneath the avatar");Environment.ExitCode=2;return;}
        var values=ControlCatalog.Normalize(new Dictionary<string,string>());values["move.noclip"]="True";values["move.flight"]="True";
        using var module=new GameplayModule();module.Initialize(new(new(values),"Bounded noclip check",CancellationToken.None,Console.WriteLine));
        void Field(string name,object value)=>typeof(GameplayModule).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(module,value);
        Field("memory",memory);Field("reader",reader);Field("previous",initial);
        Field("flying",true);
        var move=typeof(GameplayModule).GetMethod("Move",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var parts=((IEnumerable<(ulong Part,ulong Primitive)>)typeof(GameplayModule).GetMethod("Parts",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(module,new object[]{initial})!).ToArray();
        var original=parts.Select(p=>(p.Part,p.Primitive,Flags:memory.Read<byte>(p.Primitive+GameLayout.Flags))).ToArray();
        float minimumY=initial.Local.Position.Y;var watch=Stopwatch.StartNew();
        try
        {
            double last=0;
            while(watch.Elapsed.TotalSeconds<.3)
            {
                if(!reader.StillCurrent(initial))throw new InvalidOperationException("Avatar changed");
                var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
                double now=watch.Elapsed.TotalSeconds;float dt=(float)Math.Clamp(now-last,0,.03);last=now;
                move.Invoke(module,new object[]{frame,dt});module.FlightStep(frame,-Vector3.UnitY*2,dt);
                float y=memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Position).Y;minimumY=Math.Min(minimumY,y);
                if(initial.Local.Position.Y-y>2)break;
                var wait=Stopwatch.StartNew();while(wait.Elapsed.TotalMilliseconds<2)Thread.SpinWait(32);
            }
            bool bits=parts.All(p=>(memory.Read<byte>(p.Primitive+GameLayout.Flags)&8)==0);
            bool pass=bits&&initial.Local.Position.Y-minimumY>.2f;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: flight+noclip body collision bits cleared={bits}, downward movement through block floor={initial.Local.Position.Y-minimumY:F3} studs");
            if(!pass)Environment.ExitCode=1;
        }
        finally
        {
            typeof(GameplayModule).GetMethod("SafeRestore",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(module,null);
            if(reader.AvatarCurrent(initial))
            {
                var current=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
                if(Vector3.Distance(current.Local.Position,initial.Local.Position)>4)throw new InvalidOperationException("Avatar moved beyond restoration bounds");
                module.TranslateAvatar(current,initial.Local.Position-current.Local.Position);
                if(original.Any(p=>(memory.Read<byte>(p.Primitive+GameLayout.Flags)&8)!=(p.Flags&8)))throw new InvalidOperationException("Noclip restoration failed");
            }
            Console.WriteLine("RESTORED: collision bits and bounded original root position");
        }
    }
}
