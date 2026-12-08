using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using System.Text;

// Read-only capability check. No writes, memory scanning, privileges, or bypasses.
// Reads at most two executable-header bytes; never prints arbitrary process data.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("psapi.dll", SetLastError=true)]
    static extern bool EnumProcessModulesEx(SafeProcessHandle process, [Out] IntPtr[] modules, uint bytes, out uint needed, uint filter);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr address, [Out] byte[] buffer, nuint size, out nuint read);

    sealed record Result(string Target, int ProcessId, string Stage, bool Success, int WindowsError, string Detail);
    static Result Probe(Process process, string label)
    {
        using var handle=OpenProcess(0x0410,false,process.Id); // QUERY_INFORMATION | VM_READ
        if(handle.IsInvalid)return Failure("OpenProcess");
        var modules=new IntPtr[1];
        if(!EnumProcessModulesEx(handle,modules,(uint)IntPtr.Size,out var needed,3))return Failure("EnumerateImage");
        if(needed==0||modules[0]==IntPtr.Zero)return new(label,process.Id,"EnumerateImage",false,0,"No image address was returned");
        var header=new byte[2];
        if(!ReadProcessMemory(handle,modules[0],header,2,out var read))return Failure("ReadImageHeader");
        bool valid=read==2&&header[0]==0x4d&&header[1]==0x5a;
        if(valid&&label=="Roblox Player"&&Environment.GetCommandLineArgs().Contains("--layout"))
            CheckLayout(process,handle,modules[0]);
        return new(label,process.Id,"ReadImageHeader",valid,0,valid?"Two-byte executable header verified":"Read did not return the expected image header");
        Result Failure(string stage)
        {
            int error=Marshal.GetLastPInvokeError();
            return new(label,process.Id,stage,false,error,new Win32Exception(error).Message);
        }
    }

    static void CheckLayout(Process process,SafeProcessHandle handle,IntPtr image)
    {
        const string version="version-a6be0dc9d0dd480e";
        if(!(process.MainModule?.FileName.Contains(version,StringComparison.OrdinalIgnoreCase)??false))throw new InvalidOperationException("Client build is not pinned build");
        byte[] Bytes(ulong address,int size)
        {
            if(address<0x10000||address>0x7fffffffffff||size<1||size>4096)throw new InvalidOperationException("Invalid read bounds");
            var buffer=new byte[size];
            if(!ReadProcessMemory(handle,(IntPtr)address,buffer,(nuint)size,out var count)||count!=(nuint)size)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return buffer;
        }
        ulong Pointer(ulong address)=>BitConverter.ToUInt64(Bytes(address,8));
        string Text(ulong address)
        {
            var raw=Bytes(address,32);var length=BitConverter.ToUInt64(raw,16);var capacity=BitConverter.ToUInt64(raw,24);
            if(length>128||capacity<length||capacity>4096)throw new InvalidOperationException("Invalid string metadata");
            if(length==0)return "";
            var text=Encoding.UTF8.GetString(capacity>15?Bytes(BitConverter.ToUInt64(raw),checked((int)length)):raw.AsSpan(0,(int)length));
            if(text.Any(c=>char.IsControl(c)))throw new InvalidOperationException("Invalid string contents");
            return text;
        }
        string Name(ulong instance)=>Text(Pointer(instance+0x68));
        string Class(ulong instance)=>Text(Pointer(Pointer(instance+0x18)+8));
        var fake=Pointer((ulong)image.ToInt64()+0x8F64F10);
        var model=Pointer(fake+0x1f8);
        try
        {
            var visual=Pointer((ulong)image.ToInt64()+0x8a07518);
            var visualFake=Pointer(visual+0xaf0);
            var visualModel=Pointer(visualFake+0x1f8);
            Console.WriteLine(JsonSerializer.Serialize(new{Source="VisualEngine",Class=Class(visualModel),Name=Name(visualModel),Place=BitConverter.ToUInt64(Bytes(visualModel+0x1a0,8))}));
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){Console.WriteLine("VisualEngine model probe: "+e.Message);}
        var rootClass=Class(model);var rootName=Name(model);
        if(rootClass!="DataModel")throw new InvalidOperationException("Root class validation failed");
        var place=BitConverter.ToUInt64(Bytes(model+0x1a0,8));
        var children=Pointer(model+0x70);var begin=Pointer(children);var end=Pointer(children+8);
        if(end<begin||end-begin>16384||(end-begin)%16!=0)throw new InvalidOperationException("Invalid children vector");
        var classes=new List<string>();
        for(var cursor=begin;cursor<end;cursor+=16)
        {var child=Pointer(cursor);classes.Add(Class(child));}
        var evidence=new {Build=version,RootClass=rootClass,RootName=rootName,PlaceId=place,ChildCount=classes.Count,ServiceClasses=classes};
        var json=JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true});
        Console.WriteLine(json);File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"layout-validation.json"),json);
    }

    static int Main(string[] args)
    {
        var results=new List<Result>();
        using(var self=Process.GetCurrentProcess())results.Add(Probe(self,"self-control"));
        if(!results[0].Success){Write();return 1;}
        if(args.Contains("--self-test")){Write();return 0;}
        foreach(var name in new[]{"RobloxPlayerBeta","RobloxPlayer"})
            foreach(var process in Process.GetProcessesByName(name))
                using(process)
                    try{results.Add(Probe(process,"Roblox Player"));}
                    catch(Exception e)when(e is Win32Exception or InvalidOperationException)
                    {results.Add(new("Roblox Player",process.Id,"ProcessUnavailable",false,0,e.GetType().Name));}
        if(results.Count==1)results.Add(new("Roblox Player",0,"NotRunning",false,0,"No matching Player process"));
        Write();return results.Skip(1).All(x=>x.Success)?0:2;
        void Write()
        {
            string json=JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true});
            Console.WriteLine(json);
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"memory-access-results.json"),json);
        }
    }
}
