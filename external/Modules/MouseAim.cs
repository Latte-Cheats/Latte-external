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
    internal const float Dead=1.5f,MaxCounts=120,InitialGain=6,MinGain=.05f,MaxGain=30;
    ulong target;
    double nextStep;
    Vector2 residual,lastCounts,lastError;
    bool haveLast;
    internal float PixelsPerCount {get;private set;}=InitialGain;
    internal void Reset(){target=0;nextStep=0;residual=lastCounts=lastError=default;haveLast=false;}
    // Corrections per second toward the target; smoothing 0..100 slows it, Instant is the fastest stable rate.
    internal static double Rate(double smoothing,string mode)=>mode=="Instant"?40:Math.Max(2,(100-smoothing)*.25);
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
            if(moved>=9)
            {
                float observed=Vector2.Dot(lastError-error,lastCounts)/moved;
                if(float.IsFinite(observed)&&observed>=MinGain&&observed<=MaxGain)PixelsPerCount+=(observed-PixelsPerCount)*.2f;
            }
        }
        haveLast=false;
        if(error.Length()<Dead){residual=default;return default;}
        float factor=(float)(1-Math.Exp(-Rate(smoothing,mode)*Interval));
        var counts=error*factor/PixelsPerCount+residual;
        if(counts.Length()>MaxCounts)counts*=MaxCounts/counts.Length();
        int x=(int)MathF.Round(counts.X),y=(int)MathF.Round(counts.Y);
        residual=counts-new Vector2(x,y);
        lastCounts=new Vector2(x,y);lastError=error;haveLast=x!=0||y!=0;
        return (x,y);
    }
}
