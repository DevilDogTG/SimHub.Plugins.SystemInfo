using System.Diagnostics;
using DevDogs.SystemInfo.Core.Processes;

namespace DevDogs.SystemInfo;

/// <summary>Asks Windows for processes by name. Called from a 2 s timer, never from SimHub's per-frame <c>DataUpdate</c>.</summary>
internal sealed class SystemProcessProbe : IProcessProbe
{
    public bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
            process.Dispose(); // each holds an OS handle until disposed
        return processes.Length > 0;
    }
}
