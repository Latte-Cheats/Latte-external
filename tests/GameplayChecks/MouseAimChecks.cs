using Latte.Modules;
using System.Numerics;

// Simulates the game turning its own camera: a move sent now lands one game frame later, scaled by an unknown
// pixels-per-count. These say nothing about a real game's sensitivity or input latency.
internal static class MouseAimChecks
{
    static void Check(bool pass,string message){if(!pass)throw new Exception("FAIL: "+message);}
    static (float Final,float Peak,int Flips) Run(float trueGain,Vector2 start,double smoothing,string mode,int steps=120)
    {
        var aim=new MouseAimController();var error=start;var pending=Vector2.Zero;float peak=error.Length();int flips=0;double now=1;
        float previousX=error.X;
        for(int i=0;i<steps;i++)
        {
            error-=pending*trueGain;pending=Vector2.Zero;
            var (x,y)=aim.Step(7,error,now,smoothing,mode);
            pending=new Vector2(x,y);
            if(MathF.Sign(error.X)!=MathF.Sign(previousX)&&MathF.Abs(error.X)>2)flips++;
            previousX=error.X;peak=MathF.Max(peak,error.Length());now+=MouseAimController.Interval;
        }
        return (error.Length(),peak,flips);
    }
    // Target drifting at a constant screen velocity; returns the mean error over the last 40 frames and the largest frame-to-frame command change.
    static (float Tracking,float Jerk) Track(float trueGain,double smoothing,Vector2 drift)
    {
        var aim=new MouseAimController();var error=new Vector2(240,-90);var pending=Vector2.Zero;double now=1;var last=Vector2.Zero;float jerk=0,sum=0;
        for(int i=0;i<160;i++)
        {
            error-=pending*trueGain;error+=drift;pending=Vector2.Zero;
            var (x,y)=aim.Step(7,error,now,smoothing,"Smooth");
            var command=new Vector2(x,y);if(i<60)jerk=MathF.Max(jerk,(command-last).Length());last=command;pending=command;
            if(i>=120)sum+=error.Length();now+=MouseAimController.Interval;
        }
        return (sum/40,jerk);
    }
    internal static void Run()
    {
        // Zero smoothing is a hard lock: settles fast, never rings, and holds a moving target close.
        foreach(var gain in new[]{1.5f,4f,12f})
        {
            var (final,peak,flips)=Run(gain,new Vector2(300,-120),0,"Smooth",14);
            Check(final<3,$"zero smoothing did not lock within 14 frames at {gain} px/count (final {final:F1} px)");
            Check(peak<=new Vector2(300,-120).Length()*1.3f&&flips<=2,$"zero smoothing overshot or rang at {gain} px/count");
            var moving=Track(gain,0,new Vector2(3.3f,-1.2f));
            Check(moving.Tracking<14,$"zero smoothing lagged a moving target by {moving.Tracking:F1} px at {gain} px/count");
        }
        Check(MouseAimController.Rate(0,"Smooth")>MouseAimController.Rate(1,"Smooth")&&MouseAimController.Rate(1,"Smooth")>MouseAimController.Rate(35,"Smooth")&&MouseAimController.Rate(35,"Smooth")>MouseAimController.Rate(100,"Smooth"),"aim rate is not monotonic in smoothing");
        Check(MouseAimController.Rate(0,"Smooth")-MouseAimController.Rate(1,"Smooth")<4,"aim rate jumps between smoothing 0 and 1");
        Check(MouseAimController.Tau(0,"Smooth")==0&&MouseAimController.Tau(60,"Smooth")>MouseAimController.Tau(20,"Smooth"),"command filter is wrong at zero or not increasing");
        var hard=Track(4f,0,Vector2.Zero);var soft=Track(4f,35,Vector2.Zero);
        Check(soft.Jerk<hard.Jerk*.7f,$"smoothing 35 is not gentler than the hard lock (jerk {soft.Jerk:F1} vs {hard.Jerk:F1} counts)");
        foreach(var gain in new[]{1.5f,4f,12f})
        {
            var s=Track(gain,70,Vector2.Zero);Check(s.Tracking<8,$"heavy smoothing never converged at {gain} px/count ({s.Tracking:F1} px)");var m=Track(gain,35,Vector2.Zero);Check(m.Tracking<3+gain*.55f,$"moderate smoothing never settled at {gain} px/count ({m.Tracking:F1} px)");
        }
        foreach(var gain in new[]{1.5f,4f,12f})
        {
            var (final,peak,flips)=Run(gain,new Vector2(300,-120),35,"Smooth");
            Check(final<3,$"mouse aim did not settle on target at {gain} px/count (final {final:F1} px)");
            Check(peak<=new Vector2(300,-120).Length()*1.3f,$"mouse aim overshot at {gain} px/count (peak {peak:F0} px)");
            Check(flips<=2,$"mouse aim oscillated at {gain} px/count ({flips} sign flips)");
        }
        var instant=Run(4f,new Vector2(-250,90),0,"Instant");
        Check(instant.Final<3,"instant mouse aim did not settle");
        var dead=new MouseAimController();
        Check(dead.Step(1,new Vector2(1,1),1,35,"Smooth")==(0,0),"error inside the dead zone produced movement");
        var nan=new MouseAimController();
        Check(nan.Step(1,new Vector2(float.NaN,0),1,35,"Smooth")==(0,0),"a non-finite error produced movement");
        var pace=new MouseAimController();pace.Step(1,new Vector2(200,0),1,35,"Smooth");
        Check(pace.Step(1,new Vector2(200,0),1.001,35,"Smooth")==(0,0),"corrections were not limited to one per game frame");
        var big=new MouseAimController();var move=big.Step(1,new Vector2(9000,0),1,0,"Instant");
        Check(Math.Abs(move.X)<=MouseAimController.MaxCounts,"a single correction exceeded the per-step cap");
        var swap=new MouseAimController();swap.Step(1,new Vector2(200,0),1,35,"Smooth");
        Check(swap.Step(2,new Vector2(200,0),1.001,35,"Smooth")!=(0,0),"a target swap did not reset the pacing");
        Console.WriteLine("PASS: mouse aim settles without overshoot across 1.5-12 px/count, respects dead zone, pacing, cap, target swap and non-finite input");
    }
}
