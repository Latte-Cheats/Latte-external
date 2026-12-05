using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class LiveClock
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(frame.PlaceId!=expectedPlace)throw new InvalidOperationException("Wrong test place");
        ulong lighting=memory.Find(frame.Model,"Lighting",true),original=memory.Read<ulong>(lighting+GameLayout.ClockTime);
        if(original>=86_400_000_000UL)throw new InvalidOperationException("Clock integer failed validation");
        var originalSun=memory.Read<Vector3>(lighting+0x168);
        Console.WriteLine($"CLOCK: raw={original}, hours={original/3_600_000_000d:F3}, sun={originalSun}");
        try
        {
            var clock=Stopwatch.StartNew();while(clock.Elapsed.TotalSeconds<8)
            {
                if(!reader.StillCurrent(frame))throw new InvalidOperationException("World changed");
                memory.Write(lighting+GameLayout.ClockTime,79_200_000_000UL);Thread.Sleep(10);
            }
            Console.WriteLine($"CLOCK AFTER: raw={memory.Read<ulong>(lighting+GameLayout.ClockTime)}, sun={memory.Read<Vector3>(lighting+0x168)}");
        }
        finally{if(reader.Model()==frame.Model&&memory.Find(frame.Model,"Lighting",true)==lighting)memory.Write(lighting+GameLayout.ClockTime,original);Console.WriteLine($"RESTORED: clock raw={memory.Read<ulong>(lighting+GameLayout.ClockTime)}; rendered lighting invalidation remains unresolved");}
    }
}
