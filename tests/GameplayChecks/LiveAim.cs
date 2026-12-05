using Latte.Modules;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class LiveAim
{
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr window,out Bounds bounds);
    [StructLayout(LayoutKind.Sequential)]struct Bounds{internal int Left,Top,Right,Bottom;}
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame(true)??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace||!GetClientRect(memory.Window,out var bounds))throw new InvalidOperationException("Wrong test place/window");
        var selected=Targeting.Select(initial,bounds.Right,bounds.Bottom,250,false,"Head",0,null);
        if(selected==null){Console.WriteLine("BLOCKED: no live target inside the 250-pixel aim FOV");Environment.ExitCode=2;return;}
        var original=memory.Read<Rotation9>(initial.Camera+GameLayout.CameraRotation);
        var values=ControlCatalog.Normalize(new Dictionary<string,string>());values["aim.enabled"]="True";values["aim.type"]="Instant";values["aim.fov"]="250";values["aim.sticky"]="True";
        using var module=new GameplayModule();module.Initialize(new(new(values),"Bounded camera aim check",CancellationToken.None,Console.WriteLine));
        void Field(string name,object value)=>typeof(GameplayModule).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(module,value);
        Field("memory",memory);Field("reader",reader);Field("previous",initial);Field("aimLatched",true);Field("stickyTarget",selected.Player);
        var aim=typeof(GameplayModule).GetMethod("Aim",BindingFlags.NonPublic|BindingFlags.Instance)!;
        int close=0,samples=0;float best=float.PositiveInfinity;var center=new Vector2(bounds.Right/2f,bounds.Bottom/2f);
        try
        {
            for(int i=0;i<150;i++)
            {
                var frame=reader.ReadFrame(true)??throw new InvalidOperationException(reader.Status);
                if(!reader.StillCurrent(initial))throw new InvalidOperationException("Camera changed");
                aim.Invoke(module,new object[]{frame,.004f});
                var observed=reader.ReadFrame(true)??throw new InvalidOperationException(reader.Status);
                var target=observed.Others.FirstOrDefault(a=>a.Player==selected.Player);
                if(target==null)throw new InvalidOperationException("Target left the test");
                if(GameState.Project(target.Head,observed.ViewProjection,bounds.Right,bounds.Bottom,out var screen))
                {
                    float distance=Vector2.Distance(screen,center);best=Math.Min(best,distance);if(i>30){samples++;if(distance<10)close++;}
                }
                var wait=Stopwatch.StartNew();while(wait.Elapsed.TotalMilliseconds<2)Thread.SpinWait(32);
            }
            bool pass=samples>0&&close>samples/4;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: camera aim rendered target within 10 px in {close}/{samples} samples, best={best:F3} px; no shots fired");
            if(!pass)Environment.ExitCode=1;
        }
        finally{if(reader.StillCurrent(initial))memory.Write(initial.Camera+GameLayout.CameraRotation,original);Console.WriteLine("RESTORED: original camera rotation");}
    }
}
