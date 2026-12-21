using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevDogs.SystemInfo.Core.Dashboards;

/// <summary>
/// An old copy of a dashboard: a zip that an update (<see cref="DashboardInstall.Install"/>) or SimHub's own import kept
/// of the dashboard it replaced.
/// </summary>
/// <param name="Path">The zip's full path.</param>
/// <param name="Time">When it was made: the time in its name, or the file's write time when the name holds no real date.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record DashboardBackup(
    string Path,
    DateTime Time,
    long Size)
{
    /// <summary>Gets the zip's file name.</summary>
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// What <see cref="DashboardBackups.Delete"/> did.
/// </summary>
/// <param name="Deleted">How many old copies are gone.</param>
/// <param name="Failed">How many could not be deleted, so are kept.</param>
/// <param name="FirstError">The first of those and why, or <see langword="null"/> when none failed.</param>
public sealed record DashboardBackupsDeleted(
    int Deleted,
    int Failed,
    string? FirstError);

/// <summary>
/// The old copies of a dashboard in SimHub's <c>DashTemplates</c> folder: each update keeps the dashboard it replaced
/// as <c>&lt;Name&gt;_&lt;yyyyMMdd_HHmmss&gt;.zip</c> there (docs/adr/ADR-0004), and they pile up. Found by exact name
/// only, and deleted only when the user asks.
/// </summary>
public static class DashboardBackups
{
    private const string StampFormat = "yyyyMMdd_HHmmss";

    /// <summary>
    /// Finds a dashboard's old copies: files named exactly <c>&lt;Name&gt;_&lt;yyyyMMdd&gt;_&lt;HHmmss&gt;.zip</c> or
    /// <c>..._&lt;n&gt;.zip</c> (the extension in any case). Other dashboards' zips, look-alikes such as
    /// <c>&lt;Name&gt; Test_....zip</c>, and folders are not old copies.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The old copies, newest first; none when the folder is missing or cannot be read.</returns>
    public static IReadOnlyList<DashboardBackup> Find(string templates, DashboardProduct product)
    {
        var pattern = NamePattern(product);
        var found = new List<(DashboardBackup Backup, int Copy)>();
        try
        {
            if (!Directory.Exists(templates))
            {
                return [];
            }

            foreach (var path in Directory.EnumerateFiles(templates, product.Name + "_*"))
            {
                var match = pattern.Match(System.IO.Path.GetFileName(path));
                if (!match.Success)
                {
                    continue;
                }

                try
                {
                    var file = new FileInfo(path);
                    var time = DateTime.TryParseExact(
                        match.Groups["stamp"].Value, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamped)
                        ? stamped
                        : file.LastWriteTime;
                    var copy = !match.Groups["copy"].Success
                        ? 1
                        : int.TryParse(match.Groups["copy"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
                    found.Add((new DashboardBackup(path, time, file.Length), copy));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // gone or locked since the folder was listed: not listed now
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder cannot be read now: what was found so far
        }

        return found
            .OrderByDescending(f => f.Backup.Time)
            .ThenByDescending(f => f.Copy)
            .ThenBy(f => f.Backup.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Backup)
            .ToList();
    }

    /// <summary>
    /// Says how many old copies there are and how much space they take: <c>None</c>, <c>1 zip, 659 KB</c>,
    /// <c>7 zips, 9.0 MB</c>.
    /// </summary>
    /// <param name="backups">The old copies.</param>
    /// <returns>The line for the page.</returns>
    public static string Summary(IReadOnlyCollection<DashboardBackup> backups)
    {
        if (backups.Count == 0)
        {
            return "None";
        }

        var count = backups.Count.ToString(CultureInfo.InvariantCulture);
        return $"{count} {(backups.Count == 1 ? "zip" : "zips")}, {Size(backups.Sum(b => b.Size))}";
    }

    /// <summary>
    /// Deletes old copies one by one through <paramref name="deleter"/>. A file that is already gone counts as deleted; a
    /// file the deleter fails on, or leaves in place, is kept and the rest are still deleted.
    /// </summary>
    /// <param name="backups">The old copies, from <see cref="Find"/>.</param>
    /// <param name="deleter">Deletes one file (the plugin moves it to the Recycle Bin); throws when it cannot.</param>
    /// <returns>How many are gone, how many are kept, and the first failure.</returns>
    public static DashboardBackupsDeleted Delete(IEnumerable<DashboardBackup> backups, Action<string> deleter)
    {
        var deleted = 0;
        var failed = 0;
        string? firstError = null;
        foreach (var backup in backups)
        {
            string? error;
            try
            {
                if (File.Exists(backup.Path))
                {
                    deleter(backup.Path);
                }

                error = File.Exists(backup.Path) ? "it is still there" : null;
            }
            catch (Exception ex)
            {
                // the deleter is the plugin's (the Recycle Bin): whatever it throws, the file is kept
                error = ex.Message;
            }

            if (error is null)
            {
                deleted++;
            }
            else
            {
                failed++;
                firstError ??= $"{backup.Name}: {error}";
            }
        }

        return new DashboardBackupsDeleted(deleted, failed, firstError);
    }

    /// <summary>A size as Explorer shows it (1024-based): whole KB below 1 MB, then MB and GB with one decimal.</summary>
    internal static string Size(long bytes)
    {
        const double Kilo = 1024;
        const double Mega = Kilo * 1024;
        const double Giga = Mega * 1024;
        return bytes switch
        {
            >= (long)Giga => (bytes / Giga).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
            >= (long)Mega => (bytes / Mega).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
            _ => Math.Ceiling(bytes / Kilo).ToString("0", CultureInfo.InvariantCulture) + " KB",
        };
    }

    /// <summary>
    /// The exact name of an old copy: the dashboard's name as is, ASCII digits only (.NET's <c>\d</c> also takes Thai
    /// and other digits), <c>.zip</c> in any case.
    /// </summary>
    private static Regex NamePattern(DashboardProduct product) =>
        new("^" + Regex.Escape(product.Name) + "_(?<stamp>[0-9]{8}_[0-9]{6})(_(?<copy>[0-9]+))?\\.(?i:zip)$", RegexOptions.CultureInvariant);
}
