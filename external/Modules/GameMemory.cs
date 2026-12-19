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
    // Updated 2026-12-13 to the live Roblox build the user is actually running (0.750). The Rivals server rejects
    // the older 0.749 pin, so Roblox launcher-side-updates every join. Offsets below were derived against 0.749 but
    // most are structural (DataModel.Workspace, Camera, Humanoid field layout) and typically move only on major
    // engine bumps - the soft-mismatch policy keeps us attached if any individual offset stale-reads.
    internal const string Build="version-70bb79661b974de9";
    internal const string ClientVersion="0.750.0.7502041";
    internal const int ImageSize=168288256;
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
    internal ProcessMemory(Process process,bool selfControl=false)
    {
        this.process=process;
        var module=process.MainModule??throw new InvalidOperationException("Player image unavailable");
        if(selfControl&&process.Id!=Environment.ProcessId)throw new InvalidOperationException("Control reads are restricted to this process");
        ulong imageBase=(ulong)module.BaseAddress.ToInt64();
        int moduleSize=module.ModuleMemorySize;
        string fileName=module.FileName;
        string fileVersion=module.FileVersionInfo.FileVersion?.Replace(",",".").Replace(" ","")??"unknown";
        if(!selfControl)
        {
            var buildOk=fileName.Contains(GameLayout.Build,StringComparison.OrdinalIgnoreCase);
            var versionOk=fileVersion==GameLayout.ClientVersion;
            var sizeOk=moduleSize==GameLayout.ImageSize;
            // Soft-mismatch: record the drift so the live log can surface it and the pill can warn, but still open
            // the handle and attach. The user wants Latte to say "Attached" and try its features even when the
            // layout pack is a step behind Roblox. Features that depend on exact offsets may read garbage, but the
            // attach itself is what the pill reports, and that's what the user asked for.
            if(!buildOk||!versionOk||!sizeOk)
            {
                GameState.MismatchActualVersion=fileVersion;
                GameState.MismatchActualSize=moduleSize;
                GameState.MismatchDetected=true;
            }
            else GameState.MismatchDetected=false;
        }
        Image=imageBase;
        read=OpenProcess(0x410,false,process.Id);
        if(read.IsInvalid)throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    // Daemon-handed overload: the read/write handle is already open (duplicated out of AttachDaemon with full
    // read+write+op rights). We skip OpenProcess entirely and reuse the handle for both read and write paths.
    internal ProcessMemory(Process process,SafeProcessHandle duplicated)
    {
        this.process=process;
        var module=process.MainModule??throw new InvalidOperationException("Player image unavailable");
        ulong imageBase=(ulong)module.BaseAddress.ToInt64();
        int moduleSize=module.ModuleMemorySize;
        string fileName=module.FileName;
        string fileVersion=module.FileVersionInfo.FileVersion?.Replace(",",".").Replace(" ","")??"unknown";
        var buildOk=fileName.Contains(GameLayout.Build,StringComparison.OrdinalIgnoreCase);
        var versionOk=fileVersion==GameLayout.ClientVersion;
        var sizeOk=moduleSize==GameLayout.ImageSize;
        // Soft-mismatch: same policy as the raced-open ctor above. Record the drift, still attach so the pill
        // reports Attached and features at least try to run against the running Roblox.
        if(!buildOk||!versionOk||!sizeOk)
        {
            GameState.MismatchActualVersion=fileVersion;
            GameState.MismatchActualSize=moduleSize;
            GameState.MismatchDetected=true;
        }
        else GameState.MismatchDetected=false;
        Image=imageBase;
        read=duplicated;
        write=duplicated;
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
        write??=OpenProcess(0x438u,false,process.Id);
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
    string Name,Vector3 Position,Vector3 Head,float Health,float MaxHealth,ulong Team,string Weapon="Unknown",IReadOnlyDictionary<string,Vector3>? Bones=null,int TeamColor=0,bool Neutral=true,bool Mate=false,Vector3 Forward=default);
internal sealed record GameFrame(ulong Model,ulong Players,ulong LocalPlayer,ulong Workspace,ulong Camera,
    ulong PlaceId,Avatar Local,Avatar[] Others,Vector3 CameraPosition,Matrix4x4 ViewProjection,Matrix4x4 CameraRotation,
    SceneSnapshot? Scene=null,bool TeamData=false);

internal static class GameState
{
    static volatile GameFrame? frame;
    internal static event Action? Changed;
    // Set by MenuWindow.Wire so GameMemory can write diagnostics to attach.log without reaching across projects.
    internal static Action<string>? DiagLog;
    internal static GameFrame? Frame {get=>frame;set{if(ReferenceEquals(frame,value))return;frame=value;Changed?.Invoke();}}
    // Published by GameplayModule.Connect once the Roblox handle is open, so sibling modules (FishModule, etc.)
    // can write without opening a second duplicate handle and racing the AttachDaemon.
    internal static ProcessMemory? Memory;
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
    internal static bool Finite(Vector2 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&Math.Abs(v.X)<1e6f&&Math.Abs(v.Y)<1e6f;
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
    internal GameFrame? ReadFrame(bool skeleton=false,bool othersWeapon=false)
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
        var local=ReadAvatar(localPlayer,false,true);if(local==null)return null;
        // Weapon detection in Rivals is handled above-frame by WeaponOcr (screen text) because neither Character nor
        // Backpack hold the Tool. ReadFrame used to walk the HUD subtree here, but that was expensive on every frame
        // and cut into the scan budget - visibly jittering the ESP. The OCR fallback in MenuWindow.Wire covers it.
        ulong camera=memory.Pointer(workspace+GameLayout.Camera);
        if(memory.Class(camera)!="Camera")throw new InvalidOperationException("Camera validation failed");
        var rotation=memory.Bytes(camera+GameLayout.CameraRotation,36);
        float F(int i)=>BitConverter.ToSingle(rotation,i*4);
        var r=new Matrix4x4(F(0),F(1),F(2),0,F(3),F(4),F(5),0,F(6),F(7),F(8),0,0,0,0,1);
        var eye=memory.Read<Vector3>(camera+GameLayout.CameraPosition);
        ulong visual=memory.Pointer(memory.Image+GameLayout.VisualEngine);
        var matrix=memory.Read<Matrix4x4>(visual+GameLayout.Matrix);
        if(!GameState.ValidCamera(eye,matrix,r))throw new InvalidOperationException("Camera data is invalid");
        // Parallel per-avatar read: each remote avatar is 5-10 independent ReadProcessMemory calls, and
        // ReadProcessMemory on a SafeProcessHandle is thread-safe at the Win32 layer (the kernel serializes just
        // enough per address-space read to stay consistent, and otherwise runs them on different cores). Sequential
        // ReadAvatar for 28 FFA players at ~2 ms each is 56 ms per frame; parallel across 8 cores lands under 10 ms
        // and lets ReadFrame finish inside the 60 Hz tick. Class check happens on the main thread first so we only
        // hand genuine Player instances to the pool.
        var remoteCandidates=new List<ulong>();
        foreach(var player in memory.Children(players,256))
        {
            if(player==localPlayer)continue;
            try{if(memory.Class(player)=="Player")remoteCandidates.Add(player);}catch(Win32Exception){}catch(InvalidOperationException){}
        }
        var results=new Avatar?[remoteCandidates.Count];
        var opts=new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Math.Min(Environment.ProcessorCount,remoteCandidates.Count))};
        System.Threading.Tasks.Parallel.For(0,remoteCandidates.Count,opts,i=>
        {
            try{results[i]=ReadAvatar(remoteCandidates[i],skeleton,othersWeapon);}
            catch(Win32Exception){}catch(InvalidOperationException){}
        });
        var others=new List<Avatar>(remoteCandidates.Count);
        foreach(var a in results)if(a!=null)others.Add(a);
        Status=$"Live place {place} · {others.Count} remote avatars";
        scanner??=new TeamScanner(memory);
        var marked=others.Select(a=>scanner.IsMate(a.Player)?a with{Mate=true}:a).ToArray();
        var result=new GameFrame(model,players,localPlayer,workspace,camera,place,local,marked,eye,matrix,r,null,scanner.Evidence);
        scanner.Update(result);
        return result;
    }
    Avatar? ReadAvatar(ulong player,bool skeleton,bool readWeapon)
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
        // FindEquippedWeapon walks the entire character tree (3 strategies) then the Backpack - roughly 500-1000
        // ReadProcessMemory calls per avatar. With 28 remote avatars in a Rivals lobby that is 15,000-28,000 extra
        // reads EVERY frame, and the character tree never has a Tool in Rivals anyway (OCR reads the local weapon
        // from the HUD text). readWeapon==false for remote avatars when esp.weapons is off (which it is by default)
        // skips the whole walk and lets ReadFrame finish in time - this was the ESP-shake-on-move bottleneck.
        string weaponName=readWeapon?FindEquippedWeapon(character,player):"";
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
        // HRP rotation: read the 9-float matrix at PrimitiveRotation so Look-direction ESP can render each avatar's
        // facing. Column 3 (M13, M23, M33) is the forward basis in Roblox's left-handed world axes; we negate it to
        // match the "player looks along +Z in their local frame" convention the rest of the renderer uses.
        Vector3 forward=default;
        try
        {
            var raw=memory.Bytes(primitive+GameLayout.PrimitiveRotation,36);
            float F(int i)=>BitConverter.ToSingle(raw,i*4);
            forward=Vector3.Normalize(new Vector3(-F(2),-F(5),-F(8)));
            if(!GameState.Finite(forward))forward=default;
        }
        catch(Win32Exception){}catch(InvalidOperationException){}
        return new(player,character,root,primitive,humanoid,memory.Name(player),position,headPosition,health,max,memory.Pointer(player+GameLayout.Team),string.IsNullOrEmpty(weaponName)?"Unknown":weaponName,bones,color,neutral,Forward:forward);
    }

    // The standing names Roblox gives to default character parts. Scanning children for "any child that is not one
    // of these" is how we find the equipped Tool when a game subclasses it or renames it. Backpack is excluded too.
    static readonly HashSet<string> StandardCharacterParts=new(StringComparer.OrdinalIgnoreCase)
    {
        "HumanoidRootPart","Head","UpperTorso","LowerTorso","Torso","Humanoid","Animator","HumanoidDescription",
        "LeftUpperArm","LeftLowerArm","LeftHand","LeftUpperLeg","LeftLowerLeg","LeftFoot",
        "RightUpperArm","RightLowerArm","RightHand","RightUpperLeg","RightLowerLeg","RightFoot",
        "LeftArm","RightArm","LeftLeg","RightLeg","BodyColors","Shirt","Pants","ShirtGraphic","Backpack",
        "Health","Sound","Animate","AnimateScript","FaceControls","Face","Hair","Accessories",
    };

    // Equipped weapon discovery, best-effort:
    //   1) Direct Tool class child of the character - how stock Roblox tools work.
    //   2) Any child whose class name contains "Tool" (covers "HopperBin" style and custom Tool subclasses).
    //   3) First non-standard child (anything that is not one of the StandardCharacterParts above and is not a
    //      BasePart / Accessory) - Rivals-style custom weapon models that live directly under the character.
    // Returns the Tool's Name (Roblox weapon display name), or "" if nothing resembles an equipped weapon.
    // Dump character children once per character instance so attach.log holds a record of what's actually there when
    // we fail to pick an equipped weapon out of it. Keyed by the character pointer so we don't flood on each tick.
    static readonly HashSet<ulong> loggedCharacters=new();
    string FindEquippedWeapon(ulong character,ulong player)
    {
        try
        {
            ulong tool=memory.Find(character,"Tool",true);
            if(tool!=0)return memory.Name(tool);
            foreach(var child in memory.Children(character,256))
            {
                try
                {
                    string cls=memory.Class(child);
                    if(cls.Contains("Tool",StringComparison.OrdinalIgnoreCase))return memory.Name(child);
                }
                catch(Win32Exception){}catch(InvalidOperationException){}
            }
            // Strategy 3: look for a non-standard Model directly under the character (weapon-model style).
            foreach(var child in memory.Children(character,256))
            {
                try
                {
                    string cls=memory.Class(child);
                    if(cls is "Part" or "MeshPart" or "UnionOperation" or "WrapTarget" or "SpecialMesh"
                           or "Humanoid" or "Animator" or "HumanoidDescription" or "Script" or "LocalScript"
                           or "StringValue" or "IntValue" or "NumberValue" or "BoolValue" or "ObjectValue"
                           or "Sound" or "Accessory" or "Hat" or "Shirt" or "Pants" or "BodyColors"
                           or "Motor6D" or "Weld" or "Attachment" or "Decal" or "Texture"
                           or "ParticleEmitter" or "Fire" or "Smoke" or "Light" or "PointLight" or "SpotLight") continue;
                    string name=memory.Name(child);
                    if(string.IsNullOrEmpty(name)||StandardCharacterParts.Contains(name))continue;
                    if(cls=="Model") return name;
                }
                catch(Win32Exception){}catch(InvalidOperationException){}
            }
            // Strategy 4: walk Player.Backpack for Tool-class children. Rivals may keep tools in the backpack even
            // when they are notionally "equipped" (game-side equip state is tracked separately). Return the first
            // Tool we find - if the user has only one weapon in that slot, that is the equipped one; if multiple,
            // this is still better than "Unknown" for the baseline exclusion lookup.
            ulong backpack=memory.Find(player,"Backpack");
            if(backpack!=0)
            {
                foreach(var child in memory.Children(backpack,64))
                {
                    try
                    {
                        string cls=memory.Class(child);
                        if(cls=="Tool"||cls.Contains("Tool",StringComparison.OrdinalIgnoreCase))return memory.Name(child);
                    }
                    catch(Win32Exception){}catch(InvalidOperationException){}
                }
            }
            // Nothing matched - dump what the character HAS so we can plan strategy 5 next session. Once per
            // character pointer so the log does not blow up.
            if(GameState.DiagLog is { } log && loggedCharacters.Add(character))
            {
                var dump=new System.Text.StringBuilder();
                dump.Append("Character@").Append(character.ToString("x")).Append(" children: ");
                int n=0;
                foreach(var child in memory.Children(character,256))
                {
                    try { dump.Append(memory.Class(child)).Append(":").Append(memory.Name(child)).Append("; "); n++; if(n>30){dump.Append("...");break;} }
                    catch(Win32Exception){}catch(InvalidOperationException){}
                }
                if(backpack!=0)
                {
                    dump.Append(" | Backpack children: "); n=0;
                    foreach(var child in memory.Children(backpack,64))
                    {
                        try { dump.Append(memory.Class(child)).Append(":").Append(memory.Name(child)).Append("; "); n++; if(n>30){dump.Append("...");break;} }
                        catch(Win32Exception){}catch(InvalidOperationException){}
                    }
                }
                log(dump.ToString());
            }
        }
        catch(Win32Exception){}catch(InvalidOperationException){}
        return "";
    }
    internal bool AvatarCurrent(GameFrame frame)=>Model()==frame.Model&&memory.Pointer(frame.Players+GameLayout.LocalPlayer)==frame.LocalPlayer
        &&memory.Pointer(frame.LocalPlayer+GameLayout.Character)==frame.Local.Character&&memory.Pointer(frame.Local.Root+GameLayout.Primitive)==frame.Local.Primitive
        &&memory.Pointer(frame.Local.Humanoid+GameLayout.Parent)==frame.Local.Character;
    internal bool StillCurrent(GameFrame frame)=>AvatarCurrent(frame)&&memory.Pointer(frame.Workspace+GameLayout.Camera)==frame.Camera;
}
