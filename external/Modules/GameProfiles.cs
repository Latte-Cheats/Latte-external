using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

namespace Latte.Modules;

internal sealed class GameProfiles
{
    readonly string folder;
    internal string? LastLoadWarning {get;private set;}
    internal GameProfiles(string folder)=>this.folder=folder;
    internal bool Any=>Directory.Exists(folder)&&Directory.EnumerateFiles(folder,"*.json").Any();
    internal bool Exists(ulong place)=>place!=0&&File.Exists(PathFor(place));
    string PathFor(ulong place)=>place==0?throw new ArgumentException("A game profile requires a positive PlaceId"):Path.Combine(folder,place.ToString(System.Globalization.CultureInfo.InvariantCulture)+".json");
    internal Dictionary<string,string> Load(ulong place,IReadOnlyDictionary<string,string> defaults)
    {
        var path=PathFor(place);
        LastLoadWarning=null;
        if(!File.Exists(path))return ControlCatalog.Normalize(defaults);
        try{return ControlCatalog.Normalize(JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))??throw new JsonException("Empty game profile"));}
        catch(JsonException){File.Copy(path,path+".corrupt-"+Guid.NewGuid().ToString("N"));LastLoadWarning="Damaged game profile backed up; features reset off";return ControlCatalog.AllOff(defaults);}
    }
    internal void Save(ulong place,IReadOnlyDictionary<string,string> values)
    {
        var path=PathFor(place);Directory.CreateDirectory(folder);var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(ControlCatalog.Normalize(values),new JsonSerializerOptions{WriteIndented=true}));File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

// Reads only build metadata, DataModel identity and PlaceId, even with every
// gameplay feature off. It never reads an account/session or writes to Roblox.
internal sealed class GameContextMonitor : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly Task worker;
    internal GameContextMonitor(Action<ulong> changed)
    {
        worker=Task.Run(async()=>
        {
            ulong previous=0;
            try
            {
                while(!stop.IsCancellationRequested)
                {
                    ulong place=0;
                    foreach(var process in Process.GetProcessesByName("RobloxPlayerBeta"))
                    {
                        try
                        {
                            using var memory=new ProcessMemory(process);var model=new GameReader(memory).Model();
                            if(ProcessMemory.Valid(model)&&memory.Class(model)=="DataModel")place=memory.Read<ulong>(model+GameLayout.PlaceId);
                        }
                        catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
                        finally{process.Dispose();}
                        if(place!=0)break;
                    }
                    if(place!=previous&&!stop.IsCancellationRequested){previous=place;changed(place);}
                    await Task.Delay(500,stop.Token);
                }
            }
            catch(OperationCanceledException){}
        });
    }
    public void Dispose(){stop.Cancel();try{worker.GetAwaiter().GetResult();}finally{stop.Dispose();}}
}
