using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Latte.Modules;

internal interface IUtilityInput
{
    void Key(int key,bool down);
    void Nudge();
}
internal sealed class DesktopUtilityInput : IUtilityInput
{
    public void Key(int key,bool down)=>TriggerInput.Key(key,down);
    public void Nudge()=>TriggerInput.Nudge();
}
internal sealed class UtilityActions
{
    readonly IUtilityInput input;
    int held;
    ulong prompt;
    double release,nextInteraction,lastNudge=double.NegativeInfinity;
    internal UtilityActions(IUtilityInput input)=>this.input=input;
    internal static int PromptKey(int code)=>code is >=97 and <=122?code-32:code is >=48 and <=57?code:code is 8 or 9 or 13 or 27 or 32?code:0;
    [StructLayout(LayoutKind.Sequential)]struct LastInput{internal uint Size,Time;}
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput input);
    internal static uint IdleMilliseconds()
    {
        var info=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
        return GetLastInputInfo(ref info)?unchecked((uint)Environment.TickCount-info.Time):0;
    }
    internal void Tick(GameFrame frame,ControlSettings settings,double now,uint idle,Func<int,bool> physicalDown,bool allowInteract=true,Func<bool>? focused=null)
    {
        if(focused!=null&&!focused()){Reset();return;}
        ScenePrompt? candidate=null;
        if(allowInteract&&settings.Toggle("misc.interact")&&frame.Scene?.Complete==true)
            candidate=frame.Scene.Prompts.Where(p=>PromptKey(p.Key)!=0&&Vector3.Distance(frame.Local.Position,p.Position)<=p.Range
                &&(!p.LineOfSight||SceneGeometry.Visible(frame.Scene,frame.CameraPosition,p.Position,p.Host)))
                .OrderBy(p=>Vector3.DistanceSquared(frame.Local.Position,p.Position)).FirstOrDefault();
        if(held!=0&&(candidate?.Instance!=prompt||now>=release))
        {Reset();nextInteraction=now+.5;}
        if(held==0&&candidate!=null&&now>=nextInteraction)
        {
            int key=PromptKey(candidate.Key);
            if(!physicalDown(key)&&(focused==null||focused()))
            {
                // Record ownership before dispatch so cleanup still attempts a release after an exception.
                held=key;prompt=candidate.Instance;release=now+Math.Max(.05,candidate.Hold);
                input.Key(key,true);
            }
        }
        if(settings.Toggle("misc.afk")&&held==0&&idle>=60000&&now-lastNudge>=60&&(focused==null||focused()))
        {input.Nudge();lastNudge=now;}
    }
    internal void Reset()
    {
        if(held==0)return;
        input.Key(held,false);held=0;prompt=0;
    }
}
