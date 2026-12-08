using Latte.Modules;
using System.Numerics;

// Standalone checks of the pure silent-aim logic. They say nothing about the live
// MouseService layout, which stays unverified until calibrated against a running client.
internal static class SilentChecks
{
    static void Check(bool pass,string message){if(!pass)throw new Exception("FAIL: "+message);}
    // Row-major test projection: w=z, x/w=X/z, y/w=Y/z. A point at (0,0,10) lands on the centre.
    static Matrix4x4 View()=>new(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,1,0);
    static Avatar Make(ulong id,Vector3 head,float health=100,ulong team=0,Dictionary<string,Vector3>? bones=null)
        =>new(id,id,id,id,id,"P"+id,head-new Vector3(0,2.5f,0),head,health,100,team,"Unknown",bones);
    static GameFrame Frame(params Avatar[] others)
        =>new(1,1,1,1,1,1,Make(99,new Vector3(0,0,-50),100,7),others,Vector3.Zero,View(),Matrix4x4.Identity);
    static SilentOptions Options(string mode="Closest",string bone="Head",double radius=200,bool team=false,bool viewport=false,double roll=0)
        =>new(radius,team,mode,bone,roll,viewport);
    internal static void Run()
    {
        // Calibration: a field that follows the cursor with a constant 36 px inset is accepted only after travel.
        var good=new MouseCalibration();var cursor=new Vector2(300,300);
        for(int i=0;i<30;i++)good.Feed(cursor,cursor+new Vector2(0,36));
        Check(!good.Calibrated,"calibrated without any cursor travel");
        for(int step=1;step<=4;step++){cursor=new(300+step*20,300+step*10);for(int i=0;i<30;i++)good.Feed(cursor,cursor+new Vector2(0,36));}
        Check(good.Calibrated&&Math.Abs(good.Offset.Y-36)<.01f&&Math.Abs(good.Offset.X)<.01f,"tracking field did not calibrate to its inset");
        // A constant field never calibrates, however far the cursor travels.
        var constant=new MouseCalibration();
        for(int step=0;step<10;step++){cursor=new(100+step*60,200);for(int i=0;i<30;i++)constant.Feed(cursor,new Vector2(400,236));}
        Check(!constant.Calibrated,"a constant field was accepted as the mouse position");
        // Implausible inset, non-finite and unsettled samples are rejected.
        var wild=new MouseCalibration();
        for(int step=0;step<10;step++){cursor=new(100+step*60,200);for(int i=0;i<30;i++)wild.Feed(cursor,cursor+new Vector2(500,0));}
        Check(!wild.Calibrated,"an implausible offset was accepted");
        var fast=new MouseCalibration();
        for(int i=0;i<500;i++){cursor=new(100+i*3,200);fast.Feed(cursor,cursor+new Vector2(0,36));}
        Check(!fast.Calibrated,"samples taken while the cursor was still moving were trusted");
        var nan=new MouseCalibration();nan.Feed(new Vector2(1,1),new Vector2(float.NaN,1));
        Check(!nan.Calibrated,"a non-finite mouse read calibrated");
        // A calibrated field that stops following the cursor drops back to gated.
        for(int i=0;i<200;i++)good.Feed(cursor,cursor+new Vector2(0,90));
        Check(!good.Calibrated,"a drifting field stayed calibrated");
        Console.WriteLine("PASS: mouse-field calibration needs settled, travelling, consistent samples; rejects constants, wild offsets, non-finite reads and later drift");

        // Hit chance: 100 always engages, 0 never does.
        Check(SilentTargeting.Engage(.999999,100)&&!SilentTargeting.Engage(0,0)&&SilentTargeting.Engage(.49,50)&&!SilentTargeting.Engage(.5,50),"hit-chance boundaries");

        // Selection: nearest to the centre, inside the FOV, dead and same-team avatars excluded.
        var near=Make(1,new Vector3(10,0,100));
        var center=Make(2,new Vector3(0,0,10));
        var dead=Make(3,new Vector3(0,0,10),0);
        var mate=Make(4,new Vector3(.01f,0,10),100,7);
        var frame=Frame(near,center,dead,mate);
        var pick=SilentTargeting.Choose(frame,1000,800,Options(),null,null);
        Check(pick!=null&&pick.Avatar.Player==2,"nearest living avatar was not chosen");
        pick=SilentTargeting.Choose(frame,1000,800,Options(team:true),null,null);
        Check(pick!=null&&pick.Avatar.Player==2,"team check did not exclude the same-team avatar");
        Check(SilentTargeting.Choose(Frame(dead),1000,800,Options(),null,null)==null,"a dead avatar was selected");
        var far=Make(5,new Vector3(40,0,10));
        Check(SilentTargeting.Choose(Frame(far),1000,800,Options(radius:100),null,null)==null,"an avatar outside the FOV was selected");
        Check(SilentTargeting.Choose(Frame(far),1000,800,Options(radius:5000),null,null)!=null,"an avatar inside a wide FOV was missed");
        Check(SilentTargeting.Choose(Frame(Make(6,new Vector3(0,0,-5))),1000,800,Options(radius:5000),null,null)==null,"an avatar behind the camera was selected");
        var offscreen=Make(7,new Vector3(30,0,10));
        Check(SilentTargeting.Choose(Frame(offscreen),1000,800,Options(radius:9000,viewport:true),null,null)==null
            &&SilentTargeting.Choose(Frame(offscreen),1000,800,Options(radius:9000,viewport:false),null,null)!=null,"visible-check viewport clamp");

        // Closest uses only the chosen bone; Hit Scan falls back to a point the filter accepts.
        var torso=new Vector3(0,-1,10);
        var split=Make(8,new Vector3(0,0,10),100,0,new Dictionary<string,Vector3>{["UpperTorso"]=torso});
        bool OnlyTorso(Avatar a,Vector3 p)=>Math.Abs(p.Y-torso.Y)<.001f;
        var scan=SilentTargeting.Choose(Frame(split),1000,800,Options("Head"),OnlyTorso,null);
        Check(scan!=null&&Math.Abs(scan.World.Y-torso.Y)<.001f,"the bone walk did not fall back to the accepted torso point");
        Check(SilentTargeting.Choose(Frame(split),1000,800,Options("Head"),(a,p)=>false,null)==null,"a filter that rejects every point still produced a pick");


        // Prediction offsets the aimed world point by the supplied lead.
        var led=SilentTargeting.Choose(Frame(Make(9,new Vector3(0,0,10))),1000,800,Options(radius:9000),null,a=>new Vector3(1,0,0));
        Check(led!=null&&Math.Abs(led.World.X-1)<.001f&&led.Screen.X>500,"prediction lead was not applied to the aim point");
        Check(SilentTargeting.Choose(Frame(Make(10,new Vector3(0,0,10))),1000,800,Options(radius:9000),null,a=>new Vector3(float.NaN,0,0))==null,"a non-finite lead was accepted");
        // Health Check: a threshold drops low-health targets; zero keeps every living one; NaN and zero health are never targets.
        var hurt=Make(20,new Vector3(0,0,10),8);
        Check(SilentTargeting.Choose(Frame(hurt),1000,800,Options(radius:9000),null,null)!=null,"a living low-health target was dropped with the Health Check off");
        Check(SilentTargeting.Choose(Frame(hurt),1000,800,Options(radius:9000)with{MinHealth=10},null,null)==null,"a target under the minimum health was kept");
        Check(SilentTargeting.Choose(Frame(Make(21,new Vector3(0,0,10),float.NaN)),1000,800,Options(radius:9000),null,null)==null,"a NaN-health target was kept");
        Check(Targeting.Select(Frame(hurt),1000,800,9000,false,"Head",0,null,10)==null&&Targeting.Select(Frame(hurt),1000,800,9000,false,"Head")!=null,"aim select ignored the Health Check");

        // Field scanner: finds the slot that follows the cursor inside a block of unrelated bytes, preferring the pinned slot.
        var scanner=new MouseFieldScanner();var block=new byte[0x100];
        for(int step=0;step<10;step++)
        {
            cursor=new(200+step*45,300+step*20);
            BitConverter.GetBytes(float.NaN).CopyTo(block,0xBC);BitConverter.GetBytes(float.NaN).CopyTo(block,0xC0);
            BitConverter.GetBytes(cursor.X).CopyTo(block,0x7C);BitConverter.GetBytes(cursor.Y+36).CopyTo(block,0x80);
            BitConverter.GetBytes(1234f).CopyTo(block,0x40);BitConverter.GetBytes(77f).CopyTo(block,0x44);
            for(int i=0;i<30;i++)scanner.Feed(cursor,block,0xBC);
        }
        Check(scanner.Slot==0x7C&&Math.Abs(scanner.Offset.Y-36)<.01f,"scanner did not locate the cursor-tracking slot");
        var none=new MouseFieldScanner();
        for(int step=0;step<10;step++){cursor=new(200+step*45,300);for(int i=0;i<30;i++)none.Feed(cursor,block.AsSpan(0,0x40),0xBC);}
        Check(none.Slot==-1,"scanner accepted a block with no tracking field");
        // Eligibility: dead, teammate, detached-head and out-of-range avatars are never targets for any aim tool.
        var rangeFrame=Frame(Make(30,new Vector3(0,0,10)),Make(31,new Vector3(0,0,10),0),Make(32,new Vector3(0,0,10),100,7),Make(33,new Vector3(0,0,900)));
        var cands=rangeFrame.Others;
        Check(Targeting.Eligible(rangeFrame,cands[0],true,0,0)&&!Targeting.Eligible(rangeFrame,cands[1],false,0,0),"alive/dead eligibility is wrong");
        Check(!Targeting.Eligible(rangeFrame,cands[2],true,0,0)&&Targeting.Eligible(rangeFrame,cands[2],false,0,0),"team eligibility is wrong");
        Check(Targeting.Eligible(rangeFrame,cands[3],false,0,0)&&!Targeting.Eligible(rangeFrame,cands[3],false,0,500),"distance limit is wrong");
        var detached=Make(34,new Vector3(0,0,10)) with {Position=new Vector3(0,0,200)};
        Check(!Targeting.Eligible(rangeFrame,detached,false,0,0),"an avatar with a detached head was targeted");
        Check(!Targeting.Eligible(rangeFrame,Make(35,new Vector3(float.NaN,0,10)),false,0,0),"a NaN avatar was targeted");
        Check(Targeting.UnderCrosshair(Frame(Make(36,new Vector3(0,0,10),100,7)),1000,800,true)==null&&Targeting.UnderCrosshair(Frame(Make(36,new Vector3(0,0,10),100,7)),1000,800,false)!=null,"trigger team check ignored");
        Check(Targeting.UnderCrosshair(Frame(Make(37,new Vector3(0,0,10),5)),1000,800,false,null,10)==null&&Targeting.UnderCrosshair(Frame(Make(37,new Vector3(0,0,10),5)),1000,800,false)!=null,"trigger health check ignored");
        Check(Targeting.UnderCrosshair(Frame(Make(38,new Vector3(0,0,900))),1000,800,false,null,0,500)==null,"trigger distance limit ignored");
        // Camera flick timing: one window per fire press, restored afterwards, never active without fire and a target.
        var flick=new SilentFlick();
        Check(flick.Step(0,false,true,.04)==FlickAction.None&&flick.Step(0,true,false,.04)==FlickAction.None,"flick started without fire and a target");
        Check(flick.Step(1,true,true,.04)==FlickAction.Begin&&flick.Active,"flick did not begin on fire");
        Check(flick.Step(1.01,true,true,.04)==FlickAction.Aim,"flick did not hold the aim inside its window");
        Check(flick.Step(1.05,true,true,.04)==FlickAction.Restore&&!flick.Active,"flick did not hand the camera back after its window");
        Check(flick.Step(1.06,true,true,.04)==FlickAction.None,"flick re-fired before its pause ended");
        Check(flick.Step(1.08,true,true,.04)==FlickAction.Begin,"flick did not repeat for held fire");
        Check(flick.Step(1.09,false,true,.04)==FlickAction.Restore&&!flick.Active,"flick did not restore when fire was released");
        Check(flick.Step(1.1,false,true,.04)==FlickAction.None,"flick acted after release");
        Check(flick.Step(2,true,true,.04)==FlickAction.Begin&&flick.Step(2.01,true,false,.04)==FlickAction.Restore,"flick did not restore when the target vanished");
        // Rage mode: one window per shot, click after the lead, restore at the end, repeat at the rate, never without a target.
        var rage=new RageController();
        Check(rage.Step(0,false,true,8,.055)==default&&rage.Step(0,true,false,8,.055)==default,"rage acted without being armed with a target");
        var begin=rage.Step(1,true,true,8,.055);Check(begin.Begin&&begin.Aim&&!begin.Fire&&rage.Active,"rage did not open a window");
        Check(rage.Step(1.005,true,true,8,.055)==new RageStep(false,true,false,false),"rage fired before its lead");
        var fire=rage.Step(1.013,true,true,8,.055);Check(fire.Fire&&fire.Aim,"rage did not request the click after its lead");
        Check(!rage.Step(1.02,true,true,8,.055).Fire,"rage fired twice in one window");
        Check(rage.Step(1.056,true,true,8,.055).Restore&&!rage.Active,"rage did not hand the camera back after its window");
        Check(rage.Step(1.1,true,true,8,.055)==default,"rage re-fired before the shot interval");
        Check(rage.Step(1.13,true,true,8,.055).Begin,"rage did not repeat at its rate");
        Check(rage.Step(1.14,true,false,8,.055).Restore&&!rage.Active,"rage did not restore when the target vanished");
        var shortWindow=new RageController();shortWindow.Step(5,true,true,30,.001);
        Check(shortWindow.Step(5.02,true,true,30,.001).Fire,"a too-short rage window never clicked");
        var off=new RageController();off.Step(7,true,true,8,.055);Check(off.Step(7.01,false,true,8,.055).Restore,"rage did not restore when disarmed");
        var behind=Make(40,new Vector3(0,0,-10));var ahead=Make(41,new Vector3(0,0,30));var weak=Make(42,new Vector3(0,0,50),20);
        var rf=Frame(behind,ahead,weak);
        Check(RageTargeting.Choose(rf,1000,800,new("Closest","Head",false,0,0),0,null)?.Avatar.Player==40,"rage Closest ignored a target behind the camera");
        Check(RageTargeting.Choose(rf,1000,800,new("Lowest Health","Head",false,0,0),0,null)?.Avatar.Player==42,"rage Lowest Health picked the wrong target");
        Check(RageTargeting.Choose(rf,1000,800,new("Closest","Head",false,0,0),41,null)?.Avatar.Player==41,"rage dropped its preferred target");
        Check(RageTargeting.Choose(rf,1000,800,new("Closest","Head",false,0,0),0,(a,w)=>a.Player!=40)?.Avatar.Player==41,"rage wall filter ignored");
        Check(RageTargeting.Choose(Frame(Make(43,new Vector3(0,0,10),100,7)),1000,800,new("Closest","Head",true,0,0),0,null)==null,"rage team check ignored");
        Check(RageTargeting.Choose(Frame(Make(44,new Vector3(0,0,900))),1000,800,new("Closest","Head",false,0,500),0,null)==null,"rage distance limit ignored");
        // Hit Scan: first body point the filter passes; head without a filter; nothing when every point is blocked.
        var scanBones=new Dictionary<string,Vector3>{["UpperTorso"]=new Vector3(0,-1,10),["LowerTorso"]=new Vector3(0,-2,10)};
        var scanFrame=Frame(Make(50,new Vector3(0,0,10),100,0,scanBones));
        var scanOptions=new RageOptions("Closest","Hit Scan",false,0,0);
        Check(RageTargeting.Choose(scanFrame,1000,800,scanOptions,0,null)?.World==new Vector3(0,0,10),"rage Hit Scan without a filter was not the head");
        Check(RageTargeting.Choose(scanFrame,1000,800,scanOptions,0,(a,w)=>w.Y<-.5f)?.World==new Vector3(0,-1,10),"rage Hit Scan did not fall back to the torso");
        Check(RageTargeting.Choose(scanFrame,1000,800,scanOptions,0,(a,w)=>w.Y<-1.5f)?.World==new Vector3(0,-2,10),"rage Hit Scan did not fall back to the lower torso");
        Check(RageTargeting.Choose(scanFrame,1000,800,scanOptions,0,(a,w)=>w.Y<-50)==null,"rage Hit Scan took a fully blocked target");
        Check(RageTargeting.Choose(scanFrame,1000,800,new("Closest","Head",false,0,0),0,(a,w)=>w.Y<-.5f)==null,"rage Head bone fell back to another bone");
        // Prediction: the lead moves the aim point; a non-finite lead is dropped, never aimed at.
        var leadFrame=Frame(Make(51,new Vector3(0,0,10)));
        Check(RageTargeting.Choose(leadFrame,1000,800,new("Closest","Head",false,0,0),0,null,_=>new Vector3(5,0,0))?.World==new Vector3(5,0,10),"rage prediction lead was not applied");
        Check(RageTargeting.Choose(leadFrame,1000,800,new("Closest","Head",false,0,0),0,null,_=>new Vector3(float.NaN,0,0))?.World==new Vector3(0,0,10),"rage used a non-finite lead");
        // Camera hand-back: no input returns the saved view, player turning is kept, a camera the game rebuilt is left alone.
        static Vector3 Forward(Rotation9 r)=>-new Vector3(r.M13,r.M23,r.M33);
        var savedView=Rotation9.LookAt(Vector3.Zero,Vector3.Normalize(new Vector3(.3f,.1f,-1)));
        var aimedView=Rotation9.LookAt(Vector3.Zero,Vector3.Normalize(new Vector3(-.5f,.2f,-1)));
        var untouched=RageCamera.Handback(savedView,aimedView,aimedView);
        Check(untouched.HasValue&&Vector3.Dot(Forward(untouched.Value),Forward(savedView))>.99999f&&GameState.ValidRotation(untouched.Value.Matrix()),"rage hand-back without input did not return the saved view");
        var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.087f);
        var turned=Rotation9.LookAt(Vector3.Zero,Vector3.Transform(Forward(aimedView),turn));
        var kept=RageCamera.Handback(savedView,aimedView,turned);
        Check(kept.HasValue&&Vector3.Dot(Forward(kept.Value),Vector3.Transform(Forward(savedView),turn))>.9999f&&GameState.ValidRotation(kept.Value.Matrix()),"rage hand-back lost the player's turn during the window");
        Check(RageCamera.Handback(savedView,aimedView,Rotation9.LookAt(Vector3.Zero,-Forward(aimedView)))==null,"rage hand-back overwrote a camera the game rebuilt");
        Check(RageCamera.Handback(savedView,aimedView,new Rotation9{M11=float.NaN})==null,"rage hand-back accepted a non-finite camera");
        // Cursor rules: centre only when displaced, restore only when the player has not moved it since.
        Check(!RageCursor.NeedsCentering(500,400,501,399)&&RageCursor.NeedsCentering(500,400,520,400),"rage cursor tolerance is wrong");
        Check(RageCursor.ShouldRestore(500,400,500,400)&&!RageCursor.ShouldRestore(560,400,500,400),"rage cursor restore ignored a player move");
        // Camera hold thread: writes continuously, follows pose updates, and never writes after End or past its deadline.
        using(var hold=new RageHold())
        {
            long calls=0;Rotation9 lastPose=default;
            bool Write(Rotation9 p){Interlocked.Increment(ref calls);lastPose=p;return true;}
            var first=Rotation9.LookAt(Vector3.Zero,new Vector3(0,0,-1));var second=Rotation9.LookAt(Vector3.Zero,new Vector3(1,0,-1));
            hold.Begin(Write,first,1);Thread.Sleep(60);
            Check(hold.Active&&Interlocked.Read(ref calls)>50,"rage hold did not write at a high rate");
            hold.Update(second);Thread.Sleep(30);Check(lastPose.M11==second.M11&&lastPose.M13==second.M13,"rage hold ignored a pose update");
            hold.End();long after=Interlocked.Read(ref calls);Thread.Sleep(30);
            Check(!hold.Active&&Interlocked.Read(ref calls)==after,"rage hold wrote after End");
            long beforeDeadline=Interlocked.Read(ref calls);hold.Begin(Write,first,0);Thread.Sleep(150);
            Check(!hold.Active&&Interlocked.Read(ref calls)>beforeDeadline,"rage hold missed its short window");
            long afterDeadline=Interlocked.Read(ref calls);Thread.Sleep(30);
            Check(Interlocked.Read(ref calls)==afterDeadline,"rage hold kept writing past its deadline");
            hold.Begin(_=>throw new InvalidOperationException("camera gone"),first,1);Thread.Sleep(50);
            Check(!hold.Active&&hold.TakeFailure()=="camera gone"&&hold.TakeFailure()==null,"rage hold did not stop and report a failed write");
            hold.Begin(_=>false,first,1);Thread.Sleep(50);Check(!hold.Active,"rage hold ignored a write that asked it to stop");
            hold.Begin(Write,first,1);hold.End();hold.Begin(Write,second,1);Thread.Sleep(30);Check(hold.Active,"rage hold did not restart after End");
        }
        // A strike click is held for the whole tail, then released exactly once.
        var pressEvents=new List<bool>();var longPress=new TriggerPulse(d=>pressEvents.Add(d));
        longPress.Tick(true,false,1,.15);longPress.Tick(false,false,1.1,.15);
        Check(longPress.Held&&pressEvents.Count==1&&pressEvents[0],"a held strike click was released before its tail ended");
        longPress.Tick(false,false,1.16,.15);
        Check(!longPress.Held&&pressEvents.SequenceEqual(new[]{true,false}),"a held strike click was not released after its tail");
        var tap=new TriggerPulse(d=>{});tap.Tick(true,false,5);tap.Tick(false,false,5.02);Check(tap.Held,"the default tap ended too early");tap.Tick(false,false,5.03);Check(!tap.Held,"the default tap never ended");
        // Teleport Strike timing: strike, wait, click once aligned, tail, away, home, cooldown; abort paths return home.
        var seq=new RageStrike();
        Check(seq.Step(0,false,true,false,8,.08,.06,.15,true)==StrikeAction.None&&seq.Step(0,true,false,false,8,.08,.06,.15,true)==StrikeAction.None,"strike started without being armed with a target");
        Check(seq.Step(1,true,true,false,8,.08,.06,.15,true)==StrikeAction.Strike&&seq.Active,"strike did not begin");
        Check(seq.Step(1.02,true,true,true,8,.08,.06,.15,true)==StrikeAction.Hold,"strike clicked before the arrive wait");
        Check(seq.Step(1.09,true,true,false,8,.08,.06,.15,true)==StrikeAction.Hold,"strike clicked while the camera was not on target");
        Check(seq.Step(1.1,true,true,true,8,.08,.06,.15,true)==StrikeAction.Click&&seq.Clicked,"strike did not click once aligned");
        Check(seq.Step(1.12,true,true,true,8,.08,.06,.15,true)==StrikeAction.Hold,"strike clicked twice or left too early");
        Check(seq.Step(1.17,true,false,true,8,.08,.06,.15,true)==StrikeAction.Away&&seq.Away,"strike did not step away after its tail (a vanished target must not cut the tail)");
        Check(seq.Step(1.2,true,false,false,8,.08,.06,.15,true)==StrikeAction.Hold,"strike left the away spot early");
        Check(seq.Step(1.33,true,false,false,8,.08,.06,.15,true)==StrikeAction.Home&&!seq.Active,"strike did not return home");
        Check(seq.Step(1.34,true,true,false,8,.08,.06,.15,true)==StrikeAction.None&&seq.Step(1.46,true,true,false,8,.08,.06,.15,true)==StrikeAction.Strike,"strike ignored its cooldown");
        var noAway=new RageStrike();noAway.Step(5,true,true,false,8,.08,.06,0,false);noAway.Step(5.09,true,true,true,8,.08,.06,0,false);
        Check(noAway.Step(5.16,true,true,true,8,.08,.06,0,false)==StrikeAction.Home,"strike without Away did not go straight home");
        var timeout=new RageStrike();timeout.Step(9,true,true,false,8,.08,.06,.15,true);
        Check(timeout.Step(9.2,true,true,false,8,.08,.06,.15,true)==StrikeAction.Hold&&timeout.Step(9.4,true,true,false,8,.08,.06,.15,true)==StrikeAction.Hold&&timeout.Step(9.6,true,true,false,8,.08,.06,.15,true)==StrikeAction.Home&&!timeout.Clicked,"strike never gave up on an unaligned camera");
        Check(timeout.Step(9.7,true,true,false,8,.08,.06,.15,true)==StrikeAction.None&&timeout.Step(9.85,true,true,false,8,.08,.06,.15,true)==StrikeAction.Strike,"an aborted strike restarted without its longer cooldown");
        var missRot=Rotation9.LookAt(Vector3.Zero,new Vector3(0,0,-10));
        Check(Math.Abs(RageAim.Miss(missRot,Vector3.Zero,new Vector3(.3f,0,-10),out var missVec)-.3f)<.001f&&Math.Abs(missVec.X-.3f)<.001f&&float.IsPositiveInfinity(RageAim.Miss(missRot,Vector3.Zero,new Vector3(0,0,10),out _))&&RageAim.Miss(missRot,Vector3.Zero,new Vector3(0,0,-10),out _)<.001f,"look-ray miss distance is wrong");
        var skipOptions=new RageOptions("Closest","Head",false,0,0,a=>a.Player==1);
        var skipFrame=Frame(Make(1,new Vector3(0,0,10)),Make(2,new Vector3(0,0,30)));
        Check(RageTargeting.Choose(skipFrame,1000,800,skipOptions,0,null)?.Avatar.Player==2&&RageTargeting.Choose(skipFrame,1000,800,skipOptions,1,null)?.Avatar.Player==2&&RageTargeting.Choose(skipFrame,1000,800,new RageOptions("Closest","Head",false,0,0),0,null)?.Avatar.Player==1,"ignored player was still targeted (or the closest was skipped without the filter)");
        Check(TeamEvidence.IsTeamName("TeammateLabel")&&TeamEvidence.IsTeamName("AllyLabel")&&TeamEvidence.IsTeamName("Teammate")&&TeamEvidence.IsTeamName("team mate tag")&&!TeamEvidence.IsTeamName("NametagGui")&&!TeamEvidence.IsTeamName("Humanoid")&&!TeamEvidence.IsTeamName(""),"team label names are classified wrong");
        Check(TeamEvidence.ImageNamesUser("rbxthumb://type=AvatarHeadShot&id=5820652392&w=150&h=150",5820652392)&&!TeamEvidence.ImageNamesUser("rbxthumb://type=AvatarHeadShot&id=5820652392&w=150&h=150",5113045432)&&!TeamEvidence.ImageNamesUser("rbxassetid://96968939344136",5820652392)&&!TeamEvidence.ImageNamesUser("x",0),"headshot image did not resolve to the right user");
        var markedFrame=new GameFrame(1,1,1,1,1,1,Make(99,new Vector3(0,0,-50),100,0),new[]{Make(1,new Vector3(0,0,-20)) with{Mate=true},Make(2,new Vector3(0,0,-20))},Vector3.Zero,View(),Matrix4x4.Identity,null,true);
        Check(Targeting.Teammate(markedFrame,markedFrame.Others[0])&&!Targeting.Teammate(markedFrame,markedFrame.Others[1])&&Targeting.TeamsKnown(markedFrame)&&!Targeting.Eligible(markedFrame,markedFrame.Others[0],true,0,0)&&Targeting.Eligible(markedFrame,markedFrame.Others[1],true,0,0)&&Targeting.Eligible(markedFrame,markedFrame.Others[0],false,0,0),"a scanned teammate was not excluded by Team Check only");
        Targeting.Ignored.Add("P2");
        try{Check(!Targeting.Eligible(markedFrame,markedFrame.Others[1],false,0,0)&&!Targeting.Eligible(markedFrame,markedFrame.Others[1],true,0,0)&&Targeting.Select(Frame(Make(3,new Vector3(0,0,20))),1000,800,500,false,"Head")?.Player==3,"the aimbot path did not see a visible player");
            Targeting.Ignored.Add("P3");Check(Targeting.Select(Frame(Make(3,new Vector3(0,0,20))),1000,800,500,false,"Head")==null,"an ignored player stayed targetable by the aimbot path");}
        finally{Targeting.Ignored.Clear();}
        var farFrame=Frame(Make(7,new Vector3(0,5000,30)));
        Check(RageTargeting.Choose(farFrame,1000,800,new RageOptions("Closest","Head",false,0,800),0,null)==null&&RageTargeting.Choose(farFrame,1000,800,new RageOptions("Closest","Head",false,0,0,a=>Vector3.Distance(Vector3.Zero,a.Head)>8000),0,null)?.Avatar.Player==7&&RageTargeting.Choose(farFrame,1000,800,new RageOptions("Closest","Head",false,0,0,a=>Vector3.Distance(Vector3.Zero,a.Head)>800),0,null)==null,"strike range from the spawn did not replace the camera range");
        // Teammates: the same Team object, or the same BrickColor once colours really differ in the lobby; never when nobody has teams.
        Avatar Colored(ulong id,int color,bool neutral,ulong team=0)=>Make(id,new Vector3(0,0,-20),100,team) with{TeamColor=color,Neutral=neutral};
        var localMate=Make(99,new Vector3(0,0,-50),100,0) with{TeamColor=21,Neutral=false};
        var colorFrame=new GameFrame(1,1,1,1,1,1,localMate,new[]{Colored(1,21,false),Colored(2,194,false)},Vector3.Zero,View(),Matrix4x4.Identity);
        Check(Targeting.Teammate(colorFrame,colorFrame.Others[0])&&!Targeting.Teammate(colorFrame,colorFrame.Others[1])&&Targeting.TeamsKnown(colorFrame),"same-colour teammate was not recognised");
        Check(!Targeting.Eligible(colorFrame,colorFrame.Others[0],true,0,0)&&Targeting.Eligible(colorFrame,colorFrame.Others[1],true,0,0)&&Targeting.Eligible(colorFrame,colorFrame.Others[0],false,0,0),"Team Check did not exclude the same-colour teammate only");
        var flatFrame=new GameFrame(1,1,1,1,1,1,localMate,new[]{Colored(1,21,false),Colored(2,21,false)},Vector3.Zero,View(),Matrix4x4.Identity);
        Check(!Targeting.TeamsKnown(flatFrame)&&!Targeting.Teammate(flatFrame,flatFrame.Others[0])&&Targeting.Eligible(flatFrame,flatFrame.Others[0],true,0,0),"a lobby with one shared colour was read as all teammates");
        var neutralFrame=new GameFrame(1,1,1,1,1,1,Make(99,new Vector3(0,0,-50),100,0),new[]{Colored(1,21,true),Colored(2,194,true)},Vector3.Zero,View(),Matrix4x4.Identity);
        Check(!Targeting.TeamsKnown(neutralFrame)&&!Targeting.Teammate(neutralFrame,neutralFrame.Others[0]),"neutral players were read as teammates");
        var objectFrame=new GameFrame(1,1,1,1,1,1,Make(99,new Vector3(0,0,-50),100,7),new[]{Colored(1,0,true,7),Colored(2,0,true,8)},Vector3.Zero,View(),Matrix4x4.Identity);
        Check(Targeting.Teammate(objectFrame,objectFrame.Others[0])&&!Targeting.Teammate(objectFrame,objectFrame.Others[1])&&Targeting.TeamsKnown(objectFrame),"same Team object was not recognised"); 
        var lost=new RageStrike();lost.Step(2,true,true,false,8,.08,.06,.15,true);
        Check(lost.Step(2.03,true,false,false,8,.08,.06,.15,true)==StrikeAction.Home,"strike did not abort when the target vanished before the click");
        var disarmed=new RageStrike();disarmed.Step(3,true,true,false,8,.08,.06,.15,true);
        Check(disarmed.Step(3.02,false,true,false,8,.08,.06,.15,true)==StrikeAction.Home,"strike did not return home when disarmed");
        var cancel=new RageStrike();cancel.Step(4,true,true,false,8,.08,.06,.15,true);cancel.Cancel(4,8);
        Check(!cancel.Active&&cancel.Step(4.05,true,true,false,8,.08,.06,.15,true)==StrikeAction.None,"a cancelled strike did not cool down");
        var strikeDefaults=new ControlSettings(new Dictionary<string,string>{["rage.method"]="Teleport Strike"});
        Check(strikeDefaults.Text("rage.method")=="Teleport Strike"&&strikeDefaults.Number("rage.strike.distance")==.3&&strikeDefaults.Number("rage.strike.settle")==0&&strikeDefaults.Number("rage.strike.tail")==35&&strikeDefaults.Number("rage.strike.away")==60&&strikeDefaults.Number("rage.safe.height")==5000&&strikeDefaults.Text("rage.reload")=="Auto"&&strikeDefaults.Text("rage.reload.key")=="R","strike settings or defaults are wrong");
        // Immediate shot: with no arrive wait the click is the first aligned step after the teleport, then the tail, then the safe spot.
        var immediate=new RageStrike();
        Check(immediate.Step(20,true,true,false,8,0,.07,.06,true)==StrikeAction.Strike&&immediate.Step(20.01,true,true,false,8,0,.07,.06,true)==StrikeAction.Hold&&immediate.Step(20.02,true,true,true,8,0,.07,.06,true)==StrikeAction.Click,"strike did not click on the first aligned step");
        Check(immediate.Step(20.05,true,true,true,8,0,.07,.06,true)==StrikeAction.Hold&&immediate.Step(20.1,true,true,true,8,0,.07,.06,true)==StrikeAction.Away&&immediate.Step(20.17,true,true,true,8,0,.07,.06,true)==StrikeAction.Home,"strike did not leave right after the tail");
        // Hit confirmation: with no health drop the strike clicks again after the confirm window, up to the retry count; a hit ends it after the tail.
        var conf=new RageStrike();
        Check(conf.Step(30,true,true,false,8,0,.07,.06,true,.14,false,2)==StrikeAction.Strike&&conf.Step(30.01,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Click&&conf.Shots==1,"confirm: first click missing");
        Check(conf.Step(30.1,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Hold&&conf.Step(30.14,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Hold,"confirm: retried before the window ended");
        Check(conf.Step(30.16,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Click&&conf.Shots==2,"confirm: no retry click without a hit");
        Check(conf.Step(30.31,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Click&&conf.Shots==3,"confirm: second retry missing");
        Check(conf.Step(30.46,true,true,true,8,0,.07,.06,true,.14,false,2)==StrikeAction.Away,"confirm: did not give up after the retries");
        var confHit=new RageStrike();confHit.Step(40,true,true,false,8,0,.07,.06,true,.14,false,2);confHit.Step(40.01,true,true,true,8,0,.07,.06,true,.14,false,2);
        Check(confHit.Step(40.09,true,true,true,8,0,.07,.06,true,.14,true,2)==StrikeAction.Away&&confHit.Shots==1,"confirm: a hit did not end the strike after the tail");
        var confLost=new RageStrike();confLost.Step(50,true,true,false,8,0,.07,.06,true,.14,false,2);confLost.Step(50.01,true,true,true,8,0,.07,.06,true,.14,false,2);
        Check(confLost.Step(50.09,true,false,false,8,0,.07,.06,true,.14,false,2)==StrikeAction.Away&&confLost.Shots==1,"confirm: waited on a vanished target");
        var confNoAlign=new RageStrike();confNoAlign.Step(60,true,true,false,8,0,.07,.06,true,.14,false,2);confNoAlign.Step(60.01,true,true,true,8,0,.07,.06,true,.14,false,2);
        Check(confNoAlign.Step(60.16,true,true,false,8,0,.07,.06,true,.14,false,2)==StrikeAction.Hold&&confNoAlign.Step(60.41,true,true,false,8,0,.07,.06,true,.14,false,2)==StrikeAction.Away,"confirm: retried off target or waited forever");
        var confOff=new RageStrike();confOff.Step(70,true,true,false,8,0,.07,.06,true);confOff.Step(70.01,true,true,true,8,0,.07,.06,true);
        Check(confOff.Step(70.09,true,true,true,8,0,.07,.06,true)==StrikeAction.Away&&confOff.Shots==1,"confirm 0 changed the single-shot behaviour");
        // Max Stay: the strike leaves when the cap runs out, shot fired or not, and never waits for the align timeout.
        var cap=new RageStrike();
        Check(cap.Step(80,true,true,false,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Strike&&cap.Step(80.09,true,true,false,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Hold&&cap.Step(80.1,true,true,false,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Home&&!cap.Active&&!cap.Clicked,"max stay did not end an unaligned strike");
        var capLate=new RageStrike();capLate.Step(90,true,true,false,8,0,.035,0,false,0,false,0,.1);
        Check(capLate.Step(90.07,true,true,true,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Click&&capLate.Step(90.08,true,true,true,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Hold&&capLate.Step(90.1,true,true,true,8,0,.035,0,false,0,false,0,.1)==StrikeAction.Home,"max stay did not cut the tail short");
        var capAway=new RageStrike();capAway.Step(95,true,true,false,8,0,.035,.06,true,0,false,0,.1);capAway.Step(95.01,true,true,true,8,0,.035,.06,true,0,false,0,.1);
        Check(capAway.Step(95.1,true,true,true,8,0,.035,.06,true,0,false,0,.1)==StrikeAction.Away,"max stay did not go straight to the safe spot");
        Check(strikeDefaults.Number("rage.strike.stay")==100,"max stay default is wrong");
        Check(TargetShield.Classify("ForceField","ForceField")=="immortal (ForceField)"&&TargetShield.Classify("BoolValue","Invincible")=="immortal (Invincible)"&&TargetShield.Classify("Folder","SpawnProtection")=="immortal (SpawnProtection)"&&TargetShield.Classify("BoolValue","KatanaParry")=="katana ability (KatanaParry)"&&TargetShield.Classify("Tool","Katana")==null&&TargetShield.Classify("Folder","Stunned")==null&&TargetShield.Classify("Part","HitboxHead")==null,"target shield names are classified wrong");
        Check(RageAim.Miss(default,Vector3.Zero,new Vector3(.05f,.05f,0),out _)==0&&strikeDefaults.Text("rage.shield")=="Auto","miss at zero strike distance is wrong");
        Check(ActiveFeatures.Entries(strikeDefaults,LiveFeatures.None).Count==0&&strikeDefaults.Text("misc.active")=="On"&&strikeDefaults.Text("rage.strike.learn")=="Auto","active features defaults are wrong");
        var activeOn=new ControlSettings(new Dictionary<string,string>{["rage.enabled"]="True",["rage.safe"]="True",["trigger.enabled"]="True",["move.enabled"]="True",["move.flight"]="True"});
        // Switched on but idle: nothing is listed. Live: only what is doing something, with its key.
        Check(ActiveFeatures.Entries(activeOn,LiveFeatures.None).Count==0,"idle features were listed as active");
        var live=ActiveFeatures.Entries(activeOn,new LiveFeatures(true,true,false,false,true,true,false));
        Check(live.Count==3&&live[0]==new ActiveEntry("Rage","Mouse Lock · safety · toggle","Z",true)&&live[1]==new ActiveEntry("Triggerbot","hold","Mouse 4",true)&&live[2]==new ActiveEntry("Flight","","F",true),"active entries are wrong: "+string.Join("|",live));
        Check(ActiveFeatures.Entries(activeOn,new LiveFeatures(true,false,true,true,false,false,false)).Count==1,"a held key for a disabled feature was listed");
        var passive=new ControlSettings(new Dictionary<string,string>{["esp.enabled"]="True",["move.enabled"]="True",["move.noclip"]="True"});
        Check(ActiveFeatures.Entries(passive,LiveFeatures.None).Count==2,"always-on features were not listed");
        Check(strikeDefaults.Number("rage.strike.confirm")==0&&strikeDefaults.Number("rage.strike.retries")==2,"hit confirm defaults are wrong");
        // Verified strike settings.
        Check(strikeDefaults.Text("rage.verify")=="On"&&strikeDefaults.Text("rage.strike.auto")=="Auto"&&strikeDefaults.Number("rage.verify.stay")==1200,"verified strike defaults are wrong");
        // Weapon fire control: the counter is the only proof of a shot; cooldown, reload and empty hold the strike back.
        var gun=new RageWeapon();string gunWhy;
        Check(gun.Ready(0,out _)&&!gun.Known,"a weapon with no counter reading and no clicks was not ready");
        gun.Update(1,7);Check(gun.Known&&gun.Ready(1,out _)&&gun.Fires==0,"a first counter reading was taken as a shot");
        gun.Update(1.5,6);Check(gun.Fires==1,"a drop of one was not counted as a shot");
        Check(!gun.Ready(1.7,out gunWhy)&&gunWhy.StartsWith("cooling")&&gun.Ready(2.2,out _),"cooldown after a shot did not hold then release");
        gun.Update(3,7);Check(gun.Fires==1&&!gun.Ready(3.3,out gunWhy)&&gunWhy=="reloading"&&gun.Ready(3.7,out _),"a rise in the counter was not treated as a reload");
        gun.Update(4,2);Check(gun.Fires==1,"a drop of five (weapon swap) was counted as a shot");
        gun.Update(5,null);gun.Update(6,1);Check(gun.Fires==2&&gun.Known,"an unreadable counter lost the previous value");
        gun.Update(7,0);Check(!gun.Ready(20,out gunWhy)&&gunWhy=="empty","an empty magazine was ready");
        var blind=new RageWeapon();blind.Clicked(10,true);
        Check(!blind.Ready(10.5,out _)&&blind.Ready(11,out _),"with no counter the weapon was not paced by its last click");
        var dud=new RageWeapon();dud.Resolve(false,1);
        Check(Math.Abs(dud.Gap-(RageWeapon.InitialGap*1.35+.05))<1e-9,"a dud did not lengthen the weapon gap");
        var probe=new RageWeapon();probe.Update(0,5);probe.Update(1,4);probe.Clicked(1.65,true);probe.Resolve(true,1);
        Check(Math.Abs(probe.Gap-RageWeapon.InitialGap*.92)<1e-9,"a clean shot at the boundary did not shorten the gap");
        var lazy=new RageWeapon();lazy.Update(0,5);lazy.Update(1,4);lazy.Clicked(30,true);lazy.Resolve(true,1);
        Check(lazy.Gap==RageWeapon.InitialGap,"a shot long after the last one shortened the gap");
        var retried=new RageWeapon();retried.Resolve(true,3);
        Check(Math.Abs(retried.Gap-(RageWeapon.InitialGap+.05))<1e-9,"a shot that needed retries did not lengthen the gap");
        var floor=new RageWeapon();for(int i=0;i<200;i++)floor.Resolve(false,1);
        Check(floor.Gap==RageWeapon.MaximumGap,"the weapon gap grew without a ceiling");
        // Latency window: measured, scaled, clamped; junk is dropped.
        var lat=new RageLatency(3);
        Check(lat.Window(.6,.35,1.2,1.7)==.6,"an empty latency record did not give the initial window");
        lat.Add(.2);lat.Add(double.NaN);lat.Add(-1);lat.Add(9);
        Check(lat.Count==1&&Math.Abs(lat.Window(.6,.35,1.2,1.7)-.35)<1e-9,"latency record kept junk or did not clamp to the floor");
        lat.Add(.1);lat.Add(.3);lat.Add(.25);
        Check(lat.Count==3&&Math.Abs(lat.Max-.3)<1e-9&&Math.Abs(lat.Window(.6,.35,1.2,1.7)-.51)<1e-9,"latency record did not keep only the latest samples");
        lat.Add(2);Check(lat.Window(.6,.35,1.2,1.7)==1.2,"latency window had no ceiling");
        // Reach: starts clear of the head box, keeps an arm that hits, moves on after repeated fired misses.
        var reachArm=new RageReach();
        Check(reachArm.Distance==2f&&RageReach.Arms.Min()>=0&&RageReach.Arms[0]>1,"the first reach arm is not clear of the head box");
        Check(!reachArm.FiredNoHit(1)&&!reachArm.FiredNoHit(1)&&reachArm.FiredNoHit(1)&&reachArm.Distance==RageReach.Arms[1],"three fired misses on one target did not change the reach");
        Check(!reachArm.FiredNoHit(1)&&reachArm.FiredNoHit(2)&&reachArm.Distance==RageReach.Arms[2],"two fired misses on two targets did not change the reach");
        reachArm.FiredNoHit(1);reachArm.Hit();Check(!reachArm.FiredNoHit(1)&&!reachArm.FiredNoHit(1)&&reachArm.Distance==RageReach.Arms[2],"a hit did not reset the miss streak");
        // Target motion and foresight.
        var tm=new RageMotion();Vector3 tv=Vector3.Zero;
        for(int i=0;i<40;i++)tv=tm.Update(7,new Vector3(i*.8f,0,0),i*.04,Vector3.Zero);
        Check(Math.Abs(tv.X-20)<2&&Math.Abs(tv.Y)<.01f,"a target moving 20 studs/s was measured as "+tv);
        Check(tm.Update(7,new Vector3(31.2f,0,0),1.9,Vector3.Zero)==Vector3.Zero,"a target that stopped replicating for 0.2 s kept its velocity");
        tm.Update(8,Vector3.Zero,0,Vector3.Zero);
        Check(tm.Update(8,new Vector3(500,0,0),.05,Vector3.Zero)==Vector3.Zero,"a teleport was taken as a velocity");
        Check(tm.Update(9,Vector3.One,0,new Vector3(3,0,0))==new Vector3(3,0,0)&&tm.Update(9,Vector3.One,.01,new Vector3(float.NaN,0,0))==Vector3.Zero,"reported velocity was not preferred or a non-finite one was trusted");
        var fs=new RageForesight();
        Check(Math.Abs(fs.Seconds-.18)<1e-9&&fs.Offset(new Vector3(10,0,0)).X>1.79f&&fs.Offset(new Vector3(10,0,0)).X<1.81f,"foresight offset is wrong");
        Check(fs.Offset(new Vector3(500,0,0))==Vector3.Zero&&fs.Offset(new Vector3(float.NaN,0,0))==Vector3.Zero&&fs.Offset(new Vector3(200,0,0)).Length()<=RageForesight.MaxOffset+.001f,"foresight offset trusted a bad velocity or had no cap");
        fs.Seed(.25);Check(Math.Abs(fs.Seconds-.24)<1e-9,"foresight was not seeded from the measured latency");
        fs.Seed(.06);Check(Math.Abs(fs.Seconds-.24)<1e-9,"foresight was seeded twice");
        Check(!fs.MovingMiss()&&fs.MovingMiss()&&Math.Abs(fs.Seconds-.12)<1e-9,"two moving misses did not move the foresight");
        fs.MovingMiss();fs.Hit();Check(!fs.MovingMiss(),"a hit did not reset the moving miss streak");
        Check(strikeDefaults.Text("rage.strike.lead")=="Auto","lead default is wrong");
        // Verified strike timing: no timer ends it once the click is out.
        var vs=new RageStrike();
        Check(vs.Verify(0,false,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.None&&vs.Verify(0,true,false,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.None,"verified strike began unarmed or without a target");
        Check(vs.Verify(1,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Strike&&vs.Active,"verified strike did not begin");
        Check(vs.Verify(1.02,true,true,true,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Hold,"verified strike clicked before the arrive wait");
        Check(vs.Verify(1.06,true,true,true,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Click&&vs.Clicked&&vs.Shots==1,"verified strike did not click once aligned");
        Check(vs.Verify(1.2,true,true,true,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Hold,"verified strike clicked again before the retry spacing");
        Check(vs.Verify(1.22,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Hold,"verified strike retried while the camera was off the target");
        Check(vs.Verify(1.23,true,true,true,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Click&&vs.Shots==2,"verified strike did not retry a click that never fired");
        Check(vs.Verify(1.5,true,true,true,8,.05,.06,true,true,false,.15,.5,1.2)==StrikeAction.Hold&&vs.Verify(1.7,true,true,true,8,.05,.06,true,true,false,.15,.5,1.2)==StrikeAction.Hold,"verified strike left before the hit window ended");
        Check(vs.Verify(1.74,true,true,true,8,.05,.06,true,true,false,.15,.5,1.2)==StrikeAction.Away&&vs.Away,"verified strike did not leave when the hit window ran out");
        Check(vs.Verify(1.78,true,true,true,8,.05,.06,true,true,false,.15,.5,1.2)==StrikeAction.Hold&&vs.Verify(1.81,true,true,true,8,.05,.06,true,true,false,.15,.5,1.2)==StrikeAction.Home&&!vs.Active,"verified strike did not return home after the safe wait");
        var vh=new RageStrike();vh.Verify(5,true,true,false,8,0,.06,false,false,false,.15,.5,1.2);vh.Verify(5.01,true,true,true,8,0,.06,false,false,false,.15,.5,1.2);
        Check(vh.Verify(5.1,true,true,true,8,0,.06,false,true,true,.15,.5,1.2)==StrikeAction.Home&&!vh.Active,"verified strike did not leave on a confirmed hit");
        var vd=new RageStrike();vd.Verify(7,true,true,false,8,0,.06,true,false,false,.15,.5,1.2);vd.Verify(7.01,true,true,true,8,0,.06,true,false,false,.15,.5,1.2);
        Check(vd.Verify(7.6,true,true,true,8,0,.06,true,false,false,.15,.5,1.2)==StrikeAction.Click&&vd.Verify(8.3,true,true,true,8,0,.06,true,false,false,.15,.5,1.2)==StrikeAction.Away,"verified strike did not give up on a weapon that never fired once the stay ran out");
        var vl=new RageStrike();vl.Verify(9,true,true,false,8,0,.06,false,false,false,.15,.5,1.2);vl.Verify(9.01,true,true,true,8,0,.06,false,false,false,.15,.5,1.2);
        Check(vl.Verify(9.05,true,false,true,8,0,.06,false,true,false,.15,.5,1.2)==StrikeAction.Home,"verified strike waited on a target that vanished after the shot");
        var vu=new RageStrike();vu.Verify(11,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2);
        Check(vu.Verify(11.7,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Home&&!vu.Clicked,"verified strike never gave up on an unaligned camera");
        Check(vu.Verify(11.8,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.None&&vu.Verify(11.95,true,true,false,8,.05,.06,true,false,false,.15,.5,1.2)==StrikeAction.Strike,"an aborted verified strike skipped its cooldown");
        Check(AmmoReader.Parse("13"," 91")==new AmmoReader.Ammo(13,91)&&AmmoReader.Parse("0","0")==new AmmoReader.Ammo(0,0)&&AmmoReader.Parse("","")==null&&AmmoReader.Parse("x","5")==null&&AmmoReader.Parse("-1","5")==null&&AmmoReader.Parse("6","")==new AmmoReader.Ammo(6,-1),"ammo text was parsed wrong");
        // Mouse Lock: turn-around direction, head-sized tolerance and the on-target test.
        Check(RageMouseLock.TurnError(Vector3.UnitX,new Vector3(3,0,5)).X>0&&RageMouseLock.TurnError(Vector3.UnitX,new Vector3(-3,0,5)).X<0,"rage turn-around pushed the wrong way");
        Check(RageMouseLock.Tolerance(new Vector2(500,400),new Vector2(500,380))==16&&RageMouseLock.Tolerance(new Vector2(500,400),new Vector2(500,399))==RageMouseLock.MinimumTolerance&&RageMouseLock.Tolerance(new Vector2(500,400),new Vector2(500,100))==RageMouseLock.MaximumTolerance&&RageMouseLock.Tolerance(default,null)==RageMouseLock.FallbackTolerance,"rage tolerance is not head sized and bounded");
        Check(RageMouseLock.OnTarget(new Vector2(3,4),6)&&!RageMouseLock.OnTarget(new Vector2(30,40),6)&&!RageMouseLock.OnTarget(new Vector2(float.NaN,0),6),"rage on-target test is wrong");
        var lockControl=new MouseAimController();int totalX=0;Vector2 lockError=new(300,-120);
        for(int tick=0;tick<12;tick++){var (mx,my)=lockControl.Step(7,lockError,tick*MouseAimController.Interval,0,"Instant");totalX+=mx;lockError-=new Vector2(mx,my)*MouseAimController.InitialGain;}
        Check(totalX>0&&lockError.Length()<20,"instant lock did not converge on a stationary target");
        Check(new ControlSettings(new Dictionary<string,string>()).Text("rage.method")=="Mouse Lock","rage method default is not Mouse Lock");
        // Aim confirmation and retry: the click needs the camera on the target; a held click may ask again inside its window.
        var eye=new Vector3(0,0,0);var onTarget=Rotation9.LookAt(eye,new Vector3(0,0,-20));
        Check(RageAim.Aligned(onTarget,eye,new Vector3(0,0,-20),2)&&RageAim.Aligned(onTarget,eye,new Vector3(.5f,0,-20),2),"aim confirmation rejected an aligned camera");
        Check(!RageAim.Aligned(onTarget,eye,new Vector3(5,0,-20),2)&&!RageAim.Aligned(onTarget,eye,eye,2)&&!RageAim.Aligned(new Rotation9{M13=float.NaN},eye,new Vector3(0,0,-20),2),"aim confirmation accepted a camera that is off target");
        var retry=new RageController();retry.Step(1,true,true,8,.055);
        Check(retry.Step(1.013,true,true,8,.055).Fire,"retry setup did not fire");
        retry.Retry();Check(retry.Step(1.02,true,true,8,.055).Fire&&!retry.Step(1.025,true,true,8,.055).Fire,"a held click could not retry exactly once inside its window");
        var idleRetry=new RageController();idleRetry.Retry();Check(!idleRetry.Active,"retry woke an idle controller");
        // Safety teleport: hide point is straight above home, clamped, and refused for a non-finite start.
        var home=new Vector3(10,5,-20);
        Check(RageSafety.HidePoint(home,250)==new Vector3(10,255,-20),"safety hide point is not straight above home");
        Check(RageSafety.HidePoint(home,5000)==new Vector3(10,5005,-20)&&RageSafety.HidePoint(home,500000)==new Vector3(10,50005,-20)&&RageSafety.HidePoint(home,-3)==new Vector3(10,55,-20),"safety height was not clamped");
        Check(RageSafety.HidePoint(new Vector3(float.NaN,0,0),250)==null&&RageSafety.HidePoint(home,double.NaN)==null,"safety accepted a non-finite input");
        var safeDefaults=new ControlSettings(new Dictionary<string,string>());
        Check(!safeDefaults.Toggle("rage.safe")&&safeDefaults.Number("rage.safe.height")==5000&&safeDefaults.Text("rage.gate")=="Clear Line","safety or gate defaults changed");
        // Settings: Hit Scan and Cursor exist, defaults keep the old behaviour, an old profile value still loads.
        var rageDefaults=new ControlSettings(new Dictionary<string,string>());
        Check(rageDefaults.Text("rage.bone")=="Head"&&rageDefaults.Text("rage.cursor")=="Center"&&!rageDefaults.Toggle("rage.predict"),"rage defaults changed");
        Check(new ControlSettings(new Dictionary<string,string>{["rage.bone"]="Hit Scan",["rage.cursor"]="Leave"}).Text("rage.bone")=="Hit Scan","rage Hit Scan bone was normalized away");
        Check(new ControlSettings(new Dictionary<string,string>{["rage.bone"]="Nearest"}).Text("rage.bone")=="Head","an unknown rage bone was kept");
        // Key modes: Always ignores the key, Toggle flips on each press edge and ignores held state, Hold follows the key.
        var keyMode=new KeyActivation();
        Check(keyMode.Update("Always",false,false)&&keyMode.Update("Always",true,true),"Always mode depended on the key");
        Check(!keyMode.Update("Hold",false,false)&&keyMode.Update("Hold",true,false)&&!keyMode.Update("Hold",false,false),"Hold mode did not follow the key");
        var latch=new KeyActivation();
        Check(!latch.Update("Toggle",false,false)&&latch.Update("Toggle",true,true)&&latch.Update("Toggle",false,false)&&latch.Update("Toggle",true,false),"Toggle mode did not latch on a press edge");
        Check(!latch.Update("Toggle",false,true)&&!latch.Update("Toggle",false,false),"Toggle mode did not release on the second press");
        latch.Update("Toggle",true,true);latch.Reset();Check(!latch.Update("Toggle",false,false),"Reset left the toggle latched");
        Check(!new KeyActivation().Update("Bogus",false,true)&&new KeyActivation().Update("Bogus",true,false),"an unknown mode did not fall back to Hold");
        var defaults=ControlCatalog.Normalize(new Dictionary<string,string>());
        Check(defaults["aim.key.mode"]=="Hold"&&defaults["move.fly.mode"]=="Toggle"&&defaults["world.free.mode"]=="Toggle"&&defaults["silent.key.mode"]=="Hold"&&defaults["trigger.key.mode"]=="Hold","key mode defaults changed");
        Check(ControlCatalog.Normalize(new Dictionary<string,string>{["aim.key.mode"]="always"})["aim.key.mode"]=="Always"&&ControlCatalog.Normalize(new Dictionary<string,string>{["aim.key.mode"]="x"})["aim.key.mode"]=="Hold","key mode normalisation failed");
        Console.WriteLine("PASS: silent-aim selection honours FOV, team, health, behind-camera, viewport, bone, mode, filter, prediction and non-finite input");
    }
}
