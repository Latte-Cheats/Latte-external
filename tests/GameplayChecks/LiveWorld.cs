using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class LiveWorld
{
    internal static void Run(ulong expectedPlace,bool preview=false)
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());
        var reader=new GameReader(memory);
        var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        if(frame.PlaceId!=expectedPlace)throw new InvalidOperationException("Wrong test place");
        ulong lighting=memory.Find(frame.Model,"Lighting",true);
        float brightness=memory.Read<float>(lighting+GameLayout.Brightness),fog=memory.Read<float>(lighting+GameLayout.FogEnd),fov=memory.Read<float>(frame.Camera+GameLayout.CameraFov);
        var ambient=memory.Read<Vector3>(lighting+GameLayout.Ambient);
        byte shadows=memory.Read<byte>(lighting+GameLayout.GlobalShadows);
        var values=new Dictionary<string,string>{{"world.bright","True"},{"world.fog","True"},{"world.shadow","True"},{"world.camera.enabled","True"},{"world.fov","90"}};
        var world=new WorldOverrides();
        void Check(bool pass,string label){if(!pass)throw new Exception(label);Console.WriteLine("LIVE PASS: "+label);}
        try
        {
            if(!reader.StillCurrent(frame))throw new InvalidOperationException("Character/camera changed");
            world.Apply(memory,frame,new(values));
            Check(memory.Read<float>(lighting+GameLayout.Brightness)==3&&memory.Read<Vector3>(lighting+GameLayout.Ambient)==Vector3.One,"fullbright fields read back");
            Check(memory.Read<float>(lighting+GameLayout.FogEnd)==1_000_000f,"fog end field read back");
            Check(memory.Read<byte>(lighting+GameLayout.GlobalShadows)==0,"shadow field read back");
            Check(Math.Abs(memory.Read<float>(frame.Camera+GameLayout.CameraFov)-MathF.PI/2)<.001f,"camera FOV is stored in radians");
            if(preview)Thread.Sleep(8000);
        }
        finally{world.Restore(memory,reader,frame);}
        Check(memory.Read<float>(lighting+GameLayout.Brightness)==brightness&&memory.Read<Vector3>(lighting+GameLayout.Ambient)==ambient
            &&memory.Read<float>(lighting+GameLayout.FogEnd)==fog&&memory.Read<byte>(lighting+GameLayout.GlobalShadows)==shadows
            &&memory.Read<float>(frame.Camera+GameLayout.CameraFov)==fov,"all original world properties restored");
        Console.WriteLine("Client-memory readback only; rendered changes and persistence require separate observation.");
    }
}
