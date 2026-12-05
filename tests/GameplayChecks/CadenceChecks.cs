using Latte.Modules;
using System.Diagnostics;

internal static class CadenceChecks
{
    internal static void Run()
    {
        var stamps=new List<double>();var gate=new object();var watch=Stopwatch.StartNew();
        using var ticker=new HighResolutionTicker(()=>{lock(gate)stamps.Add(watch.Elapsed.TotalMilliseconds);});
        ticker.SetEnabled(true);Thread.Sleep(180);ticker.SetEnabled(false);Thread.Sleep(20);
        int stopped;lock(gate)stopped=stamps.Count;
        Thread.Sleep(40);lock(gate)if(stamps.Count!=stopped)throw new Exception("Frame clock continued after disable");
        double[] deltas;lock(gate)deltas=stamps.Zip(stamps.Skip(1),(a,b)=>b-a).Order().ToArray();
        if(deltas.Length<15||deltas[deltas.Length/2]>12)throw new Exception("Frame clock cadence too slow");
        ticker.SetEnabled(true);Thread.Sleep(40);ticker.SetEnabled(false);
        lock(gate)if(stamps.Count<=stopped)throw new Exception("Frame clock did not restart");
        Console.WriteLine($"PASS: native frame clock cadence, stop and restart (median={deltas[deltas.Length/2]:F2} ms)");
    }
}
