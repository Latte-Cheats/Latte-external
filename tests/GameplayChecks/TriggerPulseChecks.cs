using Latte.Modules;

internal static class TriggerPulseChecks
{
    internal static void Run()
    {
        double now=0;var events=new List<(bool Down,double Time)>();var pulse=new TriggerPulse(down=>events.Add((down,now)));var sequence=new TriggerSequence();
        for(int i=0;i<=34;i++){now=i*.005;pulse.Tick(sequence.Step(1,true,now,.035,3),false,now);}
        if(events.Count!=6||pulse.Held)throw new Exception("Trigger burst did not complete three paired clicks");
        for(int i=0;i<6;i+=2)if(!events[i].Down||events[i+1].Down||events[i+1].Time-events[i].Time<.024)throw new Exception("Trigger press was shorter than a game frame");
        now=1;pulse.Tick(true,false,now);pulse.Reset(false);
        if(pulse.Held||events[^1].Down)throw new Exception("Trigger cancellation left a button held");
        now=2;pulse.Tick(true,false,now);int before=events.Count;pulse.Reset(true);
        if(pulse.Held||events.Count!=before)throw new Exception("Trigger cleanup released the user's physical button");
        var failed=new List<bool>();var failure=new TriggerPulse(down=>{failed.Add(down);if(down)throw new InvalidOperationException("blocked test input");});
        try{failure.Tick(true,false,0);throw new Exception("Blocked input accepted");}catch(InvalidOperationException){}
        if(failure.Held||!failed.SequenceEqual(new[]{true,false}))throw new Exception("Failed trigger dispatch did not attempt a release");
        Console.WriteLine("PASS: timed trigger bursts hold/release across frames, cancel cleanly, preserve physical input and recover from a blocked press");
    }
}
