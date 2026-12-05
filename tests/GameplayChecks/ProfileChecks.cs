using Latte.Modules;
using System.IO;

internal static class ProfileChecks
{
    internal static void Run()
    {
        var folder=Path.Combine(Path.GetTempPath(),"latte-profiles-"+Guid.NewGuid().ToString("N"));
        var profiles=new GameProfiles(folder);var defaults=ControlCatalog.Normalize(new Dictionary<string,string>());
        if(profiles.Any)throw new Exception("New profile directory is not empty");
        var first=new Dictionary<string,string>(defaults){["move.enabled"]="True",["move.flight"]="True",["move.fly"]="G",["aim.fov"]="175"};
        profiles.Save(123,first);profiles.Save(456,defaults);
        var restarted=new GameProfiles(folder);
        var saved=restarted.Load(123,defaults);var other=restarted.Load(456,first);
        if(saved["move.enabled"]!="True"||saved["move.flight"]!="True"||saved["move.fly"]!="G"||saved["aim.fov"]!="175"||other["move.flight"]!="False")throw new Exception("Per-game settings isolation/restart failed");
        profiles.Save(123,new Dictionary<string,string>(saved){["move.flight"]="False"});
        if(profiles.Load(123,defaults)["move.flight"]!="False")throw new Exception("Disabled feature did not persist");
        File.WriteAllText(Path.Combine(folder,"123.json"),"broken json");
        if(profiles.Load(123,first)["move.flight"]!="False"||!Directory.EnumerateFiles(folder,"*.corrupt-*").Any())throw new Exception("Corrupt profile did not fail closed with a backup");
        if(Directory.EnumerateFiles(folder,"*.tmp").Any())throw new Exception("Temporary game profile was left behind");
        Console.WriteLine("PASS: per-game profiles survive restart, isolate games, preserve bindings/values, save disabled states, and back up corruption");
        // Only files created by this check; no recursive deletion or user data.
        foreach(var file in Directory.EnumerateFiles(folder))File.Delete(file);Directory.Delete(folder);
    }
}
