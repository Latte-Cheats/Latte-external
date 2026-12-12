using System;
using System.Collections.Generic;
using System.Threading;

namespace Latte.Modules;

public interface IExternalModule : IDisposable
{
    string Name { get; }
    void Initialize(ModuleContext context);
    void ApplySettings(SettingsChange change);
}

public sealed record ModuleContext(ControlSettings InitialSettings, string Username,
    CancellationToken Lifetime, Action<string> Log);

public readonly record struct OverlayViewport(int Left, int Top, int Width, int Height, bool Visible);

public interface IOverlayModule
{
    void SetViewport(OverlayViewport viewport);
}

// Runs on the menu's UI thread. Modules must return promptly and own their cleanup.
public sealed class ModuleHost : IDisposable
{
    readonly List<IExternalModule> active = new();
    readonly CancellationTokenSource lifetime = new();
    readonly Action<string> log;
    bool disposed;
    public ModuleHost(IEnumerable<IExternalModule> modules, ControlSettings initial, string username, Action<string> log)
    {
        this.log = log;
        foreach (var module in modules)
        {
            try { module.Initialize(new(initial, username, lifetime.Token, message => log(module.Name + ": " + message))); active.Add(module); }
            catch (Exception e) { log(module.Name + ": initialization failed (" + e.GetType().Name + ": " + e.Message + (e.InnerException != null ? " -> " + e.InnerException.GetType().Name + ": " + e.InnerException.Message : "") + "); module disabled"); Release(module); }
        }
    }
    public void Apply(SettingsChange change)
    {
        if (disposed) return;
        foreach (var module in active.ToArray())
            try { module.ApplySettings(change); }
            catch (Exception) { active.Remove(module); log(module.Name + ": settings update failed; module disabled"); Release(module); }
    }
    public void SetViewport(OverlayViewport viewport)
    {
        if (disposed) return;
        foreach (var module in active.ToArray())
            if (module is IOverlayModule overlay)
                try { overlay.SetViewport(viewport); }
                catch (Exception e) { active.Remove(module); log(module.Name + ": overlay update failed; module disabled (" + e.GetType().Name + ": " + e.Message + ")"); Release(module); }
    }
    void Release(IExternalModule module)
    {
        try { module.Dispose(); } catch (Exception) { log(module.Name + ": cleanup failed"); }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { lifetime.Cancel(); } catch (AggregateException) { log("Module cancellation handler failed"); }
        for (var i = active.Count - 1; i >= 0; i--) Release(active[i]);
        active.Clear(); lifetime.Dispose();
    }
}
