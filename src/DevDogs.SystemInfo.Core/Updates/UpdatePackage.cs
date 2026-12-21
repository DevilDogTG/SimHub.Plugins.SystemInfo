using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace DevDogs.SystemInfo.Core.Updates;

/// <summary>
/// A file taken from a package: a plugin file as it goes into the SimHub folder, or a dashboard file by its path inside
/// the dashboard's folder.
/// </summary>
/// <param name="Name">The file name (plugin) or relative path with <c>/</c> between folders (dashboard).</param>
/// <param name="Content">The bytes.</param>
public sealed record PackageFile(
    string Name,
    byte[] Content);

/// <summary>
/// What the plugin's release zip may hold, and reading it (docs/adr/ADR-0004).
/// </summary>
public static class UpdatePackage
{
    /// <summary>The largest file the plugin takes from a zip, in bytes.</summary>
    private const long MaxFileSize = 20 * 1024 * 1024;

    /// <summary>The plugin's DLL, the one SimHub loads.</summary>
    public const string PluginDll = "DevDogs.SystemInfo.dll";

    /// <summary>The plugin's Core DLL.</summary>
    public const string CoreDll = "DevDogs.SystemInfo.Core.dll";

    /// <summary>
    /// The files an update may write into the SimHub folder. A release that adds a file needs its name here in the
    /// release before it (or a manual install once).
    /// </summary>
    public static IReadOnlyList<string> AllowedFiles { get; } =
    [
        PluginDll,
        CoreDll,
        "DevDogs.SystemInfo.INSTALL.txt",
        "DevDogs.SystemInfo.LICENSE.txt",
    ];

    /// <summary>The files every update must hold.</summary>
    public static IReadOnlyList<string> RequiredFiles { get; } = [PluginDll, CoreDll];

    /// <summary>
    /// Reads the plugin files from a release zip: every entry at the root, named in <see cref="AllowedFiles"/>, at most
    /// once, and both DLLs present.
    /// </summary>
    /// <param name="zip">The zip's bytes.</param>
    /// <returns>The files, named as in <see cref="AllowedFiles"/>.</returns>
    /// <exception cref="UpdateException">The zip is damaged or holds anything else.</exception>
    public static IReadOnlyList<PackageFile> Read(byte[] zip)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
            var files = new List<PackageFile>();
            foreach (var entry in archive.Entries)
            {
                var name = AllowedFiles.FirstOrDefault(f => string.Equals(f, entry.FullName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UpdateException($"the zip holds {entry.FullName}, which this version does not install");
                if (files.Any(f => f.Name == name))
                {
                    throw new UpdateException($"the zip holds {name} twice");
                }

                files.Add(new PackageFile(name, ReadEntry(entry, name, MaxFileSize)));
            }

            var missing = RequiredFiles.Where(r => files.All(f => f.Name != r)).ToList();
            if (missing.Count > 0)
            {
                throw new UpdateException("the zip has no " + string.Join(" or ", missing));
            }

            return files;
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException("the zip is damaged", ex);
        }
    }

    /// <summary>
    /// Reads one zip entry, refusing one larger than <paramref name="maxSize"/> whatever its header says.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="name">Its name, for the message.</param>
    /// <param name="maxSize">The largest content accepted, in bytes.</param>
    /// <param name="what">What the zip is, for the message: <c>package</c> or <c>backup</c>.</param>
    /// <returns>The content.</returns>
    /// <exception cref="UpdateException">The entry is larger.</exception>
    internal static byte[] ReadEntry(ZipArchiveEntry entry, string name, long maxSize, string what = "package")
    {
        if (entry.Length > maxSize)
        {
            throw new UpdateException($"{name} in the {what} is larger than expected");
        }

        using var stream = entry.Open();
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (content.Length + read > maxSize)
            {
                throw new UpdateException($"{name} in the {what} is larger than expected");
            }

            content.Write(buffer, 0, read);
        }

        return content.ToArray();
    }
}
