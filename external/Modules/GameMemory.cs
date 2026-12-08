using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Latte.Modules;

// Pinned layout, read against the live client's DataModel on 4 December 2026.
// A client update disables this adapter instead of guessing new addresses.
internal static class GameLayout
{
    internal const string Build="version-a6be0dc9d0dd480e";
    internal const string ClientVersion="0.749.0.7491426";
    internal const int ImageSize=156057600;
    internal const ulong FakeModel=0x8f64f10, RealModel=0x1f8, VisualEngine=0x8a07518;
    internal const ulong Class=0x18, ClassName=8, Name=0x68, Children=0x70, Parent=0x60;
    internal const ulong PlaceId=0x1a0, LocalPlayer=0x118, Character=0x2c0, Team=0x300;
    // [offset 984 = 0x3D8 TeamColor (BrickColor int) and 1013 = 0x3F5 Neutral (bool) | build version-a6be0dc9d0dd480e | reference/memory-layout-a6be0dc9d0dd480e.json Player | NOT verified live in Rivals]
    internal const ulong TeamColor=0x3d8, Neutral=0x3f5;
    internal const ulong Primitive=0x178, Position=0xd4, Velocity=0xe0, Flags=0x1be;
    internal const ulong Camera=0x4a8, CameraPosition=0xe4, CameraRotation=0xc0;
    // Camera.Focus is a separate CFrame at 0xF0. Internal layout matches Camera.CFrame itself: rotation matrix
    // first (36 bytes at 0xF0), position second (12 bytes at 0x114). Verified live via the silent-aim probe v11
    // which found aligned Vector3 at exactly 0x114 that tracks the camera's forward ray at ~12-20 studs distance.
    // A secondary aligned Vector3 appears at 0x1D0 (another camera copy — pre-script buffer or similar).
    internal const ulong FocusRotation=0xf0, FocusPosition=0x114, FocusPositionSecondary=0x1d0;
    // Secondary and tertiary camera CFrame copies discovered in the 2026-12-07 probe. The renderer appears
    // to use the primary at 0xC0/0xE4; the fire logic MAY sample from one of these alternates.
    internal const ulong CameraRotationSecondary=0x17c, CameraPositionSecondary=0x1a0;
    internal const ulong CameraRotationTertiary=0x23c, CameraPositionTertiary=0x260;
    internal const ulong Health=0x184, MaxHealth=0x1a0, WalkSpeed=0x1c8, JumpPower=0x19c;
    // Supplied Humanoid layout; both fields read 16 in the pinned Baseplate session.
    internal const ulong WalkSpeedMirror=0x39c;
    internal const ulong Matrix=0x1b0;
    internal const ulong RenderedModel=0xaf0;
    // Supplied layout, with read-only value probes on the pinned client on 5 December.
    internal const ulong CameraFov=0x128, Brightness=0x100, Ambient=0xb8, FogEnd=0x114, GlobalShadows=0x132;
    // Additional fields from reference/memory-layout-a6be0dc9d0dd480e.json.
    // Target behavior is unverified; consumers validate values and instance identities before use.
    // [offset 236 = 0xEC | build version-a6be0dc9d0dd480e | reference/memory-layout-a6be0dc9d0dd480e.json Primitive.AssemblyAngularVelocity | NOT verified live; sits directly after the live-used Velocity at 0xE0]
    internal const ulong AssemblyAngularVelocity=0xec;
    internal const ulong PrimitiveRotation=0xb0, PrimitiveSize=0x1c4, Transparency=0x118, PartShape=0x1c0;
    internal const ulong CameraType=0x120, ModelPrimaryPart=0x248, AttachmentPosition=0xac;
    internal const ulong WorkspaceGravity=0x9f8;
    internal const ulong EvaluateStateMachine=0x1d1;
    internal const ulong PlatformStand=0x1d5;
    internal const ulong Jump=0x1d4;
    internal const ulong HumanoidState=0x8a8,HumanoidStateId=0x20;
    // Integer microseconds since midnight: the live 14 h baseline was 50,400,000,000.
    internal const ulong ClockTime=0xb0;
    // [offset 188 = 0xBC | build version-a6be0dc9d0dd480e | reference/memory-layout-a6be0dc9d0dd480e.json MouseService.MousePosition | NOT verified live]
    // Treated as a hypothesis: SilentAim refuses to write until MouseCalibration shows the field tracks the physical cursor.
    internal const ulong MouseServicePosition=0xbc;
    internal const string MouseServiceClass="MouseService";
    internal const ulong PromptHold=0x108, PromptKey=0x10c, PromptRange=0x110, PromptEnabled=0x11e, PromptLineOfSight=0x11f;
}

internal sealed class ProcessMemory : IDisposable
{
    readonly Process process;
    readonly SafeProcessHandle read;
    SafeProcessHandle? write;
    internal readonly ulong Image;
    internal int Id=>process.Id;
    internal IntPtr Window {get{process.Refresh();return process.MainWindowHandle;}}
    [DllImport("kernel32.dll",SetLastError=true)]static extern SafeProcessHandle OpenProcess(uint rights,bool inherit,int id);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadProcessMemory(SafeProcessHandle h,IntPtr p,[Out]byte[] b,nuint size,out nuint read);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool WriteProcessMemory(SafeProcessHandle h,IntPtr p,byte[] b,nuint size,out nuint written);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr h,uint access,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool LookupPrivilegeValue(string? host,string name,out long luid);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool AdjustTokenPrivileges(IntPtr token,bool disable,ref TokenPrivileges newState,uint len,IntPtr prev,IntPtr prevLen);
    [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]struct TokenPrivileges{public uint Count;public long Luid;public uint Attributes;}
    static int debugTried;
    static void EnableDebugPrivilege()
    {
        if(Interlocked.Exchange(ref debugTried,1)!=0)return;
        try
        {
            if(!OpenProcessToken(GetCurrentProcess(),0x20|0x8,out var token))return;
            try
            {
                if(!LookupPrivilegeValue(null,"SeDebugPrivilege",out var luid))return;
                var tp=new TokenPrivileges{Count=1,Luid=luid,Attributes=2};
                AdjustTokenPrivileges(token,false,ref tp,0,IntPtr.Zero,IntPtr.Zero);
            }
            finally{CloseHandle(token);}
        }
        catch{}
    }
    internal ProcessMemory(Process process,bool selfControl=false)
    {
        this.process=process;
        EnableDebugPrivilege();
        ProcessModule? module;
        try{module=process.MainModule;}
        catch(Win32Exception w){throw new InvalidOperationException($"Cannot read Roblox image (Win32 {w.NativeErrorCode}: {w.Message}). Run Latte as Administrator.");}
        if(module==null)throw new InvalidOperationException("Player image unavailable");
        if(selfControl&&process.Id!=Environment.ProcessId)throw new InvalidOperationException("Control reads are restricted to this process");
        if(!selfControl)
        {
            var actualVersion=module.FileVersionInfo.FileVersion?.Replace(",",".").Replace(" ","")??"unknown";
            var buildOk=module.FileName.Contains(GameLayout.Build,StringComparison.OrdinalIgnoreCase);
            var versionOk=actualVersion==GameLayout.ClientVersion;
            var sizeOk=module.ModuleMemorySize==GameLayout.ImageSize;
            if(!buildOk||!versionOk||!sizeOk)
            {
                GameState.MismatchActualVersion=actualVersion;
                GameState.MismatchActualSize=module.ModuleMemorySize;
                GameState.MismatchDetected=true;
                var reasons=new List<string>();
                if(!buildOk)reasons.Add($"build hash (expected '{GameLayout.Build}')");
                if(!versionOk)reasons.Add($"file version (got {actualVersion}, expected {GameLayout.ClientVersion})");
                if(!sizeOk)reasons.Add($"image size (got {module.ModuleMemorySize:N0}, expected {GameLayout.ImageSize:N0})");
                throw new InvalidOperationException("Client build mismatch - "+string.Join(" + ",reasons)+" - layout pack needs an update for this Roblox version");
            }
            GameState.MismatchDetected=false;
        }
        Image=(ulong)module.BaseAddress.ToInt64();read=OpenProcess(0x410,false,process.Id);
        if(read.IsInvalid)
        {
            var err=Marshal.GetLastPInvokeError();
            if(err==5)throw new InvalidOperationException("OpenProcess: Access denied. Right-click Latte and Run as Administrator.");
            throw new Win32Exception(err);
        }
    }
    internal static bool Valid(ulong address)=>address>=0x10000&&address<=0x7fffffffffff;
    internal byte[] Bytes(ulong address,int length)
    {
        if(!Valid(address)||length is <1 or >65536||address+(ulong)length>0x800000000000)throw new InvalidOperationException("Invalid memory range");
        var b=new byte[length];
        if(!ReadProcessMemory(read,(IntPtr)address,b,(nuint)length,out var count)||count!=(nuint)length)throw new Win32Exception(Marshal.GetLastPInvokeError());
        return b;
    }
    internal T Read<T>(ulong address)where T:unmanaged=>MemoryMarshal.Read<T>(Bytes(address,Marshal.SizeOf<T>()));
    internal ulong Pointer(ulong address)=>Read<ulong>(address);
    internal void Write<T>(ulong address,T value)where T:unmanaged
    {
        if(!Valid(address)||address+(ulong)Marshal.SizeOf<T>()>0x800000000000)throw new InvalidOperationException("Invalid write range");
        write??=OpenProcess(0x438,false,process.Id);
        if(write.IsInvalid)throw new Win32Exception(Marshal.GetLastPInvokeError());
        var bytes=new byte[Marshal.SizeOf<T>()];MemoryMarshal.Write(bytes, in value);
        if(!WriteProcessMemory(write,(IntPtr)address,bytes,(nuint)bytes.Length,out var count)||count!=(nuint)bytes.Length)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    internal string String(ulong address)
    {
        var b=Bytes(address,32);ulong length=BitConverter.ToUInt64(b,16),capacity=BitConverter.ToUInt64(b,24);
        if(length>128||capacity<length||capacity>4096)throw new InvalidOperationException("Invalid string metadata");
        if(length==0)return "";
        string text=Encoding.UTF8.GetString(capacity>15?Bytes(BitConverter.ToUInt64(b),checked((int)length)):b.AsSpan(0,(int)length));
        if(text.Any(char.IsControl))throw new InvalidOperationException("Invalid instance name");
        return text;
    }
    internal string Name(ulong instance)=>String(Pointer(instance+GameLayout.Name));
    internal string Class(ulong instance)=>String(Pointer(Pointer(instance+GameLayout.Class)+GameLayout.ClassName));
    internal ulong[] Children(ulong instance,int limit=2048)
    {
        ulong vector=Pointer(instance+GameLayout.Children);
        if(vector==0)return Array.Empty<ulong>();
        ulong begin=Pointer(vector),end=Pointer(vector+8);
        if(begin==0&&end==0)return Array.Empty<ulong>();
        if(end<begin||(end-begin)%16!=0||(end-begin)/16>(ulong)limit)throw new InvalidOperationException("Invalid instance children");
        if(end==begin)return Array.Empty<ulong>();
        var b=Bytes(begin,checked((int)(end-begin)));var result=new ulong[b.Length/16];
        for(int i=0;i<result.Length;i++)result[i]=BitConverter.ToUInt64(b,i*16);
        return result;
    }
    internal ulong Find(ulong instance,string value,bool byClass=false)
    {
        foreach(var child in Children(instance))
            if((byClass?Class(child):Name(child))==value)return child;
        return 0;
    }
    public void Dispose(){write?.Dispose();read.Dispose();process.Dispose();}
}

[StructLayout(LayoutKind.Sequential)]
internal struct PrimitiveMotion
{
    internal Vector3 Position,Velocity;
}

internal sealed record Avatar(ulong Player,ulong Character,ulong Root,ulong Primitive,ulong Humanoid,
    string Name,Vector3 Position,Vector3 Head,float Health,float MaxHealth,ulong Team,string Weapon="Unknown",IReadOnlyDictionary<string,Vector3>? Bones=null,int TeamColor=0,bool Neutral=true,bool Mate=false);
internal sealed record GameFrame(ulong Model,ulong Players,ulong LocalPlayer,ulong Workspace,ulong Camera,
    ulong PlaceId,Avatar Local,Avatar[] Others,Vector3 CameraPosition,Matrix4x4 ViewProjection,Matrix4x4 CameraRotation,
    SceneSnapshot? Scene=null,bool TeamData=false);

internal static class GameState
{
    static volatile GameFrame? frame;
    internal static event Action? Changed;
    internal static GameFrame? Frame {get=>frame;set{if(ReferenceEquals(frame,value))return;frame=value;Changed?.Invoke();}}
    internal static string Status="Waiting for an experience";
    internal static volatile bool Attached;
    internal static volatile bool ProcessPresent;
    internal static string? MismatchActualVersion;
    internal static long MismatchActualSize;
    internal static bool MismatchDetected;
    internal static volatile LiveFeatures Live=LiveFeatures.None;
    static volatile bool paused;
    internal static bool Paused {get=>paused;set{if(paused==value)return;paused=value;Changed?.Invoke();}}
    internal static bool Project(Vector3 p,Matrix4x4 matrix,double width,double height,out Vector2 screen)
    {
        // Roblox's stored matrix is row-major; explicit multiply avoids transpose ambiguity.
        float x=p.X*matrix.M11+p.Y*matrix.M12+p.Z*matrix.M13+matrix.M14;
        float y=p.X*matrix.M21+p.Y*matrix.M22+p.Z*matrix.M23+matrix.M24;
        float w=p.X*matrix.M41+p.Y*matrix.M42+p.Z*matrix.M43+matrix.M44;
        screen=default;
        if(!float.IsFinite(w)||w<.01f)return false;
        screen=new((float)((x/w+1)*width/2),(float)((1-y/w)*height/2));
        return float.IsFinite(screen.X)&&float.IsFinite(screen.Y)&&Math.Abs(screen.X)<width*4&&Math.Abs(screen.Y)<height*4;
    }
    internal static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z)&&v.LengthSquared()<1e14f;
    internal static bool ValidCamera(Vector3 eye,Matrix4x4 view,Matrix4x4 rotation)
    {
        bool FiniteMatrix(Matrix4x4 m)=>float.IsFinite(m.M11)&&float.IsFinite(m.M12)&&float.IsFinite(m.M13)&&float.IsFinite(m.M14)
            &&float.IsFinite(m.M21)&&float.IsFinite(m.M22)&&float.IsFinite(m.M23)&&float.IsFinite(m.M24)
            &&float.IsFinite(m.M31)&&float.IsFinite(m.M32)&&float.IsFinite(m.M33)&&float.IsFinite(m.M34)
            &&float.IsFinite(m.M41)&&float.IsFinite(m.M42)&&float.IsFinite(m.M43)&&float.IsFinite(m.M44);
        return Finite(eye)&&FiniteMatrix(view)&&FiniteMatrix(rotation)&&Matrix4x4.Invert(view,out _)&&ValidRotation(rotation);
    }
    internal static bool ValidRotation(Matrix4x4 rotation)
    {
        var x=new Vector3(rotation.M11,rotation.M21,rotation.M31);
        var y=new Vector3(rotation.M12,rotation.M22,rotation.M32);
        var z=new Vector3(rotation.M13,rotation.M23,rotation.M33);
        return Finite(x)&&Finite(y)&&Finite(z)&&Math.Abs(x.LengthSquared()-1)<.05f&&Math.Abs(y.LengthSquared()-1)<.05f&&Math.Abs(z.LengthSquared()-1)<.05f
            &&Math.Abs(Vector3.Dot(x,y))<.05f&&Math.Abs(Vector3.Dot(x,z))<.05f&&Math.Abs(Vector3.Dot(y,z))<.05f
            &&Math.Abs(Vector3.Dot(Vector3.Cross(x,y),z)-1)<.05f;
    }
}

internal sealed class GameReader
{
    readonly ProcessMemory memory;
    internal string Status {get;private set;}="Waiting for game data";
    TeamScanner? scanner;
    internal GameReader(ProcessMemory memory)=>this.memory=memory;
    internal ulong Model()
    {
        // The global fake model can remain LuaApp while the renderer has joined Ugc.
        try
        {
            var visual=memory.Pointer(memory.Image+GameLayout.VisualEngine);
            var rendered=memory.Pointer(memory.Pointer(visual+GameLayout.RenderedModel)+GameLayout.RealModel);
            if(ProcessMemory.Valid(rendered)&&memory.Class(rendered)=="DataModel"&&memory.Read<ulong>(rendered+GameLayout.PlaceId)>0)return rendered;
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
        var fallback=memory.Pointer(memory.Image+GameLayout.FakeModel);
        return ProcessMemory.Valid(fallback)?memory.Pointer(fallback+GameLayout.RealModel):0;
    }
    internal GameFrame? ReadFrame(bool skeleton=false)
    {
        ulong model=Model();
        if(!ProcessMemory.Valid(model)){Status="Waiting for an initialized DataModel";return null;}
        if(memory.Class(model)!="DataModel")throw new InvalidOperationException("DataModel validation failed");
        ulong place=memory.Read<ulong>(model+GameLayout.PlaceId);
        if(place==0){Status="Home/app context · no active experience";return null;}
        ulong players=memory.Find(model,"Players",true),workspace=memory.Find(model,"Workspace",true);
        if(players==0||workspace==0){Status="Waiting for Players and Workspace services";return null;}
        ulong localPlayer=memory.Pointer(players+GameLayout.LocalPlayer);
        if(!ProcessMemory.Valid(localPlayer)||memory.Class(localPlayer)!="Player"){Status="Waiting for local player";return null;}
        var local=ReadAvatar(localPlayer,false);if(local==null)return null;
        ulong camera=memory.Pointer(workspace+GameLayout.Camera);
        if(memory.Class(camera)!="Camera")throw new InvalidOperationException("Camera validation failed");
        var rotation=memory.Bytes(camera+GameLayout.CameraRotation,36);
        float F(int i)=>BitConverter.ToSingle(rotation,i*4);
        var r=new Matrix4x4(F(0),F(1),F(2),0,F(3),F(4),F(5),0,F(6),F(7),F(8),0,0,0,0,1);
        var eye=memory.Read<Vector3>(camera+GameLayout.CameraPosition);
        ulong visual=memory.Pointer(memory.Image+GameLayout.VisualEngine);
        var matrix=memory.Read<Matrix4x4>(visual+GameLayout.Matrix);
        if(!GameState.ValidCamera(eye,matrix,r))throw new InvalidOperationException("Camera data is invalid");
        var others=new List<Avatar>();
        foreach(var player in memory.Children(players,256))
        {
            if(player==localPlayer||memory.Class(player)!="Player")continue;
            try{var avatar=ReadAvatar(player,skeleton);if(avatar!=null)others.Add(avatar);}catch(Win32Exception){}catch(InvalidOperationException){}
        }
        Status=$"Live place {place} · {others.Count} remote avatars";
        scanner??=new TeamScanner(memory);
        var marked=others.Select(a=>scanner.IsMate(a.Player)?a with{Mate=true}:a).ToArray();
        var result=new GameFrame(model,players,localPlayer,workspace,camera,place,local,marked,eye,matrix,r,null,scanner.Evidence);
        scanner.Update(result);
        return result;
    }
    Avatar? ReadAvatar(ulong player,bool skeleton)
    {
        ulong character=memory.Pointer(player+GameLayout.Character);
        if(!ProcessMemory.Valid(character)||memory.Class(character)!="Model"){Status="Waiting for spawned character";return null;}
        ulong root=memory.Find(character,"HumanoidRootPart"),head=memory.Find(character,"Head"),humanoid=memory.Find(character,"Humanoid",true);
        if(root==0||humanoid==0){Status="Waiting for Humanoid and root part";return null;}
        ulong primitive=memory.Pointer(root+GameLayout.Primitive);
        var position=memory.Read<Vector3>(primitive+GameLayout.Position);
        var headPosition=head==0?position+new Vector3(0,2.5f,0):memory.Read<Vector3>(memory.Pointer(head+GameLayout.Primitive)+GameLayout.Position);
        if(!GameState.Finite(position)||!GameState.Finite(headPosition)){Status="Avatar position validation failed";return null;}
        float health=memory.Read<float>(humanoid+GameLayout.Health),max=memory.Read<float>(humanoid+GameLayout.MaxHealth);
        if(!float.IsFinite(health)||!float.IsFinite(max)||max<=0||max>1e7||health<0||health>max*2){Status="Avatar health layout validation failed";return null;}
        ulong tool=memory.Find(character,"Tool",true);
        Dictionary<string,Vector3>? bones=null;
        if(skeleton)
        {
            bones=new(StringComparer.Ordinal);
            foreach(var part in memory.Children(character,256))
            {
                string type=memory.Class(part);if(type is not ("Part" or "MeshPart" or "UnionOperation"))continue;
                var value=memory.Read<Vector3>(memory.Pointer(part+GameLayout.Primitive)+GameLayout.Position);
                if(GameState.Finite(value))bones[memory.Name(part)]=value;
            }
        }
        int color=0;bool neutral=true;
        try
        {
            color=memory.Read<int>(player+GameLayout.TeamColor);if(color<1||color>1032)color=0;
            neutral=memory.Read<byte>(player+GameLayout.Neutral)!=0;
        }
        catch(Win32Exception){color=0;neutral=true;}
        return new(player,character,root,primitive,humanoid,memory.Name(player),position,headPosition,health,max,memory.Pointer(player+GameLayout.Team),tool==0?"Unknown":memory.Name(tool),bones,color,neutral);
    }
    internal bool AvatarCurrent(GameFrame frame)=>Model()==frame.Model&&memory.Pointer(frame.Players+GameLayout.LocalPlayer)==frame.LocalPlayer
        &&memory.Pointer(frame.LocalPlayer+GameLayout.Character)==frame.Local.Character&&memory.Pointer(frame.Local.Root+GameLayout.Primitive)==frame.Local.Primitive
        &&memory.Pointer(frame.Local.Humanoid+GameLayout.Parent)==frame.Local.Character;
    internal bool StillCurrent(GameFrame frame)=>AvatarCurrent(frame)&&memory.Pointer(frame.Workspace+GameLayout.Camera)==frame.Camera;
}
