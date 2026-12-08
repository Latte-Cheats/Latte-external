using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace Latte.Modules;

// IPC bridge between Latte.exe and the injected LatteCore.dll. Latte.exe is the pipe SERVER (created before
// injection so the DLL can connect to it), the DLL is the client. One pipe handles both directions with message
// framing by struct type.
//
// Phase 1: just the pipe mechanics + control-send / telemetry-recv. The actual target data (camera position,
// target world position) is fed in by GameplayModule in Phase 3.
internal sealed class CoreBridge : IDisposable
{
    const string PipeName="latte-core-v1";

    [StructLayout(LayoutKind.Sequential,Pack=1)]
    internal struct ControlPacket
    {
        public uint Version;
        public uint Flags;           // bit 0 = silent aim enabled, bit 1 = magic bullet enabled
        public float TargetX,TargetY,TargetZ;
        public float CameraX,CameraY,CameraZ;
        public ulong Sequence;
    }

    [StructLayout(LayoutKind.Sequential,Pack=1)]
    internal struct TelemetryPacket
    {
        public uint Version;
        public uint HookState;       // 0=uninit, 1=scanning, 2=hooked, 3=failed
        public ulong RaycastCount;
        public ulong RedirectCount;
        public ulong Sequence;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=128)] public byte[] LastError;
    }

    NamedPipeServerStream? pipe;
    Thread? reader;
    volatile bool shouldStop;
    ulong sequence;
    readonly object telemetryLock=new();
    TelemetryPacket latestTelemetry;
    public TelemetryPacket LastTelemetry {get{lock(telemetryLock)return latestTelemetry;}}
    public bool Connected=>pipe?.IsConnected==true;

    public void Start()
    {
        if(pipe!=null)return;
        pipe=new NamedPipeServerStream(PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Message,PipeOptions.Asynchronous);
        reader=new Thread(ReaderLoop){IsBackground=true,Name="LatteCore IPC reader"};
        reader.Start();
    }

    public void Dispose()
    {
        shouldStop=true;
        try{pipe?.Dispose();}catch{}
        pipe=null;
        try{reader?.Join(200);}catch{}
    }

    void ReaderLoop()
    {
        try
        {
            pipe!.WaitForConnection();
            int telemetrySize=Marshal.SizeOf<TelemetryPacket>();
            byte[] buffer=new byte[telemetrySize];
            while(!shouldStop&&pipe.IsConnected)
            {
                int got=pipe.Read(buffer,0,telemetrySize);
                if(got<telemetrySize)continue;
                var handle=GCHandle.Alloc(buffer,GCHandleType.Pinned);
                try
                {
                    var t=Marshal.PtrToStructure<TelemetryPacket>(handle.AddrOfPinnedObject());
                    if(t.Version==1){lock(telemetryLock)latestTelemetry=t;}
                }
                finally{handle.Free();}
            }
        }
        catch(IOException){}
        catch(ObjectDisposedException){}
    }

    public bool Send(bool silentAim,bool magicBullet,System.Numerics.Vector3 target,System.Numerics.Vector3 camera)
    {
        if(pipe==null||!pipe.IsConnected)return false;
        var packet=new ControlPacket
        {
            Version=1,
            Flags=(uint)((silentAim?1:0)|(magicBullet?2:0)),
            TargetX=target.X,TargetY=target.Y,TargetZ=target.Z,
            CameraX=camera.X,CameraY=camera.Y,CameraZ=camera.Z,
            Sequence=Interlocked.Increment(ref sequence)
        };
        int size=Marshal.SizeOf<ControlPacket>();
        byte[] buf=new byte[size];
        var handle=GCHandle.Alloc(buf,GCHandleType.Pinned);
        try
        {
            Marshal.StructureToPtr(packet,handle.AddrOfPinnedObject(),false);
            pipe.Write(buf,0,size);
            return true;
        }
        catch(IOException){return false;}
        catch(ObjectDisposedException){return false;}
        finally{handle.Free();}
    }
}
