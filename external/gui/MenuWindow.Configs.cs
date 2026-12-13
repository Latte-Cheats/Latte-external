using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Latte;

/// <summary>Configs (profiles): the header dropdown and the Config page share one list.</summary>
public partial class MenuWindow
{
    private readonly ObservableCollection<ConfigItem> _configs = [];
    private DateTime _profileClosedAt;

    private void InitConfigs()
    {
        // no starting configs: the list fills with the ones you create
        ProfileList.ItemsSource = _configs;
        ConfigList.ItemsSource = _configs;
        _configs.CollectionChanged += (_, _) => { UpdateConfigCounts(); SaveSoon(); };
        UpdateConfigCounts();
    }

    private ConfigItem? ActiveConfig => _configs.FirstOrDefault(c => c.IsActive);

    private void UpdateConfigCounts()
    {
        ProfileCount.Text = $"{_configs.Count} saved";
        ConfigCount.Text = $"{_configs.Count} {(_configs.Count == 1 ? "config" : "configs")} · stored locally";
        ActiveProfileText.Text = ActiveConfig?.Name ?? "None";
        ProfileEmpty.Visibility = ConfigEmpty.Visibility = _configs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ConfigItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ConfigItem;

    private void ResetRowModes(ConfigItem? except = null)
    {
        foreach (var c in _configs)
            if (c != except) c.Mode = ConfigItem.RowMode.View;
    }

    // ------------------------------------------------------------ dropdown
    private void ProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        // StaysOpen=False closes the popup on the same mouse-down that clicks the button; don't reopen it
        if ((DateTime.Now - _profileClosedAt).TotalMilliseconds < 250) return;
        ProfilePopup.IsOpen = true;
    }

    private void ProfilePopup_Closed(object? sender, EventArgs e)
    {
        _profileClosedAt = DateTime.Now;
        ResetRowModes();
    }

    private void ManageConfigs_Click(object sender, RoutedEventArgs e)
    {
        ProfilePopup.IsOpen = false;
        NavConfig.IsChecked = true;
    }

    private void NewConfig_Click(object sender, RoutedEventArgs e)
    {
        // a new config starts as a copy of the one in use, so nothing you've set is lost
        var item = new ConfigItem(UniqueName("New config"), "Created just now") { Sens = CurSens.Clone() };
        if (ActiveConfig == null) item.IsActive = true;   // the first config you make is the one in use
        _configs.Add(item);
        Log("OK", $"Created config \"{item.Name}\"");
        UpdateSensSummary();
        BeginRename(item);   // so it can be named straight away
    }

    // ------------------------------------------------------------ row actions
    private void ConfigLoad_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        ResetRowModes();
        if (!item.IsActive)
        {
            // snapshot the OLD active config's shim before we swap, so edits made without an explicit Save stick
            if (ActiveConfig is { } prev) prev.Shim = new Dictionary<string, string>(shimValues);
            foreach (var c in _configs) c.IsActive = c == item;
            Log("OK", $"Loaded config \"{item.Name}\"");
            UpdateConfigCounts();
            LoadSens();   // weapon sensitivity belongs to the config
            ApplyConfigShim(item);   // keybinds, toggles, A/H/T modes - the rest of the per-profile state
            SaveSoon();
        }
        ProfilePopup.IsOpen = false;
    }

    /// <summary>Copy the config's shim snapshot into the live shimValues dict and raise SettingsChanged so every
    /// hooked UI element (switches, key buttons, A/H/T radios, combo boxes, sliders) refreshes to the new state.
    /// Keeps appearance (theme, accent, menu-key hotkey) out - those stay in SavedSettings.</summary>
    internal void ApplyConfigShim(ConfigItem item)
    {
        foreach (var kvp in item.Shim) shimValues[kvp.Key] = kvp.Value;
        RefreshHookedUiFromShim();   // in Wire.cs: push shim values back onto every registered switch, button, radio
    }

    private void ConfigEdit_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) BeginRename(item);
    }

    private void BeginRename(ConfigItem item)
    {
        ResetRowModes(item);
        item.Draft = item.Name;
        item.Mode = ConfigItem.RowMode.Edit;
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb && tb.IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { tb.Focus(); tb.SelectAll(); });
    }

    private void ConfigRename_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitRename(ItemOf(sender)); e.Handled = true; }
        else if (e.Key == Key.Escape) { if (ItemOf(sender) is { } i) i.Mode = ConfigItem.RowMode.View; e.Handled = true; }
    }

    private void ConfigRenameSave_Click(object sender, RoutedEventArgs e) => CommitRename(ItemOf(sender));

    private void CommitRename(ConfigItem? item)
    {
        if (item == null) return;
        var name = (item.Draft ?? "").Trim();
        if (name.Length == 0) return;   // keep editing: a config needs a name
        if (_configs.Any(c => c != item && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = UniqueName(name);
        if (name != item.Name)
        {
            Log("INFO", $"Renamed \"{item.Name}\" to \"{name}\"");
            item.Name = name;
            item.Detail = "Renamed just now";
        }
        item.Mode = ConfigItem.RowMode.View;
        UpdateConfigCounts();
        if (item.IsActive && SensConfigText != null) UpdateSensSummary();
        SaveSoon();
    }

    private void ConfigRowCancel_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) item.Mode = ConfigItem.RowMode.View;
    }

    private void ConfigDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { CanDelete: true } item) return;
        ResetRowModes(item);
        item.Mode = ConfigItem.RowMode.ConfirmDelete;
    }

    private void ConfigDeleteConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        bool wasActive = item.IsActive;
        _configs.Remove(item);
        Log("WARN", $"Deleted config \"{item.Name}\"");
        if (wasActive && _configs.Count > 0)
        {
            // Hand the active slot to the first remaining config so the UI always has something loaded. Apply its
            // shim snapshot so the live state follows.
            _configs[0].IsActive = true;
            LoadSens();
            if (_configs[0].Shim.Count > 0) ApplyConfigShim(_configs[0]);
            Log("INFO", $"Switched to config \"{_configs[0].Name}\"");
        }
        UpdateConfigCounts();
    }

    // ------------------------------------------------------------ Config page
    private void CreateConfig_Click(object sender, RoutedEventArgs e)
    {
        var typed = NewConfigName.Text.Trim();
        var item = new ConfigItem(UniqueName(typed.Length > 0 ? typed : "New config"), "Created just now") { Sens = CurSens.Clone() };
        if (ActiveConfig == null) item.IsActive = true;   // the first config you make is the one in use
        _configs.Add(item);
        NewConfigName.Text = "";
        Log("OK", $"Created config \"{item.Name}\"");
        UpdateSensSummary();
    }

    private void NewConfigName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CreateConfig_Click(sender, e); e.Handled = true; }
    }

    private void SaveConfig_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveConfig is not { } c) { Log("WARN", "No config loaded to save"); return; }
        // snapshot every live shim key into the active config BEFORE SaveSoon runs - keybinds, toggles, A/H/T modes,
        // dropdown picks. Appearance (theme, accent, menu-key hotkey) stays out because it lives on SavedSettings.
        c.Shim = new Dictionary<string, string>(shimValues);
        c.Sens = CurSens.Clone();
        c.Detail = "Saved just now";
        Log("OK", $"Saved config \"{c.Name}\"");
        SaveSoon();
    }

    private void ConfigSaveHere_Click(object sender, RoutedEventArgs e)
    {
        // Overwrite the clicked config (active or not) with the CURRENT settings. Useful when the user wants to
        // snapshot the live state into a different profile without first loading it.
        if (ItemOf(sender) is not { } item) return;
        item.Shim = new Dictionary<string, string>(shimValues);
        item.Sens = CurSens.Clone();
        item.Detail = "Saved just now";
        Log("OK", $"Saved current settings into \"{item.Name}\"");
        SaveSoon();
    }

    private string UniqueName(string baseName)
    {
        baseName = baseName.Length > 24 ? baseName[..24] : baseName;
        if (!_configs.Any(c => string.Equals(c.Name, baseName, StringComparison.OrdinalIgnoreCase))) return baseName;
        for (int n = 2; ; n++)
        {
            var candidate = $"{baseName} {n}";
            if (!_configs.Any(c => string.Equals(c.Name, candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
        }
    }
}
