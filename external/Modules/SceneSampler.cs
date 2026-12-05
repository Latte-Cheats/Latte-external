using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Latte.Modules;

internal sealed class SceneSampler : IDisposable
{
    readonly Func<GameFrame,int,double,CancellationToken,SceneSnapshot> capture;
    CancellationTokenSource? cancellation;
    Task<SceneSnapshot>? pending;
    SceneSnapshot? latest;
    double next;
    internal string Status {get;private set;}="Scene scan pending";
    internal SceneSampler(Func<GameFrame,int,double,CancellationToken,SceneSnapshot>? capture=null)=>this.capture=capture??Capture;
    static SceneSnapshot Capture(GameFrame frame,int processId,double now,CancellationToken token)
    {
        using var memory=new ProcessMemory(Process.GetProcessById(processId));
        var reader=new GameReader(memory);
        if(!reader.StillCurrent(frame))throw new InvalidOperationException("Scene identity changed before capture");
        var scene=new SceneReader(memory).Read(frame,now,token);
        if(!reader.StillCurrent(frame))throw new InvalidOperationException("Scene identity changed during capture");
        return scene;
    }
    internal SceneSnapshot? Update(GameFrame frame,int processId,double now)
    {
        if(pending?.IsCompleted==true)
        {
            try{latest=pending.GetAwaiter().GetResult();Status=latest.Complete?"Scene ready (part bounds; Terrain unsupported)":"Scene incomplete: "+latest.Diagnostic;}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException or OperationCanceledException or ArgumentException)
            {latest=null;Status="Scene unavailable: "+e.Message;}
            finally{pending=null;cancellation?.Dispose();cancellation=null;}
        }
        if(pending==null&&now>=next)
        {
            next=now+.12;cancellation=new();var token=cancellation.Token;
            pending=Task.Run(()=>capture(frame,processId,now,token),token);
        }
        return latest?.Fresh(frame,now)==true?latest:null;
    }
    public void Dispose()
    {
        cancellation?.Cancel();
        // The worker owns its process handle. It can finish without blocking the UI thread.
        if(pending!=null)
        {
            var source=cancellation;
            _=pending.ContinueWith(t=>{_ = t.Exception;source?.Dispose();},TaskScheduler.Default);
        }
        else cancellation?.Dispose();
        cancellation=null;pending=null;latest=null;next=0;Status="Scene scan pending";
    }
}
