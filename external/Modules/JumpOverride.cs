using System;
using System.Numerics;

namespace Latte.Modules;

internal sealed class JumpOverride
{
    ulong humanoid;
    byte? original;
    double until;
    float requestedPower;
    byte evaluate,platform;
    double lastRequest,stableSince=-1;
    float lastY;
    internal void Tick(ProcessMemory memory,GameReader reader,GameFrame frame,bool request,bool enabled,double now)
    {
        if(!enabled)Restore(memory,reader,frame);
        if(!enabled)return;
        if(request)
        {
            if(!reader.StillCurrent(frame))throw new InvalidOperationException("Jump avatar changed");
            var velocity=memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Velocity);
            float power=memory.Read<float>(frame.Local.Humanoid+GameLayout.JumpPower);
            byte jump=memory.Read<byte>(frame.Local.Humanoid+GameLayout.Jump);
            if(!GameState.Finite(velocity)||!float.IsFinite(power)||power is <0 or >500||jump>1)throw new InvalidOperationException("Jump state failed validation");
            if(!original.HasValue)
            {
                evaluate=memory.Read<byte>(frame.Local.Humanoid+GameLayout.EvaluateStateMachine);platform=memory.Read<byte>(frame.Local.Humanoid+GameLayout.PlatformStand);
                if(evaluate>1||platform>1)throw new InvalidOperationException("Jump Humanoid state failed validation");
            }
            original??=jump;humanoid=frame.Local.Humanoid;until=now+.06;lastRequest=now;stableSince=-1;lastY=frame.Local.Position.Y;requestedPower=power;
            memory.Write(humanoid+GameLayout.Jump,(byte)1);
            velocity.Y=power;memory.Write(frame.Local.Primitive+GameLayout.Velocity,velocity);
        }
        if(original.HasValue)
        {
            if(humanoid!=frame.Local.Humanoid)throw new InvalidOperationException("Jump Humanoid changed");
            memory.Write(humanoid+GameLayout.PlatformStand,(byte)1);
            memory.Write(humanoid+GameLayout.EvaluateStateMachine,(byte)0);
            var current=memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Velocity);
            if(!GameState.Finite(current))throw new InvalidOperationException("Jump velocity failed validation");
            if(now<until){memory.Write(humanoid+GameLayout.Jump,(byte)1);current.Y=requestedPower;memory.Write(frame.Local.Primitive+GameLayout.Velocity,current);}
            else
            {
                memory.Write(humanoid+GameLayout.Jump,(byte)0);
                bool stable=Math.Abs(current.Y)<1&&Math.Abs(frame.Local.Position.Y-lastY)<.03f;
                if(!stable)stableSince=-1;else if(stableSince<0)stableSince=now;
                lastY=frame.Local.Position.Y;
                if(stableSince>=0&&now-stableSince>=.08||now-lastRequest>=5)Restore(memory,reader,frame);
            }
        }
    }
    internal void Restore(ProcessMemory memory,GameReader reader,GameFrame frame)
    {
        try
        {
            if(original.HasValue&&humanoid==frame.Local.Humanoid&&reader.AvatarCurrent(frame))
            {
                Exception? failure=null;
                void Attempt(Action a){try{a();}catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){failure=e;}}
                Attempt(()=>memory.Write(humanoid+GameLayout.Jump,original.Value));
                Attempt(()=>memory.Write(humanoid+GameLayout.PlatformStand,platform));
                Attempt(()=>memory.Write(humanoid+GameLayout.EvaluateStateMachine,evaluate));
                if(failure!=null)throw new InvalidOperationException("Jump state restoration failed",failure);
            }
        }
        finally{Clear();}
    }
    internal void Clear(){original=null;humanoid=0;until=0;stableSince=-1;}
}
