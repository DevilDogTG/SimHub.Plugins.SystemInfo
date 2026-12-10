using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevDogs.SystemInfo.Processes;

namespace DevDogs.SystemInfo.UI;

/// <summary>The plugin's page in SimHub: updates, the watched-process list and the live state of each.</summary>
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
    /// <param name="updates">The Updates block.</param>
    internal SettingsControl(ProcessWatcher watcher, Func<string> currentList, Action<string> apply, string prefix, string version, UpdatesControl updates)
    {
        InitializeComponent();
        _watcher = watcher;
        _currentList = currentList;
        _apply = apply;
        _prefix = prefix;
        VersionText.Text = "Version " + version;
        UpdatesHost.Content = updates;
        ProcessesBox.Text = currentList();
        _refresh.Tick += (_, _) => RefreshStatus();
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshStatus();
        _refresh.Start();
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e) => _refresh.Stop();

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
            .Select(key => new
            {
                Property = _prefix + key,
                State = values.TryGetValue(key, out var running) && running ? "Running" : "Not running",
            })
            .ToList();
    }
}
