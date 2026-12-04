using System;

namespace Latte.Modules;

// Template only; intentionally not registered and performs no gameplay actions.
public sealed class ExampleModule : IExternalModule
{
    public string Name => "Example";
    ModuleContext? context;
    public void Initialize(ModuleContext context)
    {
        this.context = context;
        context.Log("Ready for " + context.Username);
        ReadSettings(context.InitialSettings);
    }
    public void ApplySettings(SettingsChange change) => ReadSettings(change.Settings);
    void ReadSettings(ControlSettings settings)
    {
        bool enabled = settings.Toggle("esp.enabled");
        double distance = settings.Number("esp.range");
        string style = settings.Text("esp.style");
        // Update your module's own state here. No work is performed by this template.
        _ = (enabled, distance, style);
    }
    public void Dispose()
    {
        // Cancel owned jobs, unsubscribe events, and release owned resources here.
        context = null;
    }
}
