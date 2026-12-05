using System;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Latte.Modules;

internal sealed class RawMouse : IDisposable
{
    HwndSource? source;
    Vector2 delta;
    [StructLayout(LayoutKind.Sequential)]struct Device{internal ushort Page,Usage;internal uint Flags;internal IntPtr Target;}
    [StructLayout(LayoutKind.Sequential)]struct Header{internal uint Type,Size;internal IntPtr Device,Parameter;}
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
    [DllImport("user32.dll",SetLastError=true)]static extern uint GetRawInputData(IntPtr input,uint command,[Out]byte[]? data,ref uint size,uint headerSize);
    internal void Start()
    {
        if(source!=null)return;
        source=new HwndSource(new HwndSourceParameters("Latte relative mouse"){ParentWindow=new IntPtr(-3),WindowStyle=0,Width=0,Height=0});
        source.AddHook(Message);
        if(!RegisterRawInputDevices(new[]{new Device{Page=1,Usage=2,Flags=0x100,Target=source.Handle}},1,(uint)Marshal.SizeOf<Device>()))
        {int error=Marshal.GetLastPInvokeError();source.Dispose();source=null;throw new Win32Exception(error,"Free camera raw mouse registration failed");}
    }
    IntPtr Message(IntPtr window,int message,IntPtr w,IntPtr l,ref bool handled)
    {
        if(message!=0xff)return IntPtr.Zero;
        uint size=0,header=(uint)Marshal.SizeOf<Header>();
        if(GetRawInputData(l,0x10000003,null,ref size,header)!=0||size<header+24||size>4096)return IntPtr.Zero;
        var data=new byte[size];
        if(GetRawInputData(l,0x10000003,data,ref size,header)!=size)return IntPtr.Zero;
        if(TryDelta(data,(int)header,out var movement))delta=Vector2.Clamp(delta+movement,new Vector2(-10000),new Vector2(10000));
        // Leave WM_INPUT unhandled so DefWindowProc can perform its required cleanup.
        return IntPtr.Zero;
    }
    internal static bool TryDelta(byte[] data,int header,out Vector2 movement)
    {
        movement=default;
        if(header is not (16 or 24)||data.Length<header+24||BitConverter.ToUInt32(data,0)!=0||(BitConverter.ToUInt16(data,header)&1)!=0)return false;
        movement=new(BitConverter.ToInt32(data,header+12),BitConverter.ToInt32(data,header+16));return true;
    }
    internal Vector2 Consume(){var value=delta;delta=default;return value;}
    public void Dispose()
    {
        if(source==null)return;
        RegisterRawInputDevices(new[]{new Device{Page=1,Usage=2,Flags=1}},1,(uint)Marshal.SizeOf<Device>());
        source.RemoveHook(Message);source.Dispose();source=null;delta=default;
    }
}
