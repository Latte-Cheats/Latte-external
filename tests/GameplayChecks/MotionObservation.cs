using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class MotionObservation
{
    internal static void Run()
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());
        var reader=new GameReader(memory);var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        var clock=Stopwatch.StartNew();double next=0;float maxY=initial.Local.Position.Y;
        while(clock.Elapsed.TotalSeconds<45)
        {
            if(!reader.AvatarCurrent(initial))break;
            var p=memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Position);maxY=Math.Max(maxY,p.Y);
            if(clock.Elapsed.TotalSeconds>=next)
            {
                next=clock.Elapsed.TotalSeconds+.05;
                var v=memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Velocity);
                var state=memory.Pointer(memory.Pointer(initial.Local.Primitive+0x38)+0xa0);
                Console.WriteLine($"OBSERVE t={clock.Elapsed.TotalSeconds:F3}, dy={p.Y-initial.Local.Position.Y:F3}, vy={v.Y:F3}, cachedVy={memory.Read<Vector3>(state+0x34).Y:F3}");
            }
            Thread.Sleep(5);
        }
        Console.WriteLine($"READ-ONLY: maximum rise={maxY-initial.Local.Position.Y:F3}");
    }
}
