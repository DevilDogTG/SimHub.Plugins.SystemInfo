namespace DevDogs.SystemInfo.Core.Processes;

/// <summary>Asks the OS whether a process is running; injectable so the watcher can be tested without real processes.</summary>
public interface IProcessProbe
{
    /// <summary>Whether at least one process with this name runs.</summary>
    /// <param name="name">Process name without <c>.exe</c>, as <c>Process.GetProcessesByName</c> takes it.</param>
    bool IsRunning(string name);
}
