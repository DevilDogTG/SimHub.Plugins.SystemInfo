using System.Text;
using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Updates;

public class PluginFileSwapTests
{
    private static IReadOnlyList<PackageFile> NewFiles() =>
        UpdatePackage.RequiredFiles.Select(n => new PackageFile(n, Encoding.UTF8.GetBytes("new " + n))).ToList();

    [Fact]
    public void Install_ReplacesTheFilesAndKeepsTheOldOnesAside()
    {
        using var folder = PluginFolder();

        PluginFileSwap.Install(folder.Path, NewFiles(), 42);

        Assert.Equal("new " + UpdatePackage.PluginDll, folder.Read(UpdatePackage.PluginDll));
        Assert.Equal("old " + UpdatePackage.CoreDll, folder.Read(UpdatePackage.CoreDll + ".42.update-old"));
        Assert.Equal(4, folder.Names().Count);
    }

    [Fact]
    public void Install_NoPluginInFolder_Throws()
    {
        using var folder = new TempFolder();

        Assert.Throws<UpdateException>(() => PluginFileSwap.Install(folder.Path, NewFiles(), 1));
        Assert.Empty(folder.Names());
    }

    [Fact]
    public void Install_FileThatCannotBeReplaced_RollsBack()
    {
        using var folder = PluginFolder();
        var core = Path.Combine(folder.Path, UpdatePackage.CoreDll);
        // A file open without delete sharing cannot be renamed: the second step fails after the first was placed.
        using (new FileStream(core, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<UpdateException>(() => PluginFileSwap.Install(folder.Path, NewFiles(), 7));
        }

        Assert.Equal("old " + UpdatePackage.PluginDll, folder.Read(UpdatePackage.PluginDll));
        Assert.Equal("old " + UpdatePackage.CoreDll, folder.Read(UpdatePackage.CoreDll));
        Assert.Equal(2, folder.Names().Count);
    }

    [Fact]
    public void RemoveLeftovers_DeletesOnlyThisPluginsUpdateFiles()
    {
        using var folder = PluginFolder();
        foreach (var name in new[]
                 {
                     UpdatePackage.PluginDll + ".5.update-old",
                     UpdatePackage.CoreDll + ".5.update-new",
                     "DevDogs.SystemInfo.Other.dll.5.update-old",
                     "DevDogs.TruckSimulator.dll.5.update-old",
                 })
        {
            File.WriteAllText(Path.Combine(folder.Path, name), "x");
        }

        Assert.Equal(2, PluginFileSwap.RemoveLeftovers(folder.Path));
        Assert.Equal(
            ["DevDogs.SystemInfo.Core.dll", "DevDogs.SystemInfo.Other.dll.5.update-old", "DevDogs.SystemInfo.dll", "DevDogs.TruckSimulator.dll.5.update-old"],
            folder.Names());
    }
}
