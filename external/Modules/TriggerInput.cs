using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Latte.Modules;

// Delay and burst state is independent of Win32 input, so cancellation can be checked deterministically.
internal sealed class TriggerSequence
{
    ulong target;
    double due;
    int remaining;
    internal bool Step(ulong candidate,bool active,double now,double delay,int burst)
    {
        if(!active||candidate==0){Reset();return false;}
        if(candidate!=target){target=candidate;remaining=burst;due=now+delay;}
        if(now<due)return false;
        if(remaining==0){remaining=burst;due=now+Math.Max(delay,.05);return false;}
        remaining--;due=now+.05;return true;
    }
    internal void Reset(){target=0;remaining=0;due=0;}
}

internal static class TriggerInput
{
    [StructLayout(LayoutKind.Sequential)]internal struct Mouse
    {internal int X,Y;internal uint Data,Flags,Time;internal UIntPtr Extra;}
    [StructLayout(LayoutKind.Explicit)]internal struct Payload
    {[FieldOffset(0)]internal Mouse Mouse;[FieldOffset(0)]internal Keyboard Keyboard;}
    [StructLayout(LayoutKind.Sequential)]internal struct Keyboard
    {internal ushort VirtualKey,Scan;internal uint Flags,Time;internal UIntPtr Extra;}
    [StructLayout(LayoutKind.Sequential)]internal struct Input
    {internal uint Type;internal Payload Payload;}
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,Input[] inputs,int size);
    internal static ushort ScanCode(int key)
    {
        // Roblox KeyCode letters represent physical QWERTY keys, independent of desktop layout.
        foreach(var row in new[]{("QWERTYUIOP",0x10),("ASDFGHJKL",0x1e),("ZXCVBNM",0x2c),("1234567890",2)})
        {int index=row.Item1.IndexOf((char)key);if(index>=0)return (ushort)(row.Item2+index);}
        return key switch{8=>0x0e,9=>0x0f,13=>0x1c,27=>1,32=>0x39,_=>0};
    }
    internal static void Key(int key,bool down)
    {
        ushort scan=ScanCode(key);
        if(scan==0)throw new ArgumentException("Unsupported input key");
        uint flags=8u|(down?0u:2u);
        var input=new Input{Type=1,Payload=new Payload{Keyboard=new Keyboard{Scan=(ushort)scan,Flags=flags}}};
        if(SendInput(1,new[]{input},Marshal.SizeOf<Input>())!=1)throw new Win32Exception(Marshal.GetLastPInvokeError(),"Keyboard input was blocked");
    }
    internal static void Move(int x,int y)
    {
        var input=new Input{Payload=new Payload{Mouse=new Mouse{X=x,Y=y,Flags=1}}};
        if(SendInput(1,new[]{input},Marshal.SizeOf<Input>())!=1)throw new Win32Exception(Marshal.GetLastPInvokeError(),"Aim input was blocked");
    }
    internal static void Nudge()
    {
        var inputs=new[]{new Input{Payload=new Payload{Mouse=new Mouse{X=1,Flags=1}}},new Input{Payload=new Payload{Mouse=new Mouse{X=-1,Flags=1}}}};
        if(SendInput(2,inputs,Marshal.SizeOf<Input>())!=2)throw new Win32Exception(Marshal.GetLastPInvokeError(),"Idle input was blocked");
    }
    internal static void Click()
    {
        var inputs=new[]{new Input{Payload=new Payload{Mouse=new Mouse{Flags=2}}},new Input{Payload=new Payload{Mouse=new Mouse{Flags=4}}}};
        uint sent=SendInput(2,inputs,Marshal.SizeOf<Input>());
        if(sent==2)return;
        int error=Marshal.GetLastPInvokeError();
        // A partial pair must never leave the desktop mouse button held down.
        if(sent==1)SendInput(1,new[]{inputs[1]},Marshal.SizeOf<Input>());
        throw new Win32Exception(error,"Trigger input was blocked or incomplete");
    }
    internal static void Button(bool down)
    {
        var input=new Input{Payload=new Payload{Mouse=new Mouse{Flags=down?2u:4u}}};
        if(SendInput(1,new[]{input},Marshal.SizeOf<Input>())!=1)throw new Win32Exception(Marshal.GetLastPInvokeError(),"Mouse input was blocked");
    }
}

internal sealed class TriggerPulse
{
    readonly Action<bool> emit;
    internal bool Held {get;private set;}
    double release;
    internal TriggerPulse(Action<bool> emit)=>this.emit=emit;
    internal void Tick(bool fire,bool physicalDown,double now,double hold=.025)
    {
        if(Held&&(now>=release||physicalDown))Reset(physicalDown);
        if(!fire||physicalDown||Held)return;
        Held=true;release=now+Math.Max(hold,.025);
        try{emit(true);}catch{try{Reset(false);}catch{}throw;}
    }
    internal void Reset(bool physicalDown)
    {
        if(!Held)return;
        if(!physicalDown)emit(false);
        Held=false;
    }
}
