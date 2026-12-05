using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class LiveCamera
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace)throw new InvalidOperationException("Wrong test place");
        int type=memory.Read<int>(initial.Camera+GameLayout.CameraType);var camera=new FreeCamera();
        GameState.Project(initial.Local.Head,initial.ViewProjection,800,599,out var before);
        try
        {
            camera.Start(memory,reader,initial);
            float maximumProjection=0,maximumPosition=0;
            for(int i=0;i<200;i++)
            {
                camera.Step(memory,reader,initial,0,1,0,Vector2.Zero,2,.005f);
                var changed=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
                GameState.Project(initial.Local.Head,changed.ViewProjection,800,599,out var after);
                maximumProjection=Math.Max(maximumProjection,Vector2.Distance(before,after));maximumPosition=Math.Max(maximumPosition,Vector3.Distance(changed.CameraPosition,initial.CameraPosition));
                var wait=Stopwatch.StartNew();while(wait.Elapsed.TotalMilliseconds<3)Thread.SpinWait(32);
            }
            bool pass=maximumPosition>1.9f&&maximumProjection>5;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: free camera peak field displacement={maximumPosition:F3}, peak rendered projection displacement={maximumProjection:F3} px");
            if(!pass)Environment.ExitCode=1;
        }
        finally
        {
            camera.Stop(memory,reader);
            if(memory.Read<int>(initial.Camera+GameLayout.CameraType)!=type)throw new InvalidOperationException("Camera type restoration failed");
            Console.WriteLine("RESTORED: original camera pose and camera type");
        }
    }
}
