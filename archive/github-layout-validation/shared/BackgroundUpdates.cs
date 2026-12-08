using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
namespace LatteLicensing;
public static class BackgroundUpdates{
 public static bool ShouldForce(string current,AutoUpdate.Offer offer)=>offer.Mandatory&&AutoUpdate.Newer(current,offer.Version);
 public static DispatcherTimer Start(string product,Func<Task>? before=null,Func<bool>? ready=null){bool running=false;var timer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(10)};timer.Tick+=async(_,_)=>{if(running||(ready!=null&&!ready()))return;running=true;try{var offer=await AutoUpdate.Check(product);if(offer is null||!offer.Mandatory)return;timer.Stop();if(before!=null)await before();UpdateScreen.Run(product);Application.Current.Shutdown();}catch(Exception e){System.Diagnostics.Debug.WriteLine(e.Message);}finally{running=false;}};timer.Start();return timer;}
}
