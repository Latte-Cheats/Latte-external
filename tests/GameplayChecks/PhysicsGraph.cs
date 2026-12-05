using Latte.Modules;
using System.Diagnostics;
using System.Numerics;

internal static class PhysicsGraph
{
    internal static void Run()
    {
        using var memory=new ProcessMemory(Process.GetProcessesByName("RobloxPlayerBeta").Single());
        var reader=new GameReader(memory);var frame=reader.ReadFrame()??throw new InvalidOperationException(reader.Status);
        var pending=new Queue<(ulong Address,int Depth,string Path)>();var seen=new HashSet<ulong>();
        pending.Enqueue((frame.Local.Primitive,0,"rootPrimitive"));int read=0,matches=0;var clock=Stopwatch.StartNew();
        Console.WriteLine($"READ-ONLY GRAPH: build={GameLayout.Build}, position={frame.Local.Position}; all printed addresses are runtime VA");
        while(pending.Count>0&&read<768&&clock.Elapsed.TotalSeconds<3)
        {
            var node=pending.Dequeue();if(!seen.Add(node.Address))continue;
            byte[] bytes;
            try{bytes=memory.Bytes(node.Address,0x600);}catch(System.ComponentModel.Win32Exception){continue;}catch(InvalidOperationException){continue;}
            read++;
            for(int i=36;i+12<=bytes.Length;i+=4)
            {
                var p=new Vector3(BitConverter.ToSingle(bytes,i),BitConverter.ToSingle(bytes,i+4),BitConverter.ToSingle(bytes,i+8));
                if(Vector3.DistanceSquared(p,frame.Local.Position)>.001f)continue;
                var rotation=System.Runtime.InteropServices.MemoryMarshal.Read<Rotation9>(bytes.AsSpan(i-36,36));
                if(!GameState.ValidRotation(rotation.Matrix()))continue;
                Console.WriteLine($"TRANSFORM VA=0x{node.Address+(ulong)i:X}, path={node.Path}+0x{i:x}");matches++;
                if(node.Depth>=2)
                {
                    for(int j=0;j<0x100;j+=12)
                        Console.WriteLine($"  +0x{j:x}: {new Vector3(BitConverter.ToSingle(bytes,j),BitConverter.ToSingle(bytes,j+4),BitConverter.ToSingle(bytes,j+8))}");
                }
            }
            if(node.Depth>=3)continue;
            for(int i=0;i+8<=bytes.Length;i+=8)
            {
                ulong p=BitConverter.ToUInt64(bytes,i);
                if(!ProcessMemory.Valid(p)||(p&7)!=0||p>=memory.Image&&p<memory.Image+(ulong)GameLayout.ImageSize||seen.Contains(p)||pending.Count>4096)continue;
                pending.Enqueue((p,node.Depth+1,node.Path+$" -> +0x{i:x}"));
            }
        }
        Console.WriteLine($"GRAPH: objects={read}, matchingTransforms={matches}, elapsedMs={clock.ElapsedMilliseconds}; no writes");
    }
}
