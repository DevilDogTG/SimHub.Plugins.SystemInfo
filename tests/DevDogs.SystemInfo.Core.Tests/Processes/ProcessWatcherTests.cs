using DevDogs.SystemInfo.Core.Processes;

namespace DevDogs.SystemInfo.Core.Tests.Processes;

public class ProcessWatcherTests
{
    /// <summary>Processes in <see cref="Running"/> run (case-insensitively, like Windows); counts every probe.</summary>
    private sealed class FakeProbe : IProcessProbe
    {
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Failing { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Probed { get; } = [];

        public bool IsRunning(string name)
        {
            Probed.Add(name);
            if (Failing.Contains(name)) throw new InvalidOperationException("access denied");
            return Running.Contains(name);
        }
    }

    private readonly FakeProbe _probe = new();

    private ProcessWatcher Start(string? list = ProcessNames.Default)
    {
        var watcher = new ProcessWatcher(_probe);
        watcher.Watch(list);
        return watcher;
    }

    [Fact]
    public void Key_is_Process_name_Running()
    {
        Assert.Equal("Process.obs64.Running", ProcessNames.RunningKey("obs64"));
    }

    [Fact]
    public void Default_settings_watch_obs64()
    {
        Assert.Equal("obs64", new PluginSettings().WatchedProcesses);
        Assert.Equal(["obs64"], ProcessNames.Parse(new PluginSettings().WatchedProcesses));
    }

    [Theory]
    [InlineData("obs64", new[] { "obs64" })]
    [InlineData(" obs64.exe , Discord;\r\nSpotify.EXE\n", new[] { "obs64", "Discord", "Spotify" })]
    [InlineData("obs64, OBS64, obs64.exe", new[] { "obs64" })]
    [InlineData("Some App.exe", new[] { "Some App" })]
    [InlineData(" , ;\n.exe", new string[0])]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void Parses_the_list_the_user_typed(string? text, string[] expected)
    {
        Assert.Equal(expected, ProcessNames.Parse(text));
    }

    [Fact]
    public void Watched_names_start_not_running_before_the_first_probe()
    {
        var watcher = Start("obs64, Discord");

        Assert.Equal(["Process.obs64.Running", "Process.Discord.Running"], watcher.Values.Keys);
        Assert.All(watcher.Values.Values, Assert.False);
        Assert.Empty(_probe.Probed);
    }

    [Fact]
    public void Follows_the_process_starting_and_stopping()
    {
        var watcher = Start();
        const string key = "Process.obs64.Running";

        watcher.Tick();
        Assert.False(watcher.IsRunning(key));

        _probe.Running.Add("obs64");
        watcher.Tick();
        Assert.True(watcher.IsRunning(key));
        Assert.True(watcher.Values[key]);

        _probe.Running.Clear();
        watcher.Tick();
        Assert.False(watcher.IsRunning(key));
    }

    [Fact]
    public void Each_tick_probes_each_name_once()
    {
        var watcher = Start("obs64, Discord");

        watcher.Tick();
        watcher.Tick();

        Assert.Equal(["obs64", "Discord", "obs64", "Discord"], _probe.Probed);
    }

    [Fact]
    public void A_failing_probe_counts_as_not_running_and_is_reported()
    {
        var watcher = Start("obs64, Discord");
        var failures = new List<string>();
        watcher.ProbeFailed += (name, _) => failures.Add(name);
        _probe.Running.UnionWith(["obs64", "Discord"]);
        _probe.Failing.Add("obs64");

        watcher.Tick();

        Assert.False(watcher.IsRunning("Process.obs64.Running"));
        Assert.True(watcher.IsRunning("Process.Discord.Running"));
        Assert.Equal(["obs64"], failures);
    }

    [Fact]
    public void Changing_the_list_returns_only_new_keys_and_turns_dropped_ones_false()
    {
        var watcher = Start("obs64");
        _probe.Running.UnionWith(["obs64", "Discord"]);
        watcher.Tick();

        var added = watcher.Watch("Discord, OBS64");
        Assert.Equal(["Process.Discord.Running"], added); // OBS64 is obs64: no second property

        watcher.Watch("Discord");
        watcher.Tick();

        Assert.False(watcher.IsRunning("Process.obs64.Running"));
        Assert.True(watcher.IsRunning("Process.Discord.Running"));
        Assert.Equal(["Process.obs64.Running", "Process.Discord.Running"], watcher.Values.Keys);
    }

    [Fact]
    public void Unknown_key_is_not_running()
    {
        Assert.False(Start().IsRunning("Process.nothing.Running"));
    }
}
