using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class LiveJump
{
    internal static void Run(ulong expectedPlace,bool secondRequest=true)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var initial=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(initial.PlaceId!=expectedPlace||memory.Read<Vector3>(initial.Local.Primitive+GameLayout.Velocity).Length()>1)throw new InvalidOperationException("Stationary target place required");
        byte originalJump=memory.Read<byte>(initial.Local.Humanoid+GameLayout.Jump),originalEvaluate=memory.Read<byte>(initial.Local.Humanoid+GameLayout.EvaluateStateMachine),originalPlatform=memory.Read<byte>(initial.Local.Humanoid+GameLayout.PlatformStand);
        var jump=new JumpOverride();var watch=Stopwatch.StartNew();bool first=false,second=false,logged=false;float peak=initial.Local.Position.Y,secondHeight=0,secondVelocity=0,boostRise=0;
        ulong state=memory.Pointer(initial.Local.Humanoid+GameLayout.HumanoidState);
        Console.WriteLine($"JUMP BASELINE: statePointerValid={ProcessMemory.Valid(state)}, stateId={(ProcessMemory.Valid(state)?memory.Read<int>(state+GameLayout.HumanoidStateId):-1)}, power={memory.Read<float>(initial.Local.Humanoid+GameLayout.JumpPower)}");
        try
        {
            while(watch.Elapsed.TotalSeconds<2)
            {
                var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);double now=watch.Elapsed.TotalSeconds;
                bool request=false;
                if(!logged&&now>=.04){logged=true;state=memory.Pointer(frame.Local.Humanoid+GameLayout.HumanoidState);Console.WriteLine($"FIRST JUMP: stateId={(ProcessMemory.Valid(state)?memory.Read<int>(state+GameLayout.HumanoidStateId):-1)}");}
                if(!first){first=true;request=true;}
                else if(secondRequest&&!second&&now>=.4){second=true;request=true;secondHeight=frame.Local.Position.Y-initial.Local.Position.Y;secondVelocity=memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Velocity).Y;state=memory.Pointer(frame.Local.Humanoid+GameLayout.HumanoidState);Console.WriteLine($"SECOND JUMP: stateId={(ProcessMemory.Valid(state)?memory.Read<int>(state+GameLayout.HumanoidStateId):-1)}, priorVy={secondVelocity:F3}");}
                if(frame.Local.Character!=initial.Local.Character||Vector3.Distance(frame.Local.Position,initial.Local.Position)>20)throw new InvalidOperationException("Jump exceeded probe bounds");
                jump.Tick(memory,reader,frame,request,true,now);peak=Math.Max(peak,frame.Local.Position.Y);
                if(second)boostRise=Math.Max(boostRise,frame.Local.Position.Y-initial.Local.Position.Y-secondHeight);
                var delay=Stopwatch.StartNew();while(delay.Elapsed.TotalMilliseconds<3)Thread.SpinWait(32);
            }
            bool pass=secondRequest?secondHeight>.5f&&secondVelocity<0&&boostRise>1:peak-initial.Local.Position.Y>1;
            Console.WriteLine($"LIVE {(pass?"PASS":"FAIL")}: second jump requested {secondHeight:F3} studs above start, added rise={boostRise:F3}, peak rise={peak-initial.Local.Position.Y:F3}");
            if(!pass)Environment.ExitCode=1;
        }
        finally{jump.Restore(memory,reader,initial);if(reader.AvatarCurrent(initial)&&(memory.Read<byte>(initial.Local.Humanoid+GameLayout.Jump)!=originalJump||memory.Read<byte>(initial.Local.Humanoid+GameLayout.EvaluateStateMachine)!=originalEvaluate||memory.Read<byte>(initial.Local.Humanoid+GameLayout.PlatformStand)!=originalPlatform))throw new InvalidOperationException("Jump state restoration failed");Console.WriteLine("RESTORED: original jump, EvaluateStateMachine and PlatformStand; no body transform writes");}
    }
}
