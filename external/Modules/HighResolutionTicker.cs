using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Latte.Modules;

internal sealed class HighResolutionTicker : IDisposable
{
    sealed class TimerWait : WaitHandle
    {
        internal TimerWait(IntPtr handle)=>SafeWaitHandle=new SafeWaitHandle(handle,true);
    }
    readonly TimerWait timer;
    readonly ManualResetEvent stop=new(false);
    readonly Thread thread;
    bool disposed;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateWaitableTimerExW(IntPtr attributes,string? name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetWaitableTimerEx(SafeWaitHandle timer,in long dueTime,int period,IntPtr callback,IntPtr argument,IntPtr wake,uint tolerance);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool CancelWaitableTimer(SafeWaitHandle timer);
    internal HighResolutionTicker(Action tick)
    {
        var handle=CreateWaitableTimerExW(IntPtr.Zero,null,2,0x100002); // SYNCHRONIZE | TIMER_MODIFY_STATE
        if(handle==IntPtr.Zero){stop.Dispose();throw new Win32Exception(Marshal.GetLastPInvokeError());}
        timer=new TimerWait(handle);
        thread=new Thread(()=>
        {
            var waits=new WaitHandle[]{stop,timer};
            while(WaitHandle.WaitAny(waits)==1)tick();
        }){IsBackground=true,Name="Latte frame clock"};
        thread.Start();
    }
    internal void SetEnabled(bool enabled)
    {
        if(disposed)return;
        if(enabled)
        {
            long due=-40_000;
            if(!SetWaitableTimerEx(timer.SafeWaitHandle,in due,4,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,0))throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        else if(!CancelWaitableTimer(timer.SafeWaitHandle))throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;stop.Set();thread.Join();timer.Dispose();stop.Dispose();
    }
}
