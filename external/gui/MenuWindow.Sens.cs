using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Latte;

/// <summary>
/// Games › Rivals › Aim assist: one strength (0–100%) for every weapon, except the weapons you exclude,
/// which keep their own. Stored in the active config.
/// </summary>
public partial class MenuWindow
{
    private readonly List<WeaponRow> _sensRows = [];
    /// <summary>The exclusion rows on screen. Updated in place (not re-created) so screen readers keep up with the list.</summary>
    private readonly ObservableCollection<WeaponRow> _sensShown = [];
    private bool _sensSync;
    private DateTime _sensPickClosedAt;
    private readonly WeaponSensData _noConfigSens = WeaponSensData.CreateDefault();

    private WeaponSensData CurSens => ActiveConfig?.Sens ?? _noConfigSens;

    private void InitSens()
    {
        foreach (var (name, cat) in RivalsWeapons.Excludable)
        {
            var row = new WeaponRow(name, cat);
            row.Edited += OnSensRowEdited;
            _sensRows.Add(row);
        }
        SensAll.ValueChanged += (_, e) => { if (!_sensSync) SetAllSens(e.NewValue); };
        // "All weapons" and the Aim Assist card's Smoothing are the same value: moving either moves both
        AaSmooth.ValueChanged += (_, e) => { if (!_sensSync) SetAllSens(e.NewValue); };
        SensPickSearch.TextChanged += (_, _) => BuildSensPicker();
        // the dropdown is pinned to the button: if the page scrolls under it, close it (not when its own list scrolls)
        MainScroll.ScrollChanged += (_, e) =>
        {
            if (!Headless && e.OriginalSource == MainScroll && e.VerticalChange != 0) SensPickPopup.IsOpen = false;
        };
        SensList.ItemsSource = _sensShown;
        LoadSens();
    }

    /// <summary>Puts the active config's aim assist into the panel (after loading or switching configs).</summary>
    private void LoadSens()
    {
        var d = CurSens;
        _sensSync = true;
        try
        {
            SensAll.Value = d.All;
            AaSmooth.Value = d.All;
            SensAllBox.Text = WeaponSensData.Format(d.All);
            foreach (var r in _sensRows) r.Fill(d);
        }
        finally { _sensSync = false; }
        SensPickPopup.IsOpen = false;
        RefreshSensList();
        UpdateSensSummary();
    }

    // ---------------------------------------------------------------- edits
    private void SetAllSens(double value)
    {
        var d = CurSens;
        var v = WeaponSensData.Clean(value);
        d.All = v;
        _sensSync = true;
        try
        {
            if (Math.Abs(SensAll.Value - v) > 0.0001) SensAll.Value = v;
            if (Math.Abs(AaSmooth.Value - v) > 0.0001) AaSmooth.Value = v;
            SensAllBox.Text = WeaponSensData.Format(v);
        }
        finally { _sensSync = false; }
        foreach (var r in _sensRows) r.FollowAll(v);
        SensEdited();
    }

    private void OnSensRowEdited(WeaponRow row)
    {
        var d = CurSens;
        bool had = d.Custom.ContainsKey(row.Name);
        bool wasOn = !d.Off.Contains(row.Name);
        if (row.IsCustom) d.Custom[row.Name] = row.Value;
        else d.Custom.Remove(row.Name);
        if (row.IsCustom && !row.IsOn) d.Off.Add(row.Name); else d.Off.Remove(row.Name);
        if (had && row.IsCustom && wasOn != row.IsOn)
            Log("INFO", row.IsOn ? $"Aim assist: {row.Name} on ({WeaponSensData.Format(row.Value)}%)" : $"Aim assist: {row.Name} off");
        if (had != row.IsCustom)
            Log("INFO", row.IsCustom ? $"Aim assist: excluded {row.Name} ({WeaponSensData.Format(row.Value)}%)"
                                     : $"Aim assist: {row.Name} back on the all-weapons {WeaponSensData.Format(d.All)}%");
        SensEdited();
    }

    private void SensEdited()
    {
        if (ActiveConfig is { } c) c.Detail = $"Edited today {DateTime.Now:HH:mm}";
        UpdateSensSummary();
        SaveSoon();
    }

    private void SensAllBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CommitAllBox();
        SensAllBox.SelectAll();
        e.Handled = true;
    }

    private void SensAllBox_LostFocus(object sender, RoutedEventArgs e) => CommitAllBox();

    private void CommitAllBox()
    {
        if (WeaponSensData.Parse(SensAllBox.Text) is { } v) { if (Math.Abs(v - CurSens.All) > 0.0001) SetAllSens(v); else SensAllBox.Text = WeaponSensData.Format(v); }
        else SensAllBox.Text = WeaponSensData.Format(CurSens.All);   // not a number: put the real value back
    }

    /// <summary>Enter in a weapon's value box saves it straight away (it also saves when the box loses focus).</summary>
    private void SensBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb) return;
        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        tb.SelectAll();
        e.Handled = true;
    }

    /// <summary>Back to the 4 starting exclusions: All melee and All utility at the all-weapons value, Sniper and Crossbow at 10%.</summary>
    private void SensReset_Click(object sender, RoutedEventArgs e)
    {
        var d = CurSens;
        var def = WeaponSensData.CreateDefault(d.All);
        d.Custom = def.Custom;
        d.Off = def.Off;
        foreach (var r in _sensRows) r.Fill(d);
        SensPickPopup.IsOpen = false;
        RefreshSensList();
        Log("INFO", $"Aim assist: exclusions reset to default ({d.Custom.Count})");
        SensEdited();
    }

    // ---------------------------------------------------------------- exclusions
    private WeaponRow? SensRow(string name) => _sensRows.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Excludes a weapon: it gets its own strength, starting at the all-weapons value.</summary>
    private void AddExclusion(string name)
    {
        if (SensRow(name) is not { IsCustom: false } row) return;
        row.IsCustom = true;            // raises Edited → stored in the config, logged, saved
        SensPickPopup.IsOpen = false;
        RefreshSensList();
    }

    private void SensRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not WeaponRow row) return;
        row.IsCustom = false;           // back on the all-weapons value
        RefreshSensList();
    }

    // ---------------------------------------------------------------- "Add exclusion" dropdown
    private void SensAdd_Click(object sender, RoutedEventArgs e)
    {
        // StaysOpen=False closes the dropdown on the same mouse-down that clicks the button: don't reopen it
        if ((DateTime.Now - _sensPickClosedAt).TotalMilliseconds < 250) return;
        OpenSensPicker();
    }

    private void OpenSensPicker()
    {
        SensPickSearch.Text = "";
        BuildSensPicker();
        PlaceSensPicker();
        // the hidden test window never has focus, so there it stays open until closed on purpose
        SensPickPopup.StaysOpen = Headless;
        SensPickPopup.IsOpen = true;
        SensPickScroll.ScrollToTop();
        if (!Headless) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { SensPickSearch.Focus(); Keyboard.Focus(SensPickSearch); });
    }

    private void PlaceSensPicker()
    {
        // Open below the button, or above it when the window doesn't have room below (it never hangs off the menu).
        const double listHeight = 360;   // search + up to 8 rows + footer
        var btnBottom = SensAddBtn.TranslatePoint(new Point(0, SensAddBtn.ActualHeight), ShotRoot).Y;
        bool up = ShotRoot.ActualHeight - btnBottom < listHeight + 24 && btnBottom - SensAddBtn.ActualHeight > listHeight + 24;
        SensPickPopup.Placement = up ? System.Windows.Controls.Primitives.PlacementMode.Top : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        SensPickBox.Margin = up ? new Thickness(14, 22, 14, 8) : new Thickness(14, 6, 14, 22);
        // right edge of the list lines up with the right edge of the button (the popup border has a 14px shadow margin)
        SensPickPopup.HorizontalOffset = SensAddBtn.ActualWidth - SensPickBox.Width - SensPickBox.Margin.Left;
    }

    private void SensPickPopup_Closed(object? sender, EventArgs e) => _sensPickClosedAt = DateTime.Now;

    /// <summary>The dropdown list: every Rivals weapon that isn't excluded yet, filtered by the search box.</summary>
    private void BuildSensPicker()
    {
        SensPickList.Children.Clear();
        var q = SensPickSearch.Text.Trim();
        var free = _sensRows.Where(r => !r.IsCustom && (q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                                                     || r.Category.StartsWith(q, StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(r => RivalsWeapons.SortRank(r.Name, r.Category)).ThenBy(r => r.Name).ToList();
        foreach (var r in free)
        {
            var name = r.Name;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, FontWeight = r.IsGroup ? FontWeights.SemiBold : FontWeights.Normal });
            var cat = new TextBlock { Text = r.IsGroup ? $"{RivalsWeapons.All.Count(w => w.Category == r.Category)} weapons" : r.Category, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            cat.SetResourceReference(TextBlock.ForegroundProperty, "Text.Muted");
            Grid.SetColumn(cat, 1);
            grid.Children.Add(cat);
            var b = new Button { Style = (Style)FindResource("RowButton"), Content = grid, Padding = new Thickness(10, 7, 10, 7) };
            b.SetResourceReference(ForegroundProperty, "Text.Primary");
            AutomationProperties.SetName(b, "Exclude " + name);
            b.Click += (_, _) => AddExclusion(name);
            SensPickList.Children.Add(b);
        }
        int left = _sensRows.Count(r => !r.IsCustom);
        SensPickEmpty.Text = left == 0 ? "Everything is already excluded." : $"No weapon matching \"{q}\".";
        SensPickEmpty.Visibility = free.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SensPickFoot.Text = q.Length == 0 ? $"{left} not excluded yet" : $"{free.Count} of {left} · Enter adds the first one";
    }

    private void SensPickSearch_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when SensPickList.Children.Count > 0:
                ((Button)SensPickList.Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true; break;
            case Key.Down when SensPickList.Children.Count > 0:
                ((Button)SensPickList.Children[0]).Focus();
                e.Handled = true; break;
        }
    }

    private void SensPick_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SensPickPopup.IsOpen = false; SensAddBtn.Focus(); e.Handled = true; }
    }

    // ---------------------------------------------------------------- list + summary
    private void RefreshSensList()
    {
        if (SensList == null) return;
        var d = CurSens;
        // only excluded weapons, primary first, then secondary (A–Z), then the melee/utility exclusions
        var list = d.Custom.Keys.Select(SensRow).OfType<WeaponRow>()
                    .OrderBy(r => RivalsWeapons.SortRank(r.Name, r.Category)).ThenBy(r => r.Name).ToList();
        for (int i = _sensShown.Count - 1; i >= 0; i--)
            if (!list.Contains(_sensShown[i])) _sensShown.RemoveAt(i);
        for (int i = 0; i < list.Count; i++)
        {
            int at = _sensShown.IndexOf(list[i]);
            if (at < 0) _sensShown.Insert(i, list[i]);
            else if (at != i) _sensShown.Move(at, i);
        }
        SensEmpty.Text = $"No exclusions: every weapon uses {WeaponSensData.Format(d.All)}%. Press \"Add exclusion\" to give a weapon its own strength.";
        SensEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSensSummary()
    {
        var d = CurSens;
        int n = d.Custom.Count;
        string cfg = ActiveConfig?.Name ?? "no config";
        string all = WeaponSensData.Format(d.All);
        SensConfigText.Text = $"Saved to config \"{cfg}\"";
        SensExclCount.Text = n > 0 ? n.ToString() : "";
        // weapons with no exclusion of their own and no group exclusion covering them
        int rest = RivalsWeapons.All.Count(w => !d.Custom.ContainsKey(w.Name) && !RivalsWeapons.Groups.Any(g => g.Category == w.Category && d.Custom.ContainsKey(g.Name)));
        SensCountText.Text = n == 0 ? "" : $"The other {rest} {(rest == 1 ? "weapon uses" : "weapons use")} {all}%.";
        SensAddBtn.IsEnabled = n < _sensRows.Count;
        DashSensSummary.Text = $"All weapons {all}% · " + (n == 0 ? "no exclusions" : $"{n} {(n == 1 ? "exclusion" : "exclusions")}") + $" · config \"{cfg}\"";
    }

    // ---------------------------------------------------------------- dashboard shortcut
    private void ViewSens_Click(object sender, RoutedEventArgs e)
    {
        NavGames.IsChecked = true;
        if (GamePreset.All.FirstOrDefault(g => g.HasWeaponSens) is not { } game) return;
        for (int i = 0; i < GamesList.Items.Count; i++)
        {
            if (GamesList.Items[i] is GameCard { } card && card.Preset == game
                && GamesList.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject box
                && FindChild<RadioButton>(box) is { } rb)
                rb.IsChecked = true;
        }
        ShowGameDetail(game);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SensSection.BringIntoView(new Rect(0, 0, 10, 120)));
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

}
