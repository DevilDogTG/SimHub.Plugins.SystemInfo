using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevDogs.SystemInfo.Dashboards;
using DevDogs.SystemInfo.Updates;

namespace DevDogs.SystemInfo.UI;

/// <summary>
/// The Updates block of the plugin page (docs/adr/ADR-0004): the plugin's own update and the System Monitor dashboard's
/// install or update, on one channel setting.
/// </summary>
public partial class UpdatesControl : UserControl
{
    private readonly Updater? _updater;
    private readonly DashboardUpdater? _dashboard;
    private readonly PluginSettings _settings;
    private readonly Action _save;
    private readonly Func<bool> _restart;
    private readonly Func<bool> _claimAutoCheck;
    private readonly DispatcherTimer _presenceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private DashboardPresence _presence = DashboardPresence.Missing;
    private bool _loading;

    /// <param name="updater">The plugin's updater, or <see langword="null"/> when its version is not X.Y.Z.</param>
    /// <param name="dashboard">The dashboard's updater, or <see langword="null"/> likewise.</param>
    /// <param name="settings">The plugin's settings (update settings are read and written here).</param>
    /// <param name="save">Saves the settings.</param>
    /// <param name="restart">Restarts SimHub; <see langword="false"/> when this SimHub cannot.</param>
    /// <param name="claimAutoCheck"><see langword="true"/> the first time it is called in a SimHub session.</param>
    internal UpdatesControl(
        Updater? updater,
        DashboardUpdater? dashboard,
        PluginSettings settings,
        Action save,
        Func<bool> restart,
        Func<bool> claimAutoCheck)
    {
        InitializeComponent();
        _updater = updater;
        _dashboard = dashboard;
        _settings = settings;
        _save = save;
        _restart = restart;
        _claimAutoCheck = claimAutoCheck;
        _presenceTimer.Tick += (_, _) => Refresh();
    }

    private UpdateChannel Channel => _settings.UpdateChannel;

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        AutoCheckBox.IsChecked = _settings.CheckForUpdates;
        ChannelBox.SelectedIndex = _settings.UpdateChannel == UpdateChannel.PreRelease ? 1 : 0;
        _loading = false;

        if (_updater is not null) _updater.StatusChanged += OnStatusChanged;
        if (_dashboard is not null) _dashboard.StatusChanged += OnStatusChanged;
        _presenceTimer.Start(); // the user can install, remove or edit the dashboard while the page is open
        Refresh();

        if (_settings.CheckForUpdates && _claimAutoCheck())
            Check(manual: false);
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e)
    {
        _presenceTimer.Stop();
        if (_updater is not null) _updater.StatusChanged -= OnStatusChanged;
        if (_dashboard is not null) _dashboard.StatusChanged -= OnStatusChanged;
    }

    private void OnStatusChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(Refresh));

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

    private void DashNotNow_Click(object sender, RoutedEventArgs e)
    {
        _settings.SuggestSystemMonitor = false;
        _save();
        Refresh();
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

    private void Refresh()
    {
        var busy = IsBusy(_updater?.Status.Stage) || IsBusy(_dashboard?.Status.Stage);
        CheckButton.IsEnabled = !busy && (_updater is not null || _dashboard is not null);
        ChannelBox.IsEnabled = !busy;
        RefreshPlugin();
        RefreshDashboard();
    }

    private void RefreshPlugin()
    {
        if (_updater is null)
        {
            Show(PluginNotice, "Update checks are off: this build's version is not X.Y.Z.");
            PluginActions.Visibility = Visibility.Collapsed;
            return;
        }

        var status = _updater.Status;
        Show(PluginNotice, UpdateNotice.Text(status));
        Show(PluginInstallButton, status.Stage is UpdateStage.Available or UpdateStage.InstallFailed
            && status.Release is not null && status.CannotInstallReason is null);
        Show(PluginRestartButton, status.Stage == UpdateStage.Installed);
        Show(PluginNotesLink, status.Release?.PageUrl is not null
            && status.Stage is UpdateStage.Available or UpdateStage.InstallFailed or UpdateStage.Installed);
        ShowIfAny(PluginActions);
    }

    private void RefreshDashboard()
    {
        if (_dashboard is null)
        {
            Show(DashPresence, null);
            Show(DashNotice, null);
            DashActions.Visibility = Visibility.Collapsed;
            return;
        }

        _presence = _dashboard.Presence();
        Show(DashPresence, _presence switch
        {
            { Kind: DashboardPresenceKind.Missing } => "Not installed.",
            { Kind: DashboardPresenceKind.Linked } =>
                "Its folder in DashTemplates links to another folder (a developer's copy), so it is not checked or changed from here.",
            { Version: { } version } => $"Installed: version {version}.",
            _ => "Installed; its version is unknown.",
        });

        var status = _dashboard.Status;
        // "Not now" hides the offer of a first install until the user checks by hand.
        var hidden = !DashboardNotice.IsCurrent(status, _presence)
            || (status.Stage == UpdateStage.Available && status.IsFirstInstall && !status.Manual && !_settings.SuggestSystemMonitor);
        Show(DashNotice, hidden ? null : DashboardNotice.Text(status));
        var offered = !hidden && status.Stage is UpdateStage.Available or UpdateStage.InstallFailed
            && status.Release?.CannotInstallReason is null
            && _presence.Kind != DashboardPresenceKind.Linked;
        DashInstallButton.Content = _presence.Kind == DashboardPresenceKind.Missing ? "Install" : "Update";
        Show(DashInstallButton, offered);
        Show(DashNotNowButton, offered && status.IsFirstInstall && _settings.SuggestSystemMonitor);
        Show(DashRestartButton, DashboardNotice.NeedsRestart(status));
        Show(DashNotesLink, !hidden && status.Release?.PageUrl is not null
            && status.Stage is UpdateStage.Available or UpdateStage.InstallFailed or UpdateStage.Installed);
        ShowIfAny(DashActions);
    }

    private static bool IsBusy(UpdateStage? stage) => stage is UpdateStage.Checking or UpdateStage.Installing;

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
