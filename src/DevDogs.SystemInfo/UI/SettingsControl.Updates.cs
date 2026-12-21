using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using DevDogs.SystemInfo.Core;
using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Updates;
using SimHub.Plugins.Styles;

namespace DevDogs.SystemInfo.UI;

/// <summary>
/// The UPDATES section and the notices above it (docs/adr/ADR-0004): the plugin's own update and the System
/// Monitor dashboard's install or update, on one channel setting, and the dashboard's backups to restore or delete.
/// </summary>
public partial class SettingsControl
{
    private const string DashName = "System Monitor";

    private const string DashDescription =
        "A SimHub dashboard made for this plugin: CPU, GPU and memory load, temperatures, clocks, fans and FPS at a glance. "
        + "Installs into SimHub's dashboards from its GitHub releases.";

    private readonly Updater? _updater;
    private readonly DashboardUpdater? _dashboard;
    private readonly PluginSettings _settings;
    private readonly Action _save;
    private readonly Func<bool> _restart;
    private readonly Func<bool> _claimAutoCheck;
    private readonly DispatcherTimer _presenceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private DashboardPresence _presence = DashboardPresence.Missing;
    private readonly List<UIElement> _backupActions = [];
    private IReadOnlyList<DashboardBackup> _backups = [];
    private string? _backupsNote;
    private bool _backupsStale = true;
    private bool? _backupsTableShown;
    private bool _loading;

    private UpdateChannel Channel => _settings.UpdateChannel;

    private void LoadUpdates()
    {
        _loading = true;
        AutoCheckBox.IsChecked = _settings.CheckForUpdates;
        ChannelBox.SelectedIndex = _settings.UpdateChannel == UpdateChannel.PreRelease ? 1 : 0;
        _loading = false;
        _backupsNote = null;
        _backupsStale = true;

        if (_updater is not null) _updater.StatusChanged += OnStatusChanged;
        if (_dashboard is not null) _dashboard.StatusChanged += OnStatusChanged;
        _presenceTimer.Start(); // the user can install, remove or edit the dashboard while the page is open
        RefreshUpdates();

        if (_settings.CheckForUpdates && _claimAutoCheck())
            Check(manual: false);
    }

    private void UnloadUpdates()
    {
        _presenceTimer.Stop();
        if (_updater is not null) _updater.StatusChanged -= OnStatusChanged;
        if (_dashboard is not null) _dashboard.StatusChanged -= OnStatusChanged;
    }

    private void OnStatusChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(() =>
    {
        // a check, install or restore may have written a backup, or used one: read them again
        _backupsStale = true;
        _backupsNote = null;
        RefreshUpdates();
    }));

    private void Check(bool manual)
    {
        _ = _updater?.CheckAsync(Channel, manual);
        _ = _dashboard?.CheckAsync(Channel, manual);
    }

    private void AutoCheck_Click(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdates = AutoCheckBox.IsChecked == true;
        _save();
    }

    private void Channel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var channel = ChannelBox.SelectedIndex == 1 ? UpdateChannel.PreRelease : UpdateChannel.Stable;
        if (channel == _settings.UpdateChannel) return;
        _settings.UpdateChannel = channel;
        _save();

        // Once checked in this session, check again so the notices always match the setting.
        if (_updater?.Status.Stage is not (null or UpdateStage.Idle) || _dashboard?.Status.Stage is not (null or UpdateStage.Idle))
            Check(manual: true);
    }

    private void Check_Click(object sender, RoutedEventArgs e) => Check(manual: true);

    private void PluginInstall_Click(object sender, RoutedEventArgs e) => _ = _updater?.InstallAsync();

    private void DashInstall_Click(object sender, RoutedEventArgs e) => _ = _dashboard?.InstallAsync(Channel);

    private void DashBackupsToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.SystemMonitorBackupsShown = !_settings.SystemMonitorBackupsShown;
        _save();
        RefreshDashboard();
    }

    private void DashBackupsDeleteAll_Click(object sender, RoutedEventArgs e) => DeleteBackups(_backups);

    /// <summary>
    /// Moves backups to the Recycle Bin (docs/adr/ADR-0004, backups); a backup Windows cannot move stays, and why shows on
    /// a line under the table and in SimHub's log.
    /// </summary>
    /// <param name="backups">The backups: one row's, or all.</param>
    private void DeleteBackups(IReadOnlyList<DashboardBackup> backups)
    {
        if (_dashboard is null || backups.Count == 0 || IsBusy(_dashboard.Status.Stage)) return;
        var result = DashboardBackups.Delete(backups, RecycleBin.Send);
        var line = $"DevDogs System Info: {DashName}: {result.Deleted} backups moved to the Recycle Bin";
        if (result.FirstError is { } error)
        {
            SimHub.Logging.Current.Warn($"{line}; {result.Failed} kept ({error})");
            _backupsNote = $"Could not move {result.Failed} of {backups.Count} to the Recycle Bin: {error.TrimEnd('.')}.";
        }
        else
        {
            SimHub.Logging.Current.Info(line);
            _backupsNote = null;
        }

        _backupsStale = true;
        RefreshDashboard();
    }

    /// <summary>
    /// Puts a backup back in place of the installed dashboard, off the UI thread (docs/adr/ADR-0004, backups); the
    /// block's notice says how it goes.
    /// </summary>
    /// <param name="backup">The backup.</param>
    private void RestoreBackup(DashboardBackup backup)
    {
        if (_dashboard is not { } dashboard || IsBusy(dashboard.Status.Stage)) return;
        _backupsNote = null;
        _ = Task.Run(() => dashboard.Restore(backup)); // failures end up in its status
    }

    private void DashNotNow_Click(object sender, RoutedEventArgs e)
    {
        _settings.SuggestSystemMonitor = false;
        _save();
        RefreshUpdates();
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (!_restart())
            RestartNote.Visibility = Visibility.Visible;
    }

    private void PluginNotes_Click(object sender, RoutedEventArgs e) => Open(_updater?.Status.Release?.PageUrl);

    private void DashNotes_Click(object sender, RoutedEventArgs e) => Open(_dashboard?.Status.Release?.PageUrl);

    private static void Open(Uri? url)
    {
        if (url is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn($"DevDogs System Info: could not open {url}: {ex.Message}");
        }
    }

    private void RefreshUpdates()
    {
        var busy = IsBusy(_updater?.Status.Stage) || IsBusy(_dashboard?.Status.Stage);
        CheckButton.IsEnabled = !busy && (_updater is not null || _dashboard is not null);
        ChannelBox.IsEnabled = !busy;
        RefreshPlugin();
        RefreshDashboard();
    }

    /// <summary>The plugin's notice, in its block and, when there is something to act on, on the bar.</summary>
    private void RefreshPlugin()
    {
        if (_updater is null)
        {
            Show(PluginNotice, "Update checks are off: this build's version is not X.Y.Z.");
            PluginActions.Visibility = Visibility.Collapsed;
            PluginNoticePanel.Visibility = Visibility.Visible;
            PluginBar.Visibility = Visibility.Collapsed;
            return;
        }

        var status = _updater.Status;
        var text = UpdateNotice.Text(status);
        Show(PluginNotice, text);
        PluginNoticePanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;

        var installable = status.Stage is UpdateStage.Available or UpdateStage.InstallFailed
            && status.Release is not null && status.CannotInstallReason is null;
        var restart = status.Stage == UpdateStage.Installed;
        var link = status.Release?.PageUrl is not null
            && status.Stage is UpdateStage.Available or UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed;
        var linkText = status.Stage == UpdateStage.InstallFailed || status.CannotInstallReason is not null ? "Release page" : "What's new";

        Show(PluginInstallButton, installable);
        Show(PluginRestartButton, restart);
        Show(PluginNotesLink, link);
        PluginNotesLinkText.Text = linkText;
        ShowIfAny(PluginActions);

        var onBar = text is not null && IsActionable(status.Stage);
        PluginBar.Visibility = onBar ? Visibility.Visible : Visibility.Collapsed;
        PluginBarText.Text = onBar ? "System Info: " + text : "";
        Show(PluginBarInstallButton, installable);
        Show(PluginBarRestartButton, restart);
        Show(PluginBarLink, link);
        PluginBarLinkText.Text = linkText;
    }

    /// <summary>
    /// The dashboard's sub-section: its block once installed, the install card while missing, a line when its folder is
    /// linked; and its notice on the bar when an installed copy has an update.
    /// </summary>
    private void RefreshDashboard()
    {
        if (_dashboard is null)
        {
            DashBlock.Visibility = Visibility.Collapsed;
            DashBar.Visibility = Visibility.Collapsed;
            return;
        }

        var before = _presence;
        _presence = _dashboard.Presence();
        if (before.Kind != _presence.Kind || before.Version?.ToString() != _presence.Version?.ToString())
            _backupsStale = true; // installed, removed or replaced while the page is open (SimHub's own import keeps a backup)
        DashBlock.Visibility = Visibility.Visible;
        DashBlock.Title = _presence.Version is { } version ? $"{DashName} {version}" : DashName;
        Show(DashInstalledPanel, _presence.Kind == DashboardPresenceKind.Installed);
        Show(DashCardPanel, _presence.Kind == DashboardPresenceKind.Missing);
        Show(DashLinkedText, _presence.Kind == DashboardPresenceKind.Linked);

        var status = _dashboard.Status;
        RefreshBackups(_presence.Kind == DashboardPresenceKind.Installed, !IsBusy(status.Stage));
        var current = DashboardNotice.IsCurrent(status, _presence);
        var text = current ? DashboardNotice.Text(status) : null;
        // a failed restore offers no Install: there is no release to try again
        var installable = current && status.Stage is UpdateStage.Available or UpdateStage.InstallFailed
            && status.Restored is null
            && status.Release is not null && status.Release.CannotInstallReason is null
            && _presence.Kind != DashboardPresenceKind.Linked;
        var restart = current && DashboardNotice.NeedsRestart(status);
        var link = current && status.Release?.PageUrl is not null
            && status.Stage is UpdateStage.Available or UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed;
        var linkText = status.Stage == UpdateStage.InstallFailed || status.Release?.CannotInstallReason is not null
            ? "Release page"
            : "What's new";

        // installed: the notice beside "Update settings"
        Show(DashNotice, text);
        Show(DashInstallButton, installable);
        Show(DashRestartButton, restart);
        Show(DashNotesLink, link);
        DashNotesLinkText.Text = linkText;
        ShowIfAny(DashActions);
        DashNoticePanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;

        // missing: the install card. "Not now" hides the offer of a first install until the user checks by hand.
        var declined = !_settings.SuggestSystemMonitor && !status.Manual;
        if (declined && status.Stage is not (UpdateStage.Installing or UpdateStage.InstallFailed))
        {
            DashCardText.Text = "Not installed. Check now offers it again.";
            DashCardText.Opacity = 0.7;
            DashCardActions.Visibility = Visibility.Collapsed;
        }
        else
        {
            DashCardText.Text = text ?? DashDescription;
            DashCardText.Opacity = 1;
            DashCardInstallButton.Content = status.Stage == UpdateStage.InstallFailed ? "Try again" : "Install " + DashName;
            Show(DashCardInstallButton, installable);
            Show(DashNotNowButton, installable && status.Stage == UpdateStage.Available && _settings.SuggestSystemMonitor);
            Show(DashCardNotesLink, link);
            DashCardNotesLinkText.Text = linkText;
            ShowIfAny(DashCardActions);
        }

        // a restore is told only in the block, where the user clicked Restore
        var onBar = text is not null && _presence.Kind == DashboardPresenceKind.Installed && !status.IsFirstInstall
            && status.Restored is null && IsActionable(status.Stage);
        DashBar.Visibility = onBar ? Visibility.Visible : Visibility.Collapsed;
        DashBarText.Text = onBar ? $"{DashName} dashboard: {text}" : "";
        Show(DashBarInstallButton, installable);
        Show(DashBarRestartButton, restart);
        Show(DashBarLink, link);
        DashBarLinkText.Text = linkText;
    }

    /// <summary>
    /// The installed block's Backups row and, while shown, its table (docs/adr/ADR-0004, backups). The zips are read again
    /// on page open, a status change, after Delete, and when the dashboard changed; the presence timer's other refreshes
    /// neither read them nor build the table again (each zip is opened for its version, and a button built again under
    /// the mouse loses its click). Every backup button is greyed while a check, an install or a restore runs: an install
    /// writes a new backup.
    /// </summary>
    private void RefreshBackups(bool installed, bool idle)
    {
        if (!installed || _dashboard is null)
        {
            _backups = [];
            _backupsStale = true;
            _backupsNote = null;
            BuildBackupsTable(shown: false);
            Show(DashBackupsNote, null);
            return;
        }

        var read = _backupsStale;
        if (read)
        {
            _backups = DashboardBackups.Find(_dashboard.TemplatesFolder, _dashboard.Product);
            _backupsStale = false;
        }

        if (_backups.Count == 0) _backupsNote = null;
        var any = _backups.Count > 0;
        var shown = any && _settings.SystemMonitorBackupsShown;
        DashBackupsText.Text = DashboardBackups.Summary(_backups);
        Show(DashBackupsToggle, any);
        DashBackupsToggle.Content = shown ? "Hide" : "Show";
        Show(DashBackupsDeleteAll, any);
        DashBackupsDeleteAll.IsEnabled = idle;
        if (read || _backupsTableShown != shown)
            BuildBackupsTable(shown);
        foreach (var actions in _backupActions)
            actions.IsEnabled = idle;
        Show(DashBackupsNote, _backupsNote);
    }

    /// <summary>
    /// Builds the table of backups, newest first: Version (tagged when it is the installed one), Backed up, Size, and
    /// Restore / Delete per row.
    /// </summary>
    private void BuildBackupsTable(bool shown)
    {
        _backupsTableShown = shown;
        _backupActions.Clear();
        DashBackupsTable.Children.Clear();
        DashBackupsTable.RowDefinitions.Clear();
        DashBackupsTable.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;

        AddBackupCells(28, 0.7, "Version", "Backed up", "Size");
        foreach (var backup in _backups)
        {
            var version = backup.Version?.ToString() ?? "unknown";
            if (backup.Version is not null && version == _presence.Version?.ToString())
                version += " (the installed version)";
            AddBackupCells(36, 1, version, DashboardBackups.When(backup.Time), DashboardBackups.Size(backup.Size));

            var restore = new SHButtonSecondary
            {
                Content = "Restore",
                MinWidth = 80,
                Margin = new Thickness(0, 0, 12, 0),
                ToolTip = "Puts this backup in place of the installed dashboard; the one you have is kept as a backup first.",
            };
            restore.Click += (_, _) => RestoreBackup(backup);
            var delete = new Hyperlink(new Run("Delete")) { ToolTip = "Moves this backup to the Recycle Bin." };
            delete.Click += (_, _) => DeleteBackups([backup]);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(restore);
            actions.Children.Add(new TextBlock(delete) { VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow(actions, DashBackupsTable.RowDefinitions.Count - 1);
            Grid.SetColumn(actions, 3);
            DashBackupsTable.Children.Add(actions);
            _backupActions.Add(actions);
        }
    }

    /// <summary>Adds a row of text cells to the table of backups.</summary>
    private void AddBackupCells(double height, double opacity, params string[] cells)
    {
        DashBackupsTable.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        for (var column = 0; column < cells.Length; column++)
        {
            var cell = new TextBlock { Text = cells[column], Opacity = opacity, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(cell, DashBackupsTable.RowDefinitions.Count - 1);
            Grid.SetColumn(cell, column);
            DashBackupsTable.Children.Add(cell);
        }
    }

    private static bool IsBusy(UpdateStage? stage) => stage is UpdateStage.Checking or UpdateStage.Installing;

    /// <summary>Stages the bar shows: a release to install, one installing or installed, a failed install.</summary>
    private static bool IsActionable(UpdateStage stage) =>
        stage is UpdateStage.Available or UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed;

    private static void Show(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void Show(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private static void ShowIfAny(Panel panel) =>
        panel.Visibility = panel.Children.Cast<UIElement>().Any(c => c.Visibility == Visibility.Visible)
            ? Visibility.Visible
            : Visibility.Collapsed;
}
