using System;
using System.Collections.Generic;

namespace DevDogs.SystemInfo.Core.Processes;

/// <summary>The watched-process list as the user types it, and the property keys it turns into.</summary>
public static class ProcessNames
{
    /// <summary>Watched when the user hasn't changed the list: OBS Studio (64-bit).</summary>
    public const string Default = "obs64";

    private static readonly char[] Separators = [',', ';', '\r', '\n'];

    /// <summary>
    /// Splits on <c>,</c> <c>;</c> or new lines, trims, drops a trailing <c>.exe</c> and blanks, and keeps the first of
    /// names that differ only in case (Windows process names are case-insensitive).
    /// </summary>
    public static IReadOnlyList<string> Parse(string? text)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4).TrimEnd();
            if (name.Length > 0 && seen.Add(name))
                names.Add(name);
        }
        return names;
    }

    /// <summary>The property key, published as <c>DDSystemInfoPlugin.Process.&lt;name&gt;.Running</c>.</summary>
    public static string RunningKey(string name) => $"Process.{name}.Running";
}
