using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using Latte.Modules;

namespace Latte;

// Contract shim that bridges the latte-gy visual shell to the rest of the Latte application: OverlayHost, Program.cs
// and the gameplay modules all talk to a MenuWindow through the surface declared here. Phase 1: shim members exist,
// compile the project, open the window. Phase 2 (next commit): wire each member into the GUI's own live elements and
// into ControlSettings / GameState / ModuleHost. Nothing here touches the GUI's XAML or its partial classes.
public partial class MenuWindow
{
    // ---- lifecycle events consumed by OverlayHost
    public event Action? CloseRequested;
    public event Action? HideRequested;
    public event Action? ShowRequested;
    public event Action? FitRequested;
    public event Action? PlacementChanged;

    // ---- window-state read by OverlayHost
    public bool IsManipulating { get; private set; }

    // ---- settings surface. Phase 2 wires the GUI's own live toggles into this dictionary before building the
    // ControlSettings snapshot. Until then, the snapshot is the catalog defaults, which lets the gameplay modules
    // start with everything off and the UI armed later.
    readonly Dictionary<string, string> shimValues = new(StringComparer.Ordinal);
    public ControlSettings CurrentSettings => new(shimValues);
    public event Action<SettingsChange>? SettingsChanged;

    internal void RestoreDiagnosticPreferences(ControlSettings snapshot)
    {
        foreach (var kvp in snapshot.Values) shimValues[kvp.Key] = kvp.Value;
        SettingsChanged?.Invoke(new SettingsChange(CurrentSettings, new List<string>(shimValues.Keys), "diagnostic"));
    }

    // ---- live log bridge: forward the engine's log lines into the GUI's own Live Log panel on the dispatcher.
    // The GUI already has Log(level, msg); we just route AddLog(msg) through it as INFO.
    public void AddLog(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        if (Dispatcher.CheckAccess()) Log("INFO", message);
        else Dispatcher.BeginInvoke(new Action(() => Log("INFO", message)));
    }

    // ---- status line in the GUI. Phase 2 will route this into the title-bar status pill (StatusText).
    public void SetStatus(string value)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => SetStatus(value))); return; }
        if (StatusText != null) StatusText.Text = value;
    }

    // ---- overlay viewport. Routed into the ModuleHost so IOverlayModule modules (GameplayModule, LocalHudModule)
    // track Roblox's client rect each tick, AND used as the "Roblox is foreground and menu is visible" signal that
    // drives the watermark window's own Show/Hide + stream-proof affinity. Both the menu and the watermark are
    // invisible whenever Roblox isn't open or isn't the foreground window.
    public void SetOverlayViewport(OverlayViewport viewport)
    {
        try { moduleHost?.SetViewport(viewport); } catch { /* host logs its own */ }
        HandleRoblox(viewport.Visible);
    }

    // ---- loading splash. Phase 2 may surface a slim progress line in the status pill. Phase 1: no-op.
    public void ShowLoading(double progress) { /* phase 2 */ }
    public void FinishLoading() { /* phase 2 */ }

    // ---- smoke test entry (debug build only, called by Program.cs --smoke-test). Returns a completed task so the
    // build path still works; a real test gets added once wiring is live.
    public Task SmokeTest() => Task.CompletedTask;

    // ---- raise helpers so the shim can fire its events from the GUI partials in Phase 2 without reaching into the
    // GUI script's own private surface.
    internal void RaiseCloseRequested() => CloseRequested?.Invoke();
    internal void RaiseHideRequested() => HideRequested?.Invoke();
    internal void RaiseShowRequested() => ShowRequested?.Invoke();
    internal void RaiseFitRequested() => FitRequested?.Invoke();
    internal void RaisePlacementChanged() => PlacementChanged?.Invoke();
    internal void SetManipulating(bool value) { IsManipulating = value; }

    // The GUI's own Close_Click calls base Close(), which with ShutdownMode.OnExplicitShutdown would hide the window
    // but leave the app running. Route Closed through CloseRequested so OverlayHost can call app.Shutdown().
    protected override void OnClosed(EventArgs e)
    {
        try { moduleHost?.Dispose(); } catch { /* ignore */ }
        statusTimer?.Stop();
        base.OnClosed(e);
        CloseRequested?.Invoke();
    }

    // The GUI's Min_Click sets WindowState.Minimized, but ShowInTaskbar=false plus the tool-window extended style
    // mean there's no taskbar entry to restore from. The window becomes invisible. Intercept the state change,
    // undo the minimize, and raise HideRequested so OverlayHost's Hide() path handles it (Delete hotkey or tray
    // double-click restores the menu as normal).
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
            HideRequested?.Invoke();
        }
    }
}
