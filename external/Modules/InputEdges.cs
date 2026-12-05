using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Latte.Modules;

internal sealed class InputEdgeState
{
    readonly object gate=new();
    readonly HashSet<int> down=new(),pending=new(),frame=new();
    internal void Down(int key){lock(gate)if(down.Add(key))pending.Add(key);}
    internal void Up(int key){lock(gate)down.Remove(key);}
    internal void BeginFrame(){lock(gate){frame.Clear();frame.UnionWith(pending);pending.Clear();}}
    internal bool Pressed(int key){lock(gate)return frame.Contains(key);}
    internal void Reset(){lock(gate){down.Clear();pending.Clear();frame.Clear();}}
}

// Desktop event capture only: callbacks execute in Latte and always pass input onward.
// Only configured action keys are retained, and only while the selected game has focus.
internal sealed class InputEdges : IDisposable
{
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    readonly Hook keyboardCallback,mouseCallback;
    readonly Func<bool> active;
    readonly InputEdgeState state=new();
    readonly ManualResetEventSlim ready=new();
    volatile int[] wanted=Array.Empty<int>();
    Thread? thread;
    Dispatcher? dispatcher;
    Exception? failure;
    IntPtr keyboard,mouse;
    volatile bool running;
    int physicalLeft;
    internal bool LeftPhysicalDown=>Volatile.Read(ref physicalLeft)!=0;
    internal bool Running=>running;
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookExW(int kind,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandleW(string? name);
    internal InputEdges(Func<bool> active){this.active=active;keyboardCallback=Keyboard;mouseCallback=Mouse;}
    internal void Configure(int[] keys){wanted=keys;state.Reset();}
    internal void Start()
    {
        if(thread!=null)return;
        thread=new Thread(()=>
        {
            try
            {
                dispatcher=Dispatcher.CurrentDispatcher;
                Volatile.Write(ref physicalLeft,(GetAsyncKeyState(1)&0x8000)!=0?1:0);
                keyboard=SetWindowsHookExW(13,keyboardCallback,GetModuleHandleW(null),0);
                mouse=SetWindowsHookExW(14,mouseCallback,GetModuleHandleW(null),0);
                if(keyboard==IntPtr.Zero||mouse==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastPInvokeError());
                running=true;ready.Set();Dispatcher.Run();
            }
            catch(Exception e){failure=e;ready.Set();}
            finally{running=false;if(keyboard!=IntPtr.Zero)UnhookWindowsHookEx(keyboard);if(mouse!=IntPtr.Zero)UnhookWindowsHookEx(mouse);keyboard=mouse=IntPtr.Zero;}
        }){IsBackground=true,Name="Latte action keys"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        ready.Wait();
        if(failure!=null)throw new InvalidOperationException("Action-key event capture unavailable",failure);
    }
    void Record(int key,bool down)
    {
        if(key==0||Array.IndexOf(wanted,key)<0)return;
        if(!down)state.Up(key);else if(active())state.Down(key);
    }
    IntPtr Keyboard(int code,IntPtr message,IntPtr data)
    {
        if(code>=0)
            try
            {
                int kind=message.ToInt32();
                if(kind is 0x100 or 0x104 or 0x101 or 0x105)Record(Marshal.ReadInt32(data),kind is 0x100 or 0x104);
            }
            catch(Exception){}
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    IntPtr Mouse(int code,IntPtr message,IntPtr data)
    {
        if(code>=0)
            try
            {
                int kind=message.ToInt32();
                int key=kind switch{0x201 or 0x202=>1,0x204 or 0x205=>2,0x207 or 0x208=>4,
                    0x20b or 0x20c=>(Marshal.ReadInt32(data,8)>>16) switch{1=>5,2=>6,_=>0},_=>0};
                if(key==1&&(Marshal.ReadInt32(data,12)&1)==0)Volatile.Write(ref physicalLeft,kind==0x201?1:0);
                Record(key,kind is 0x201 or 0x204 or 0x207 or 0x20b);
            }
            catch(Exception){}
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    internal void BeginFrame()=>state.BeginFrame();
    internal bool Pressed(int key)=>state.Pressed(key);
    internal void Reset()=>state.Reset();
    public void Dispose()
    {
        dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
        if(thread!=null&&thread!=Thread.CurrentThread)thread.Join(1000);
        if(thread?.IsAlive!=true)ready.Dispose();
        thread=null;state.Reset();
    }
}
