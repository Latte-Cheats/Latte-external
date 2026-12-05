using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Threading;

namespace Latte.Modules;

internal sealed class SceneReader
{
    readonly ProcessMemory memory;
    internal SceneReader(ProcessMemory memory)=>this.memory=memory;
    internal static bool IsPart(string type)=>type is "Part" or "MeshPart" or "UnionOperation" or "WedgePart" or "CornerWedgePart" or "TrussPart" or "SpawnLocation" or "Seat" or "VehicleSeat";
    internal SceneSnapshot Read(GameFrame frame,double captured,CancellationToken cancellation)
    {
        var parts=new List<ScenePart>();var items=new List<SceneItem>();var prompts=new List<ScenePrompt>();
        var errors=new List<string>();
        var pending=new Stack<ulong>();var seen=new HashSet<ulong>();var excluded=new HashSet<ulong>{frame.Local.Character,frame.Camera};
        foreach(var avatar in frame.Others)excluded.Add(avatar.Character);
        bool complete=true,terrain=false;var elapsed=Stopwatch.StartNew();pending.Push(frame.Workspace);
        while(pending.Count>0)
        {
            cancellation.ThrowIfCancellationRequested();
            if(seen.Count>=16384||parts.Count>=8192||elapsed.ElapsedMilliseconds>250){complete=false;errors.Add("scan budget exceeded");break;}
            ulong instance=pending.Pop();if(excluded.Contains(instance)||!seen.Add(instance))continue;
            string type="Unknown";
            try
            {
                type=memory.Class(instance);
                if(type=="Terrain"){terrain=true;continue;}
                if(IsPart(type))parts.Add(ReadPart(instance,type));
                if(type=="Tool")
                {
                    ulong handle=memory.Find(instance,"Handle");
                    if(handle!=0&&IsPart(memory.Class(handle)))
                    {
                        ulong primitive=memory.Pointer(handle+GameLayout.Primitive);
                        var position=memory.Read<Vector3>(primitive+GameLayout.Position);
                        if(GameState.Finite(position))items.Add(new(instance,handle,primitive,memory.Name(instance),position));
                    }
                }
                if(type=="ProximityPrompt"&&ReadPrompt(instance) is {} prompt)prompts.Add(prompt);
                foreach(ulong child in memory.Children(instance,4096))if(ProcessMemory.Valid(child))pending.Push(child);
            }
            catch(Exception e)when(e is Win32Exception or InvalidOperationException){complete=false;if(errors.Count<3)errors.Add(type+": "+e.Message);}
        }
        return new(frame.Model,frame.Workspace,captured,complete,terrain,parts.ToArray(),items.ToArray(),prompts.ToArray(),string.Join("; ",errors));
    }
    internal ScenePart CurrentPart(ulong part)
    {
        string type=memory.Class(part);
        if(!IsPart(type))throw new InvalidOperationException("Instance is no longer a supported part");
        return ReadPart(part,type);
    }
    ScenePart ReadPart(ulong part,string type)
    {
        ulong primitive=memory.Pointer(part+GameLayout.Primitive);
        // Read the transform, velocity, flags, and size in one bounded primitive snapshot.
        var raw=memory.Bytes(primitive+GameLayout.PrimitiveRotation,checked((int)(GameLayout.PrimitiveSize+12-GameLayout.PrimitiveRotation)));
        float F(ulong field,int component=0)=>BitConverter.ToSingle(raw,checked((int)(field-GameLayout.PrimitiveRotation))+component*4);
        var rotation=new Matrix4x4(F(GameLayout.PrimitiveRotation),F(GameLayout.PrimitiveRotation,1),F(GameLayout.PrimitiveRotation,2),0,
            F(GameLayout.PrimitiveRotation,3),F(GameLayout.PrimitiveRotation,4),F(GameLayout.PrimitiveRotation,5),0,
            F(GameLayout.PrimitiveRotation,6),F(GameLayout.PrimitiveRotation,7),F(GameLayout.PrimitiveRotation,8),0,0,0,0,1);
        var position=new Vector3(F(GameLayout.Position),F(GameLayout.Position,1),F(GameLayout.Position,2));
        var size=new Vector3(F(GameLayout.PrimitiveSize),F(GameLayout.PrimitiveSize,1),F(GameLayout.PrimitiveSize,2));
        bool box=type=="Part"&&memory.Read<int>(part+GameLayout.PartShape)==1;
        var result=new ScenePart(part,primitive,position,size,rotation,(raw[GameLayout.Flags-GameLayout.PrimitiveRotation]&8)!=0,
            memory.Read<float>(part+GameLayout.Transparency),box);
        if(!SceneGeometry.ValidPart(result))throw new InvalidOperationException("Scene primitive validation failed");
        return result;
    }
    ScenePrompt? ReadPrompt(ulong instance)
    {
        byte enabled=memory.Read<byte>(instance+GameLayout.PromptEnabled),los=memory.Read<byte>(instance+GameLayout.PromptLineOfSight);
        float range=memory.Read<float>(instance+GameLayout.PromptRange),hold=memory.Read<float>(instance+GameLayout.PromptHold);
        int key=memory.Read<int>(instance+GameLayout.PromptKey);
        if(enabled>1||los>1||!float.IsFinite(range)||range is <0 or >1000||!float.IsFinite(hold)||hold is <0 or >60)
            throw new InvalidOperationException("Prompt layout validation failed");
        if(enabled==0)return null;
        ulong parent=memory.Pointer(instance+GameLayout.Parent);var offset=Vector3.Zero;
        string type=memory.Class(parent);
        if(type=="Attachment")
        {offset=memory.Read<Vector3>(parent+GameLayout.AttachmentPosition);parent=memory.Pointer(parent+GameLayout.Parent);type=memory.Class(parent);}
        if(type=="Model"){parent=memory.Pointer(parent+GameLayout.ModelPrimaryPart);if(!ProcessMemory.Valid(parent))return null;type=memory.Class(parent);}
        if(!IsPart(type))return null;
        var part=ReadPart(parent,type);
        var worldOffset=new Vector3(part.Rotation.M11*offset.X+part.Rotation.M12*offset.Y+part.Rotation.M13*offset.Z,
            part.Rotation.M21*offset.X+part.Rotation.M22*offset.Y+part.Rotation.M23*offset.Z,
            part.Rotation.M31*offset.X+part.Rotation.M32*offset.Y+part.Rotation.M33*offset.Z);
        var position=part.Position+worldOffset;
        return GameState.Finite(position)?new(instance,position,range,hold,key,los!=0,parent):null;
    }
}
