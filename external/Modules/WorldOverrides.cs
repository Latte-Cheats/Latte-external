using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;

namespace Latte.Modules;

internal sealed class WorldOverrides
{
    readonly Dictionary<ulong,(bool Camera,Action Action)> restore=new();
    ulong model,camera,lighting;
    internal void Apply(ProcessMemory memory,GameFrame frame,ControlSettings settings)
    {
        if(model!=0&&(model!=frame.Model||camera!=frame.Camera))throw new InvalidOperationException("World identity changed before restoration");
        model=frame.Model;camera=frame.Camera;
        ulong foundLighting=memory.Find(frame.Model,"Lighting",true);
        if(lighting!=0&&lighting!=foundLighting)throw new InvalidOperationException("Lighting identity changed before restoration");
        lighting=foundLighting;
        if(lighting==0||memory.Class(lighting)!="Lighting")throw new InvalidOperationException("Lighting service unavailable");
        void Set<T>(ulong address,T value,Func<T,bool> valid)where T:unmanaged
        {
            if(!restore.ContainsKey(address))
            {
                T original=memory.Read<T>(address);
                if(!valid(original))throw new InvalidOperationException("World property failed validation");
                restore[address]=(address==frame.Camera+GameLayout.CameraFov,()=>memory.Write(address,original));
            }
            memory.Write(address,value);
        }
        if(settings.Toggle("world.bright"))
        {
            Set(lighting+GameLayout.Brightness,3f,n=>float.IsFinite(n)&&n is >=0 and <=100);
            Set(lighting+GameLayout.Ambient,Vector3.One,n=>GameState.Finite(n)&&n.X is >=0 and <=1&&n.Y is >=0 and <=1&&n.Z is >=0 and <=1);
        }
        if(settings.Toggle("world.fog"))Set(lighting+GameLayout.FogEnd,1_000_000f,n=>float.IsFinite(n)&&n is >=0 and <=1e9f);
        if(settings.Toggle("world.shadow"))Set(lighting+GameLayout.GlobalShadows,(byte)0,n=>n<=1);
        if(settings.Toggle("world.camera.enabled"))Set(frame.Camera+GameLayout.CameraFov,(float)(settings.Number("world.fov")*Math.PI/180),n=>float.IsFinite(n)&&n is >0 and <3.15f);
    }
    internal void Restore(ProcessMemory memory,GameReader reader,GameFrame frame)
    {
        try
        {
            if(model==0||reader.Model()!=model||memory.Find(model,"Lighting",true)!=lighting)return;
            Exception? failure=null;
            foreach(var entry in restore.Values)
            {
                if(entry.Camera&&memory.Pointer(frame.Workspace+GameLayout.Camera)!=camera)continue;
                try{entry.Action();}catch(Exception e)when(e is Win32Exception or InvalidOperationException){failure=e;}
            }
            if(failure!=null)throw new InvalidOperationException("A world property could not be restored",failure);
        }
        finally{Clear();}
    }
    internal void Clear(){restore.Clear();model=0;camera=0;lighting=0;}
}
