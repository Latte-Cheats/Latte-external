using Latte.Modules;

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
}
var source = new Dictionary<string, string> { ["aim.fov"] = "9999", ["move.speed"] = "NaN",
    ["esp.style"] = "invalid", ["aim.key"] = "XButton2", ["unknown"] = "ignored" };
var settings = new ControlSettings(source);
Check(settings.Number("aim.fov") == 250 && settings.Number("move.speed") == 1.25, "numeric limits and non-finite values");
Check(settings.Text("esp.style") == "Corner" && settings.Text("aim.key") == "Mouse 5", "choice fallback and mouse key normalization");
Check(ControlCatalog.All.Values.Where(d=>d.Kind==ControlKind.Toggle).All(d=>!settings.Toggle(d.Key)), "every toggle defaults off before visiting any page");
var legacy=ControlCatalog.All.Values.Where(d=>d.Kind==ControlKind.Toggle).ToDictionary(d=>d.Key,_=>"True");
legacy["aim.fov"]="135";legacy["move.fly"]="G";
var migrated=ControlCatalog.AllOff(legacy);
Check(ControlCatalog.All.Values.Where(d=>d.Kind==ControlKind.Toggle).All(d=>migrated[d.Key]=="False")&&migrated["aim.fov"]=="135"&&migrated["move.fly"]=="G","all-off migration resets old enabled toggles and preserves scalar/key choices");
Check(settings.Values.Count == ControlCatalog.All.Count && !settings.Values.ContainsKey("unknown"), "complete catalog and unknown-key removal");
source["aim.fov"] = "10";
Check(settings.Number("aim.fov") == 250, "snapshot isolated from later source changes");
try { settings.Number("aim.enabled"); throw new Exception("Expected wrong-type failure"); } catch (ArgumentException) { Console.WriteLine("PASS: typed access rejects wrong type"); }
var messages = new List<string>();
var broken = new Probe { FailUpdate = true }; var healthy = new Probe(); var failStart = new Probe { FailStart = true };
var host = new ModuleHost(new[] { failStart, broken, healthy }, settings, "test_user", messages.Add);
host.SetViewport(new(5,6,960,540,true));
Check(healthy.Viewports==1,"viewport delivered to overlay modules");
host.Apply(new(settings, new[] { "aim.fov" }, "control"));
host.Apply(new(settings, new[] { "aim.fov" }, "profile"));
Check(failStart.Disposals == 1 && broken.Disposals == 1 && broken.Updates == 1 && healthy.Updates == 2, "failed modules disabled and healthy modules continue");
host.Dispose(); host.Dispose(); host.Apply(new(settings, Array.Empty<string>(), "reset"));
Check(healthy.Lifetime.IsCancellationRequested && healthy.Disposals == 1 && healthy.Updates == 2, "shutdown cancels modules and disposes exactly once");
Console.WriteLine($"PASS: {ControlCatalog.All.Count} GUI settings registered");

sealed class Probe : IExternalModule, IOverlayModule
{
    public string Name => "Probe";
    public bool FailStart, FailUpdate;
    public int Updates, Disposals, Viewports;
    public CancellationToken Lifetime;
    public void Initialize(ModuleContext context) { Lifetime = context.Lifetime; if (FailStart) throw new Exception(); }
    public void ApplySettings(SettingsChange change) { Updates++; if (FailUpdate) throw new Exception(); }
    public void Dispose() => Disposals++;
    public void SetViewport(OverlayViewport viewport) => Viewports++;
}
