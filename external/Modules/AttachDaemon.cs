using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Latte.Modules;

// Headless daemon: started by the UI on first launch, parked under HKCU\...\Run so it comes back at every Windows
// login. Runs a pre-attach race watcher for Latte's whole session. When it catches Roblox, it writes its own PID and
// the raw handle value into a state file. The UI reads the state and DuplicateHandle's that raw value out of the
// daemon's handle table into its own. End result: the UI never calls OpenProcess on Roblox, so launch order no
// longer matters — the daemon has already been running since login and has the handle parked.
internal static class AttachDaemon
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue="LatteAttachDaemon";
    const string MutexName=@"Local\LatteAttachDaemon";
    internal static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Latte");
    internal static string StateFile=>Path.Combine(Folder,"attach.state");

    static readonly string[] RobloxProcessNames={"RobloxPlayerBeta","Roblox","Windows10Universal","RobloxPlayerLauncher"};

    [DllImport("kernel32.dll",SetLastError=true)]static extern SafeProcessHandle OpenProcess(uint rights,bool inherit,int id);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool DuplicateHandle(IntPtr source,IntPtr sourceHandle,IntPtr target,out IntPtr targetHandle,uint access,bool inherit,uint options);
    [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();

    const uint PROCESS_DUP_HANDLE=0x0040;
    const uint DUPLICATE_SAME_ACCESS=0x0002;

    internal sealed record AttachState(int DaemonPid,int RobloxPid,ulong HandleValue,long CapturedAtUtcTicks);

    internal static void EnsureInstalledAndRunning()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            // Register under HKCU Run — per-user, no admin required. Overwrites older entries with the current exe
            // path so moving Latte updates the autostart automatically.
            using var key=Registry.CurrentUser.CreateSubKey(RunKey,true);
            if(key!=null)
            {
                var self=Environment.ProcessPath;
                if(!string.IsNullOrEmpty(self))
                {
                    var command="\""+self+"\" --daemon";
                    var existing=key.GetValue(RunValue) as string;
                    if(existing!=command)key.SetValue(RunValue,command,RegistryValueKind.String);
                }
            }
            // Start it now if it's not already running. The daemon's own single-instance mutex blocks duplicates, so
            // calling this every launch is safe.
            if(!IsDaemonRunning())
            {
                var self=Environment.ProcessPath;
                if(string.IsNullOrEmpty(self))return;
                var info=new ProcessStartInfo{FileName=self,Arguments="--daemon",UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
                Process.Start(info);
            }
        }
        catch{}
    }

    static bool IsDaemonRunning()
    {
        try{using var m=new Mutex(false,MutexName,out _);return !m.WaitOne(0,false);}
        catch{return false;}
        finally{try{using var m=new Mutex(false,MutexName,out _);if(m.WaitOne(0,false))m.ReleaseMutex();}catch{}}
    }

    internal static void RunUntilExit()
    {
        using var mutex=new Mutex(true,MutexName,out var first);
        if(!first)return;
        Directory.CreateDirectory(Folder);
        try{File.AppendAllText(Path.Combine(Folder,"daemon.log"),$"[{DateTime.UtcNow:O}] daemon up pid={Environment.ProcessId}\n");}catch{}

        var heldPids=new System.Collections.Generic.Dictionary<int,SafeProcessHandle>();
        var lastState=(int)0;
        var raceStop=false;
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{raceStop=true;ClearState();};
        Console.CancelKeyPress+=(_,e)=>{raceStop=true;ClearState();e.Cancel=false;};

        while(!raceStop)
        {
            try
            {
                var current=new System.Collections.Generic.HashSet<int>();
                foreach(var name in RobloxProcessNames)
                {
                    Process[] list;try{list=Process.GetProcessesByName(name);}catch{continue;}
                    foreach(var process in list)
                    {
                        current.Add(process.Id);
                        if(heldPids.ContainsKey(process.Id)){process.Dispose();continue;}
                        // Ask for PROCESS_QUERY_INFORMATION (0x400) + VM_READ (0x10) + VM_WRITE (0x20) + VM_OPERATION
                        // (0x8) + DUP_HANDLE (0x40) so the UI can duplicate a full read+write handle out of us.
                        var handle=OpenProcess(0x478,false,process.Id);
                        if(!handle.IsInvalid)
                        {
                            heldPids[process.Id]=handle;
                            PublishState(process.Id,handle);
                            lastState=process.Id;
                        }
                        process.Dispose();
                    }
                }
                // Drop dead PIDs.
                var dead=new System.Collections.Generic.List<int>();
                foreach(var kv in heldPids)if(!current.Contains(kv.Key))dead.Add(kv.Key);
                foreach(var pid in dead){heldPids[pid].Dispose();heldPids.Remove(pid);if(lastState==pid){ClearState();lastState=0;}}
                // If the published state's PID vanished, pick any other held PID (or clear).
                if(lastState==0&&heldPids.Count>0)
                {
                    foreach(var kv in heldPids){PublishState(kv.Key,kv.Value);lastState=kv.Key;break;}
                }
            }
            catch(Exception x){try{File.AppendAllText(Path.Combine(Folder,"daemon.log"),$"[{DateTime.UtcNow:O}] loop error: {x.Message}\n");}catch{}}
            Thread.Sleep(50);
        }
        foreach(var kv in heldPids)kv.Value.Dispose();
    }

    static void PublishState(int robloxPid,SafeProcessHandle handle)
    {
        try
        {
            var state=new AttachState(Environment.ProcessId,robloxPid,(ulong)handle.DangerousGetHandle().ToInt64(),DateTime.UtcNow.Ticks);
            File.WriteAllText(StateFile,JsonSerializer.Serialize(state));
        }
        catch{}
    }

    static void ClearState()
    {
        try{if(File.Exists(StateFile))File.Delete(StateFile);}catch{}
    }

    // Called from the UI side. Returns a SafeProcessHandle duplicated out of the daemon, plus the Roblox PID. Returns
    // null if there's no daemon, the state file is stale, the daemon exited, or Roblox died.
    internal static (SafeProcessHandle Handle,int RobloxPid,int DaemonPid)? TryAcquireHandle()
    {
        try
        {
            if(!File.Exists(StateFile))return null;
            var text=File.ReadAllText(StateFile);
            var state=JsonSerializer.Deserialize<AttachState>(text);
            if(state==null)return null;
            // Daemon still alive?
            Process? daemonProc=null;
            try{daemonProc=Process.GetProcessById(state.DaemonPid);}catch{return null;}
            using(daemonProc){}
            // Roblox still alive?
            try{using var rb=Process.GetProcessById(state.RobloxPid);}
            catch{return null;}
            var daemon=OpenProcess(PROCESS_DUP_HANDLE,false,state.DaemonPid);
            if(daemon.IsInvalid)return null;
            try
            {
                if(!DuplicateHandle(daemon.DangerousGetHandle(),new IntPtr((long)state.HandleValue),GetCurrentProcess(),out var dup,0,false,DUPLICATE_SAME_ACCESS)||dup==IntPtr.Zero)return null;
                return (new SafeProcessHandle(dup,true),state.RobloxPid,state.DaemonPid);
            }
            finally{daemon.Dispose();}
        }
        catch{return null;}
    }
}
