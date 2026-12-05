using Latte.Modules;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

internal static class SceneChecks
{
    static void Check(bool result,string label){if(!result)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    internal static void Run(GameFrame frame)
    {
        var edges=new InputEdgeState();edges.Down(70);edges.Up(70);edges.BeginFrame();Check(edges.Pressed(70),"brief key pulse survives until the next gameplay update");
        edges.BeginFrame();Check(!edges.Pressed(70),"key edge is not replayed on a second frame");
        edges.Down(70);edges.BeginFrame();edges.Down(70);edges.BeginFrame();Check(!edges.Pressed(70),"keyboard autorepeat does not retrigger a toggle");edges.Reset();
        var wall=new ScenePart(10,11,new Vector3(0,0,-10),new Vector3(4,4,2),Matrix4x4.Identity,true,0,true);
        var scene=new SceneSnapshot(frame.Model,frame.Workspace,10,true,false,new[]{wall},Array.Empty<SceneItem>(),Array.Empty<ScenePrompt>());
        Check(SceneGeometry.Box(wall,Vector3.Zero,-Vector3.UnitZ,100,out var front)&&Math.Abs(front.Distance-9)<.001f&&front.Normal==Vector3.UnitZ,"ray hits the near face of an oriented part box");
        Check(!SceneGeometry.Box(wall,new Vector3(3,0,0),-Vector3.UnitZ,100,out _),"parallel ray outside a slab misses the box");
        Check(SceneGeometry.Box(wall,wall.Position,Vector3.UnitX,100,out var inside)&&Math.Abs(inside.Distance-2)<.001f&&inside.Normal==Vector3.UnitX,"ray beginning inside a box exits at its real face");
        var rotated=wall with{Size=new Vector3(8,2,1),Rotation=Matrix4x4.CreateRotationY(MathF.PI/2)};
        Check(SceneGeometry.Box(rotated,Vector3.Zero,-Vector3.UnitZ,100,out var rotatedHit)&&Math.Abs(rotatedHit.Distance-6)<.001f,"box cast respects rotation instead of using a world AABB");
        Check(!SceneGeometry.Visible(scene,Vector3.Zero,new Vector3(0,0,-20))&&SceneGeometry.Visible(scene,Vector3.Zero,new Vector3(10,0,-20)),"visibility distinguishes blocked and clear part-bound segments");
        Check(!SceneGeometry.Visible(scene with{Complete=false},Vector3.Zero,new Vector3(10,0,-20)),"incomplete scene cannot establish visibility");
        Check(SceneGeometry.Visible(scene,Vector3.Zero,wall.Position,wall.Instance),"prompt host is excluded from its own line-of-sight test");
        Check(scene.Fresh(frame,10.34)&&!scene.Fresh(frame,10.36)&&!scene.Fresh(frame with{Model=999},10.1),"scene snapshots reject stale data and a different world");
        var floor=wall with{Position=new Vector3(0,-2,-10),Size=new Vector3(30,2,30)};
        var ground=scene with{Parts=new[]{floor}};
        Check(SceneGeometry.Box(floor,new Vector3(0,10,-10),-Vector3.UnitY,100,out var groundHit)&&SceneGeometry.Landing(ground,groundHit,new Vector3(2,6,2),out var landing)&&Math.Abs(landing.Y-2.15f)<.001f,"surface landing includes avatar height and ground clearance");
        Check(!SceneGeometry.Landing(ground,groundHit with{Part=floor with{ExactBox=false}},new Vector3(2,6,2),out _),"mesh bounding boxes cannot masquerade as verified physical landing surfaces");
        Check(!SceneGeometry.Landing(ground with{Parts=new[]{floor,wall with{Instance=20,Position=new Vector3(0,2,-10),Size=new Vector3(4,6,4)}}},groundHit,new Vector3(2,6,2),out _),"blocked landing volume is rejected");
        Check(SceneGeometry.Ray(frame.ViewProjection,400,300,800,600,out _,out var ray)&&Vector3.Dot(ray,-Vector3.UnitZ)>.999f,"screen ray follows forward depth in a perspective camera");
        var reverse=new Matrix4x4(1,0,0,0,0,1,0,0,0,0,0,.1f,0,0,-1,0);
        Check(SceneGeometry.Ray(reverse,400,300,800,600,out _,out ray)&&Vector3.Dot(ray,-Vector3.UnitZ)>.999f,"screen ray supports reverse infinite-Z projection");
        var path=new CameraPath(Vector3.Zero,Matrix4x4.Identity);path.Step(1,0,0,Vector2.Zero,10,.1f);
        Check(Vector3.Distance(path.Position,new Vector3(0,0,-1))<.001f,"free-camera path uses Roblox camera forward");
        path.Step(1,1,1,new Vector2(100,0),10,.1f);
        Check(Math.Abs(Vector3.Distance(path.Position,new Vector3(0,0,-1))-1)<.001f&&path.Rotation.M13<0,"free-camera diagonal speed is bounded and mouse look turns right");
        var packet=new byte[48];BitConverter.GetBytes(-12).CopyTo(packet,36);BitConverter.GetBytes(8).CopyTo(packet,40);
        Check(RawMouse.TryDelta(packet,24,out var movement)&&movement==new Vector2(-12,8),"raw mouse parses signed x64 relative deltas");
        packet[24]=1;Check(!RawMouse.TryDelta(packet,24,out _),"absolute pointing devices are not interpreted as relative movement");
        Check(!RawMouse.TryDelta(new byte[8],24,out _),"truncated raw input is rejected");
        UtilityChecks(frame,scene);
        SamplerChecks(frame,scene);
        ReaderChecks(frame);
    }
    static void UtilityChecks(GameFrame frame,SceneSnapshot scene)
    {
        var input=new InputProbe();var utility=new UtilityActions(input);
        var prompt=new ScenePrompt(100,Vector3.Zero,10,.2f,101,false);
        var controls=new ControlSettings(new Dictionary<string,string>{{"misc.interact","True"},{"misc.afk","True"}});
        frame=frame with{Scene=scene with{Parts=Array.Empty<ScenePart>(),Prompts=new[]{prompt}}};
        utility.Tick(frame,controls,0,0,_=>false);
        Check(input.Events.SequenceEqual(new[]{"69 down"}),"interaction presses the prompt's documented keyboard key");
        utility.Tick(frame,controls,.1,0,_=>false);Check(input.Events.Count==1,"hold-duration prompt remains held until its deadline");
        utility.Tick(frame,controls,.21,0,_=>false);Check(input.Events.Last()=="69 up","interaction releases at the hold deadline");
        utility.Tick(frame,controls,.22,60000,_=>false);utility.Tick(frame,controls,.23,60000,_=>false);
        Check(input.Events.Count(e=>e=="nudge")==1,"idle input is rate-limited and starts only after the idle threshold");
        utility.Tick(frame,controls,1,0,_=>false);utility.Reset();
        Check(input.Events.Last()=="69 up","interaction cleanup releases its owned key");
        int count=input.Events.Count;utility.Tick(frame,controls,2,0,_=>true);
        Check(input.Events.Count==count,"interaction does not take ownership of a physically held key");
        Check(UtilityActions.PromptKey(101)==69&&UtilityActions.PromptKey(9999)==0,"prompt key conversion rejects unsupported enum values");
        Check(TriggerInput.ScanCode(69)==0x12&&TriggerInput.ScanCode(81)==0x10&&TriggerInput.ScanCode(48)==0x0b&&TriggerInput.ScanCode(9999)==0,"prompt dispatch uses physical QWERTY scan codes without changing the desktop keyboard layout");
        utility.Tick(frame,controls,3,60000,_=>false,true,()=>false);
        Check(input.Events.Count==count,"unfocused utilities send no interaction or idle input");
    }
    static void SamplerChecks(GameFrame frame,SceneSnapshot scene)
    {
        using var gate=new ManualResetEventSlim();using var started=new ManualResetEventSlim();using var cancelled=new ManualResetEventSlim();
        int captures=0;
        using var sampler=new SceneSampler((source,_,time,token)=>
        {
            Interlocked.Increment(ref captures);started.Set();
            try{gate.Wait(token);return scene with{Model=source.Model,Workspace=source.Workspace,Captured=time};}
            catch(OperationCanceledException){cancelled.Set();throw;}
        });
        Check(sampler.Update(frame,0,10)==null&&started.Wait(1000),"scene capture is asynchronous and initially exposes no incomplete result");
        gate.Set();SceneSnapshot? result=null;
        Check(SpinWait.SpinUntil(()=>{result=sampler.Update(frame,0,10.01);return result!=null;},1000)&&captures==1,"finished scene is published without starting duplicate captures");
        gate.Reset();started.Reset();
        sampler.Update(frame,0,11);Check(started.Wait(1000),"expired scene starts a replacement capture");
        sampler.Dispose();Check(cancelled.Wait(1000),"scene reset cancels its background worker");
    }
    sealed class InputProbe:IUtilityInput
    {
        internal readonly List<string> Events=new();
        public void Key(int key,bool down)=>Events.Add($"{key} {(down?"down":"up")}");
        public void Nudge()=>Events.Add("nudge");
    }
    static void ReaderChecks(GameFrame frame)
    {
        using var heap=new Heap();using var memory=new ProcessMemory(Process.GetCurrentProcess(),selfControl:true);
        ulong workspace=heap.Instance("Workspace","Workspace"),camera=heap.Instance("Camera","Camera"),character=heap.Instance("Model","Character");
        ulong floor=heap.Part("Baseplate",new Vector3(0,-2,-10),new Vector3(30,2,30));
        ulong tool=heap.Instance("Tool","Fixture tool"),handle=heap.Part("Handle",new Vector3(-2,0,-10),Vector3.One);
        ulong prompt=heap.Instance("ProximityPrompt","Prompt");heap.Set(prompt+GameLayout.Parent,floor);
        heap.Set(prompt+GameLayout.PromptEnabled,(byte)1);heap.Set(prompt+GameLayout.PromptHold,.2f);heap.Set(prompt+GameLayout.PromptKey,101);heap.Set(prompt+GameLayout.PromptRange,10f);
        heap.Children(floor,prompt);heap.Children(tool,handle);heap.Children(workspace,floor,tool,camera,character);
        frame=frame with{Workspace=workspace,Camera=camera,Local=frame.Local with{Character=character}};
        var scene=new SceneReader(memory).Read(frame,0,CancellationToken.None);
        Check(scene.Complete&&scene.Parts.Length==2&&scene.Parts.All(p=>p.ExactBox),"scene reader traverses self-owned instance hierarchy and validates primitive layouts");
        Check(scene.Items.Length==1&&scene.Items[0].Name=="Fixture tool"&&scene.Items[0].Position==new Vector3(-2,0,-10),"dropped Tool acquisition resolves its Handle position");
        Check(scene.Prompts.Length==1&&scene.Prompts[0].Key==101&&scene.Prompts[0].Position==new Vector3(0,-2,-10),"prompt acquisition resolves parent position and input properties");
        heap.Children(workspace,floor,tool,0x10000);
        scene=new SceneReader(memory).Read(frame,0,CancellationToken.None);
        Check(!scene.Complete&&scene.Items.Length==1,"unreadable scene child preserves valid items but invalidates visibility certainty");
    }
    sealed class Heap:IDisposable
    {
        readonly List<IntPtr> blocks=new();
        readonly HashSet<ulong> instances=new();
        ulong Alloc(int size){var p=Marshal.AllocHGlobal(size);blocks.Add(p);Marshal.Copy(new byte[size],0,p,size);return (ulong)p.ToInt64();}
        internal void Set<T>(ulong address,T value)where T:unmanaged
        {var bytes=new byte[Marshal.SizeOf<T>()];MemoryMarshal.Write(bytes,in value);Marshal.Copy(bytes,0,(IntPtr)address,bytes.Length);}
        ulong Text(string text)
        {
            var bytes=System.Text.Encoding.UTF8.GetBytes(text);ulong meta=Alloc(32);
            if(bytes.Length<=15){Marshal.Copy(bytes,0,(IntPtr)meta,bytes.Length);Set(meta+24,15UL);}
            else{ulong data=Alloc(bytes.Length+1);Marshal.Copy(bytes,0,(IntPtr)data,bytes.Length);Set(meta,data);Set(meta+24,(ulong)bytes.Length);}
            Set(meta+16,(ulong)bytes.Length);return meta;
        }
        internal ulong Instance(string type,string name)
        {ulong instance=Alloc(0x600),descriptor=Alloc(32);Set(instance+GameLayout.Class,descriptor);Set(descriptor+GameLayout.ClassName,Text(type));Set(instance+GameLayout.Name,Text(name));instances.Add(instance);return instance;}
        internal ulong Part(string name,Vector3 position,Vector3 size)
        {
            ulong part=Instance("Part",name),primitive=Alloc(0x300);Set(part+GameLayout.Primitive,primitive);Set(part+GameLayout.PartShape,1);
            Set(primitive+GameLayout.Position,position);Set(primitive+GameLayout.PrimitiveSize,size);Set(primitive+GameLayout.Flags,(byte)8);
            Set(primitive+GameLayout.PrimitiveRotation,Rotation9.LookAt(Vector3.Zero,-Vector3.UnitZ));return part;
        }
        internal void Children(ulong parent,params ulong[] children)
        {
            ulong vector=Alloc(16),entries=Alloc(Math.Max(16,children.Length*16));Set(parent+GameLayout.Children,vector);Set(vector,entries);Set(vector+8,entries+(ulong)children.Length*16);
            for(int i=0;i<children.Length;i++){Set(entries+(ulong)i*16,children[i]);if(instances.Contains(children[i]))Set(children[i]+GameLayout.Parent,parent);}
        }
        public void Dispose(){foreach(var p in blocks)Marshal.FreeHGlobal(p);}
    }
}
