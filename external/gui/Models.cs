using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace Latte;

/// <summary>A saved config (profile). Shown in the profile dropdown and on the Config page.</summary>
public sealed class ConfigItem : INotifyPropertyChanged
{
    public enum RowMode { View, Edit, ConfirmDelete }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    private static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

    private string _name, _detail, _draft = "";
    private bool _active;
    private RowMode _mode;

    public ConfigItem(string name, string detail) { _name = name; _detail = detail; }

    /// <summary>Rivals aim assist strength (all weapons + exclusions). Saved with the config.</summary>
    public WeaponSensData Sens { get; set; } = WeaponSensData.CreateDefault();

    /// <summary>Snapshot of every shim key the config owns: module toggles, keybinds, A/H/T modes, dashboard
    /// module count, trigger / rage sub-options. Appearance (theme, accent, backdrops, sidebar, avatar, menu-key
    /// hotkey) is NOT in here - that lives on SavedSettings so it stays steady across configs.</summary>
    public Dictionary<string, string> Shim { get; set; } = new();

    public string Name { get => _name; set { _name = value; Raise(); Raise(nameof(Initial)); } }
    public string Initial => string.IsNullOrEmpty(_name) ? "?" : _name[..1].ToUpperInvariant();
    public string Detail { get => _detail; set { _detail = value; Raise(); } }
    public string Draft { get => _draft; set { _draft = value; Raise(); } }

    public bool IsActive
    {
        get => _active;
        set { _active = value; Raise(); Raise(nameof(ActiveVisibility)); Raise(nameof(CanDelete)); Raise(nameof(LoadText)); }
    }

    public RowMode Mode
    {
        get => _mode;
        set { _mode = value; Raise(nameof(ViewVisibility)); Raise(nameof(EditVisibility)); Raise(nameof(ConfirmVisibility)); }
    }

    // Any config can be deleted. If it was the active one, Configs.cs picks another as active (or none if the list
    // is now empty). The old behaviour locked the active config, which left the user with no way to drop a profile
    // that was in use.
    public bool CanDelete => true;
    public string LoadText => _active ? "Loaded" : "Load";
    public Visibility ActiveVisibility => V(_active);
    public Visibility ViewVisibility => V(_mode == RowMode.View);
    public Visibility EditVisibility => V(_mode == RowMode.Edit);
    public Visibility ConfirmVisibility => V(_mode == RowMode.ConfirmDelete);
}

/// <summary>One card on the Games page.</summary>
public sealed class GameCard
{
    public GameCard(GamePreset preset, bool attached) { Preset = preset; Attached = attached; }

    public GamePreset Preset { get; }
    public bool Attached { get; }
    public bool IsSelected { get; set; }
    public string Name => Preset.Name;
    public string Initial => Preset.Initial;
    public string Genre => Preset.Genre;
    public string Summary => Preset.Summary;
    public Brush Banner => Preset.Banner;
    public string StatusText => Attached ? "Attached" : Preset.Status;
    public Brush StatusColor => new SolidColorBrush(Attached ? Color.FromRgb(0xA6, 0xE0, 0x8C)
        : !Preset.Released ? Color.FromRgb(0xF3, 0xC9, 0x6B) : Color.FromRgb(0xF5, 0xEE, 0xE6));
    public Visibility SoonVisibility => Preset.Released ? Visibility.Collapsed : Visibility.Visible;
}
