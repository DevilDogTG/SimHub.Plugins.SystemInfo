using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.SystemInfo.Core.Updates;

namespace DevDogs.SystemInfo.Core.Dashboards;

/// <summary>
/// A backup of a dashboard: the zip that an update or a restore (<see cref="DashboardInstall.Install"/>) or SimHub's own
/// import kept of the dashboard it replaced.
/// </summary>
/// <param name="Path">The zip's full path.</param>
/// <param name="Time">When it was made, from its name (local time).</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Version">The <c>DashboardVersion</c> in the zip's own metadata; <see langword="null"/> when it has none or cannot be read.</param>
public sealed record DashboardBackup(
    string Path,
    DateTime Time,
    long Size,
    SemanticVersion? Version)
{
    /// <summary>Gets the zip's file name.</summary>
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// What <see cref="DashboardBackups.Delete"/> did.
/// </summary>
/// <param name="Deleted">How many backups are gone.</param>
/// <param name="Failed">How many could not be deleted, so are kept.</param>
/// <param name="FirstError">The first of those and why, or <see langword="null"/> when none failed.</param>
public sealed record DashboardBackupsDeleted(
    int Deleted,
    int Failed,
    string? FirstError);

/// <summary>
/// The backups of a dashboard in SimHub's <c>DashTemplates</c> folder (docs/adr/ADR-0004, backups): each update and
/// restore keeps the dashboard it replaces as <c>&lt;Name&gt;_&lt;yyyyMMdd_HHmmss&gt;.zip</c> there, the name SimHub gives
/// its own backups too, and they pile up. Found by exact name only, and deleted or restored only when the user asks.
/// </summary>
public static class DashboardBackups
{
    private const string StampFormat = "yyyyMMdd_HHmmss";

    /// <summary>The largest metadata file read for a backup's version, in bytes.</summary>
    private const long MaxMetadataSize = 1024 * 1024;

    /// <summary>
    /// Finds a dashboard's backups, with the version each holds: files named exactly
    /// <c>&lt;Name&gt;_&lt;yyyyMMdd&gt;_&lt;HHmmss&gt;.zip</c> or <c>..._&lt;n&gt;.zip</c> (any case, a real date and time).
    /// Other dashboards' zips, look-alikes such as <c>&lt;Name&gt; Test_....zip</c>, and folders are not backups.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The backups, newest first; none when the folder is missing or cannot be read.</returns>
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
                if (!match.Success
                    || !DateTime.TryParseExact(match.Groups["stamp"].Value, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                {
                    continue;
                }

                try
                {
                    var size = new FileInfo(path).Length;
                    var copy = !match.Groups["copy"].Success
                        ? 1
                        : int.TryParse(match.Groups["copy"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
                    found.Add((new DashboardBackup(path, time, size, ReadVersion(path, product)), copy));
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
    /// Says how many backups there are and how much space they take: <c>None</c>, <c>1 backup, 660 KB</c>,
    /// <c>8 backups, 5.2 MB</c>.
    /// </summary>
    /// <param name="backups">The backups.</param>
    /// <returns>The line for the page.</returns>
    public static string Summary(IReadOnlyCollection<DashboardBackup> backups)
    {
        if (backups.Count == 0)
        {
            return "None";
        }

        var count = backups.Count.ToString(CultureInfo.InvariantCulture);
        return $"{count} {(backups.Count == 1 ? "backup" : "backups")}, {Size(backups.Sum(b => b.Size))}";
    }

    /// <summary>
    /// Says when a backup was made, the same in every language: <c>21 Dec 2026 15:51</c>.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    public static string When(DateTime time) => time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Deletes backups one by one through <paramref name="deleter"/>. A file that is already gone counts as deleted; a
    /// file the deleter fails on, or leaves in place, is kept and the rest are still deleted.
    /// </summary>
    /// <param name="backups">The backups, from <see cref="Find"/>.</param>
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
    /// <param name="bytes">The size in bytes.</param>
    /// <returns>The text.</returns>
    public static string Size(long bytes)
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
    /// Reads the version in a backup's own <c>.djson.metadata</c>; <see langword="null"/> when there is none or the zip
    /// cannot be read.
    /// </summary>
    private static SemanticVersion? ReadVersion(string zip, DashboardProduct product)
    {
        try
        {
            // the stream has its own using: a damaged zip throws in ZipArchive's constructor, and the file must not stay
            // open (Delete could not move it then)
            using var stream = File.OpenRead(zip);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName, product.MetadataName, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length > MaxMetadataSize)
            {
                return null;
            }

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return DashboardInstall.ReadVersion(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// The exact name of a backup: the dashboard's name in any case, ASCII digits only (.NET's <c>\d</c> also takes Thai
    /// and other digits), <c>.zip</c> in any case.
    /// </summary>
    private static Regex NamePattern(DashboardProduct product) =>
        new("^" + Regex.Escape(product.Name) + "_(?<stamp>[0-9]{8}_[0-9]{6})(_(?<copy>[0-9]+))?\\.zip$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
