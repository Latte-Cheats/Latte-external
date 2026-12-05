using System.Diagnostics;
using LatteLicensing;
using LatteLauncher;

public static class ReleaseFeedCheck
{
    // Explicit integration check: reuse the user's normal remembered session,
    // authorize through the launcher path, download and verify; do not install/run.
    public static async Task Run(string expected)
    {
        var api=new LicenseClient();await api.Restore();
        var app=await Installer.LatestRelease(api);
        if(app["version"]?.ToString()!=expected)throw new Exception("External update feed returned the wrong version");
        await Verify(new AutoUpdate.Offer(expected,app["sha256"]!.ToString(),app["url"]!.ToString(),app["size"]!.GetValue<long>()),"External");
        var launcher=await api.Request("/functions/v1/latte-updates",new{product="launcher",current="0.0.0"});
        if(launcher["configured"]?.GetValue<bool>()!=true||launcher["version"]?.ToString()!=expected)throw new Exception("Launcher update feed returned the wrong version");
        await Verify(new AutoUpdate.Offer(expected,launcher["sha256"]!.ToString(),launcher["url"]!.ToString(),launcher["size"]!.GetValue<long>()),"Launcher");
    }
    static async Task Verify(AutoUpdate.Offer offer,string product)
    {
        var path=await AutoUpdate.Download(offer,new Progress<double>(_=>{}));
        string actual=FileVersionInfo.GetVersionInfo(path).FileVersion??"";
        if(AutoUpdate.Newer(actual,offer.Version)||AutoUpdate.Newer(offer.Version,actual))throw new Exception("Downloaded version metadata differs from the update feed");
        Console.WriteLine($"PASS: {product} feed, private download, exact size, SHA-256, and executable version {actual} ({offer.Size} bytes); not installed or launched");
    }
}
