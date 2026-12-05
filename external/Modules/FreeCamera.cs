using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Latte.Modules;

internal sealed class CameraPath
{
    internal Vector3 Position {get;private set;}
    internal Rotation9 Rotation {get;private set;}
    double yaw,pitch;
    internal CameraPath(Vector3 position,Matrix4x4 rotation)
    {
        if(!GameState.Finite(position)||!GameState.ValidRotation(rotation))throw new ArgumentException("Invalid free-camera pose");
        Position=position;
        var forward=-new Vector3(rotation.M13,rotation.M23,rotation.M33);
        yaw=Math.Atan2(-forward.X,-forward.Z);pitch=Math.Asin(Math.Clamp(forward.Y,-1,1));
        Rotation=Rotation9.LookAt(position,position+forward);
    }
    internal void Step(float forward,float side,float vertical,Vector2 look,float speed,float dt)
    {
        if(!float.IsFinite(dt)||dt is <0 or >.1f||!float.IsFinite(speed)||speed is <0 or >300
            ||!float.IsFinite(look.X)||!float.IsFinite(look.Y)||!float.IsFinite(forward)||!float.IsFinite(side)||!float.IsFinite(vertical))throw new ArgumentException("Invalid free-camera input");
        yaw=Math.IEEERemainder(yaw-look.X*.002,Math.PI*2);pitch=Math.Clamp(pitch-look.Y*.002,-1.55,1.55);
        var facing=new Vector3((float)(-Math.Sin(yaw)*Math.Cos(pitch)),(float)Math.Sin(pitch),(float)(-Math.Cos(yaw)*Math.Cos(pitch)));
        var right=Vector3.Normalize(Vector3.Cross(facing,Vector3.UnitY));
        var movement=facing*Math.Clamp(forward,-1,1)+right*Math.Clamp(side,-1,1)+Vector3.UnitY*Math.Clamp(vertical,-1,1);
        if(movement.LengthSquared()>1)movement=Vector3.Normalize(movement);
        Position+=movement*speed*dt;Rotation=Rotation9.LookAt(Position,Position+facing);
        if(!GameState.Finite(Position))throw new InvalidOperationException("Free camera exceeded supported coordinates");
    }
}
internal sealed class FreeCamera
{
    [StructLayout(LayoutKind.Sequential)]struct StoredPose{internal Rotation9 Rotation;internal Vector3 Position;}
    CameraPath? path;
    ulong model,workspace,camera;
    int originalType;
    Vector3 originalPosition;
    Rotation9 originalRotation;
    internal bool Active=>path!=null;
    internal void Start(ProcessMemory memory,GameReader reader,GameFrame frame)
    {
        if(Active)return;
        if(!reader.StillCurrent(frame))throw new InvalidOperationException("Camera changed before activation");
        originalType=memory.Read<int>(frame.Camera+GameLayout.CameraType);
        if(originalType is <0 or >7)throw new InvalidOperationException("Camera type failed validation");
        var pose=memory.Read<StoredPose>(frame.Camera+GameLayout.CameraRotation);
        originalPosition=pose.Position;originalRotation=pose.Rotation;
        var next=new CameraPath(originalPosition,originalRotation.Matrix());
        model=frame.Model;workspace=frame.Workspace;camera=frame.Camera;path=next;
        memory.Write(camera+GameLayout.CameraType,6); // Documented Enum.CameraType.Scriptable.
    }
    internal void Step(ProcessMemory memory,GameReader reader,GameFrame frame,float forward,float side,float vertical,Vector2 look,float speed,float dt)
    {
        if(path==null)return;
        if(model!=frame.Model||camera!=frame.Camera||!reader.StillCurrent(frame))throw new InvalidOperationException("Active free-camera identity changed");
        path.Step(forward,side,vertical,look,speed,dt);
        memory.Write(camera+GameLayout.CameraType,6);
        memory.Write(camera+GameLayout.CameraRotation,path.Rotation);
        memory.Write(camera+GameLayout.CameraPosition,path.Position);
    }
    internal void Stop(ProcessMemory memory,GameReader reader)
    {
        if(path==null)return;
        try
        {
            if(reader.Model()==model&&memory.Pointer(workspace+GameLayout.Camera)==camera&&memory.Class(camera)=="Camera")
            {
                // Restore the mode even if restoring a transform fails.
                try{memory.Write(camera+GameLayout.CameraRotation,originalRotation);memory.Write(camera+GameLayout.CameraPosition,originalPosition);}
                finally{memory.Write(camera+GameLayout.CameraType,originalType);}
            }
        }
        finally{path=null;model=workspace=camera=0;}
    }
}
