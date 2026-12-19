using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevDogs.SystemInfo.Core;
using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Processes;
using DevDogs.SystemInfo.Core.Updates;

namespace DevDogs.SystemInfo.UI;

/// <summary>
/// The plugin's page in SimHub, laid out as the TruckSimulator plugin's page: the version and update notices above the
/// WATCHED PROCESSES and UPDATES sections (no tabs: one page only). The update half is in SettingsControl.Updates.cs.
/// </summary>
public partial class SettingsControl : UserControl
{
    private readonly ProcessWatcher _watcher;
    private readonly Func<string> _currentList;
    private readonly Action<string> _apply;
    private readonly string _prefix;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <param name="watcher">Live process state.</param>
    /// <param name="currentList">The saved list.</param>
    /// <param name="apply">Saves a new list and starts watching it.</param>
    /// <param name="prefix">Property prefix, <c>DDSystemInfoPlugin.</c>.</param>
    /// <param name="version">Plugin version to show.</param>
    /// <param name="settings">The plugin's settings: update settings and the sections' folding are read and written here.</param>
    /// <param name="save">Saves the settings.</param>
    /// <param name="updater">The plugin's updater, or <see langword="null"/> when its version is not X.Y.Z.</param>
    /// <param name="dashboard">The dashboard's updater, or <see langword="null"/> likewise.</param>
    /// <param name="restart">Restarts SimHub; <see langword="false"/> when this SimHub cannot.</param>
    /// <param name="claimAutoCheck"><see langword="true"/> the first time it is called in a SimHub session.</param>
    internal SettingsControl(
        ProcessWatcher watcher,
        Func<string> currentList,
        Action<string> apply,
        string prefix,
        string version,
        PluginSettings settings,
        Action save,
        Updater? updater,
        DashboardUpdater? dashboard,
        Func<bool> restart,
        Func<bool> claimAutoCheck)
    {
        InitializeComponent();
        _watcher = watcher;
        _currentList = currentList;
        _apply = apply;
        _prefix = prefix;
        _settings = settings;
        _save = save;
        _updater = updater;
        _dashboard = dashboard;
        _restart = restart;
        _claimAutoCheck = claimAutoCheck;

        DataContext = settings; // the sections' IsExpanded; saved with the rest when SimHub closes
        VersionText.Text = "Version " + version;
        PluginBlock.Title = "System Info " + version;
        ProcessesBox.Text = currentList();
        _refresh.Tick += (_, _) => RefreshStatus();
        _presenceTimer.Tick += (_, _) => RefreshUpdates();
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshStatus();
        _refresh.Start();
        LoadUpdates();
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e)
    {
        _refresh.Stop();
        UnloadUpdates();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var names = ProcessNames.Parse(ProcessesBox.Text);
        _apply(string.Join(", ", names));
        ProcessesBox.Text = _currentList();
        ApplyNote.Text = "Saved. Removed names keep their property (false) until SimHub restarts.";
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var values = _watcher.Values;
        StatusList.ItemsSource = _watcher.Names
            .Select(ProcessNames.RunningKey)
            .Select(key =>
            {
                var running = values.TryGetValue(key, out var value) && value;
                return new ProcessRow(_prefix + key, running);
            })
            .ToList();
    }

    /// <summary>A row of the live state list.</summary>
    internal sealed class ProcessRow(string property, bool running)
    {
        public string Property { get; } = property;

        public bool Running { get; } = running;

        public string State => Running ? "Running" : "Not running";
    }
}
