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
        Check(SilentTargeting.Choose(Frame(split),1000,800,Options("Closest","Head"),OnlyTorso,null)==null,"Closest ignored the accept filter on its only bone");
        var scan=SilentTargeting.Choose(Frame(split),1000,800,Options("Hit Scan","Head"),OnlyTorso,null);
        Check(scan!=null&&Math.Abs(scan.World.Y-torso.Y)<.001f,"Hit Scan did not fall back to the accepted torso point");
        var randomHead=SilentTargeting.Choose(Frame(split),1000,800,Options("Closest","Random",roll:.1),null,null);
        var randomTorso=SilentTargeting.Choose(Frame(split),1000,800,Options("Closest","Random",roll:.9),null,null);
        Check(randomHead!=null&&randomTorso!=null&&randomHead.World.Y>randomTorso.World.Y,"Random bone did not follow its roll");

        // Prediction offsets the aimed world point by the supplied lead.
        var led=SilentTargeting.Choose(Frame(Make(9,new Vector3(0,0,10))),1000,800,Options(radius:9000),null,a=>new Vector3(1,0,0));
        Check(led!=null&&Math.Abs(led.World.X-1)<.001f&&led.Screen.X>500,"prediction lead was not applied to the aim point");
        Check(SilentTargeting.Choose(Frame(Make(10,new Vector3(0,0,10))),1000,800,Options(radius:9000),null,a=>new Vector3(float.NaN,0,0))==null,"a non-finite lead was accepted");
        Console.WriteLine("PASS: silent-aim selection honours FOV, team, health, behind-camera, viewport, bone, mode, filter, prediction and non-finite input");
    }
}
