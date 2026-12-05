using Latte.Modules;
using System.Diagnostics;
using System.Reflection;

internal static class LiveSpeed
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace)throw new InvalidOperationException("Wrong test place");
        float speed=memory.Read<float>(initial.Local.Humanoid+GameLayout.WalkSpeed),mirror=memory.Read<float>(initial.Local.Humanoid+GameLayout.WalkSpeedMirror);
        var values=ControlCatalog.Normalize(new Dictionary<string,string>());values["move.speed.enabled"]="True";values["move.speed"]="1.1";
        using var module=new GameplayModule();module.Initialize(new(new(values),"Bounded speed check",CancellationToken.None,Console.WriteLine));
        void Field(string name,object value)=>typeof(GameplayModule).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(module,value);
        Field("memory",memory);Field("reader",reader);Field("previous",initial);
        var move=typeof(GameplayModule).GetMethod("Move",BindingFlags.NonPublic|BindingFlags.Instance)!;
        try
        {
            for(int i=0;i<40;i++)
            {
                if(!reader.StillCurrent(initial))throw new InvalidOperationException("Avatar changed");
                move.Invoke(module,new object[]{initial,.016f});Thread.Sleep(16);
            }
            float changed=memory.Read<float>(initial.Local.Humanoid+GameLayout.WalkSpeed),changedMirror=memory.Read<float>(initial.Local.Humanoid+GameLayout.WalkSpeedMirror);
            bool pass=Math.Abs(changed-speed*1.1f)<.05f&&Math.Abs(changedMirror-changed)<.01f;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: speed ramp fields={changed:F3}/{changedMirror:F3}, expected={speed*1.1f:F3}");
            if(!pass)Environment.ExitCode=1;
        }
        finally
        {
            if(reader.AvatarCurrent(initial)){memory.Write(initial.Local.Humanoid+GameLayout.WalkSpeed,speed);memory.Write(initial.Local.Humanoid+GameLayout.WalkSpeedMirror,mirror);}
            Console.WriteLine("RESTORED: both original speed fields; actual walking and server enforcement unverified");
        }
    }
}
