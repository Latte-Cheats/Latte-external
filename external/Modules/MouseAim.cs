using System;
using System.Numerics;

namespace Latte.Modules;

// Closed-loop relative-mouse aim. Screen space: client pixels, +Y down, error = target minus client centre.
// The game's own camera script does the turning, so nothing fights a camera write. Pixels per mouse count
// depends on the game and its sensitivity: it starts at a deliberately high (cautious) guess and is learned
// from the observed response. Uncalibrated until measured in a target game.
internal sealed class MouseAimController
{
    internal const double Interval=.016;
    internal const float Dead=.75f,MaxCounts=120,InitialGain=6,MinGain=.05f,MaxGain=30;
    ulong target;
    double nextStep;
    Vector2 residual,lastCounts,lastError,velocity;
    bool haveLast;
    internal float PixelsPerCount {get;private set;}=InitialGain;
    internal void Reset(){target=0;nextStep=0;residual=lastCounts=lastError=velocity=default;haveLast=false;}
    // Corrections per second toward the target; smoothing 0..100 slows it, Instant is the fastest stable rate.
    // Continuous in smoothing: LockRate at 0, easing down exponentially so there is no jump between 0 and 1.
    internal static double Rate(double smoothing,string mode)=>mode=="Instant"||smoothing<=0?LockRate:Math.Max(.6,LockRate*Math.Exp(-smoothing/20));
    // Command low-pass time constant in seconds: none at zero smoothing, so the lock stays hard; otherwise it ramps the
    // speed up and down instead of stepping, which is what reads as glitchy motion.
    internal static double Tau(double smoothing,string mode)=>mode=="Instant"||smoothing<=0?0:.02+smoothing/100*.14;
    // Zero smoothing locks on: about 65% of the remaining error per game frame, the fastest rate that stays damped
    // when the game applies a move one frame late (uncalibrated against a real client).
    internal const double LockRate=66;
    internal (int X,int Y) Step(ulong player,Vector2 error,double now,double smoothing,string mode)
    {
        if(!MouseCalibration.Finite(error)){Reset();return default;}
        if(player!=target){Reset();target=player;}
        // One correction per game frame: a faster one would stack on movement the game has not applied yet.
        if(now<nextStep)return default;
        nextStep=now+Interval;
        if(haveLast)
        {
            float moved=Vector2.Dot(lastCounts,lastCounts);
            if(moved>=1)
            {
                float observed=Vector2.Dot(lastError-error,lastCounts)/moved;
                if(float.IsFinite(observed)&&observed>=MinGain&&observed<=MaxGain)PixelsPerCount+=(observed-PixelsPerCount)*.2f*MathF.Min(1,moved/9);
            }
        }
        haveLast=false;
        if(error.Length()<Dead){residual=default;velocity=default;return default;}
        float factor=(float)(1-Math.Exp(-Rate(smoothing,mode)*Interval));
        var counts=error*factor/PixelsPerCount+residual;
        double tau=Tau(smoothing,mode);
        if(tau>0){velocity+=(counts-velocity)*(float)(1-Math.Exp(-Interval/tau));counts=velocity;}else velocity=counts;
        if(counts.Length()>MaxCounts)counts*=MaxCounts/counts.Length();
        int x=(int)MathF.Round(counts.X),y=(int)MathF.Round(counts.Y);
        residual=counts-new Vector2(x,y);
        lastCounts=new Vector2(x,y);lastError=error;haveLast=x!=0||y!=0;
        return (x,y);
    }
}
