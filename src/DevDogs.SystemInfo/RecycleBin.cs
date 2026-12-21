using Microsoft.VisualBasic.FileIO;

namespace DevDogs.SystemInfo;

/// <summary>
/// Moves files to the Windows Recycle Bin rather than deleting them for good, so an old dashboard copy deleted from the
/// page can still be restored (Core's <c>DashboardBackups.Delete</c> takes this as its deleter).
/// </summary>
internal static class RecycleBin
{
    /// <summary>
    /// Moves a file to the Recycle Bin, without asking: Windows shows a dialog only when it cannot.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <exception cref="System.Exception">The file was not moved (in use, no access, or the dialog was cancelled).</exception>
    public static void Send(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
}
