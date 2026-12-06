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
    internal static void Run()
    {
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
