using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class PhysicsPoseProbe
{
    internal static void Run(ulong expectedPlace)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());var reader=new GameReader(memory);
        var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(frame.PlaceId!=expectedPlace||memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Velocity).Length()>1)throw new InvalidOperationException("Stationary target place required");
        ulong body=memory.Pointer(frame.Local.Primitive+0x38),state=memory.Pointer(body+0xa0);
        var original=memory.Read<Vector3>(state+0x28);
        if(Vector3.Distance(original,frame.Local.Position)>.05f||!GameState.ValidRotation(memory.Read<Rotation9>(state+4).Matrix()))throw new InvalidOperationException("Candidate transform validation failed");
        bool Current()=>reader.AvatarCurrent(frame)&&memory.Pointer(frame.Local.Primitive+0x38)==body&&memory.Pointer(body+0xa0)==state;
        try
        {
            if(!Current())throw new InvalidOperationException("Avatar changed");
            memory.Write(state+0x28,original+new Vector3(.25f,0,0));
            foreach(int delay in new[]{0,25,75})
            {
                Thread.Sleep(delay);if(!Current())throw new InvalidOperationException("Avatar changed");
                Console.WriteLine($"POSE CANDIDATE delayMs={delay}, rootDelta={memory.Read<Vector3>(frame.Local.Primitive+GameLayout.Position)-frame.Local.Position}, candidateDelta={memory.Read<Vector3>(state+0x28)-original}");
            }
        }
        finally{if(Current())memory.Write(state+0x28,original);Console.WriteLine("RESTORED: measured pose candidate only; no other body fields changed");}
    }
}
