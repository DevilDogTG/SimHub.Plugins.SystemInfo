using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Updates;

public class UpdatePackageTests
{
    [Fact]
    public void Read_BothDlls_ReturnsThemByTheirAllowedNames()
    {
        var files = UpdatePackage.Read(Zip("devdogs.systeminfo.dll", UpdatePackage.CoreDll, "DevDogs.SystemInfo.INSTALL.txt"));

        Assert.Equal([UpdatePackage.PluginDll, UpdatePackage.CoreDll, "DevDogs.SystemInfo.INSTALL.txt"], files.Select(f => f.Name));
        Assert.Equal("new devdogs.systeminfo.dll", System.Text.Encoding.UTF8.GetString(files[0].Content));
    }

    [Theory]
    [InlineData("Newtonsoft.Json.dll")]
    [InlineData("sub/DevDogs.SystemInfo.dll")]
    [InlineData("..\\DevDogs.SystemInfo.dll")]
    [InlineData("DevDogs.SystemInfo.Other.dll")]
    public void Read_AnyOtherFile_Throws(string extra)
    {
        var ex = Assert.Throws<UpdateException>(() => UpdatePackage.Read(Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll, extra)));
        Assert.Contains("does not install", ex.Message);
    }

    [Fact]
    public void Read_MissingCoreDll_Throws()
    {
        var ex = Assert.Throws<UpdateException>(() => UpdatePackage.Read(Zip(UpdatePackage.PluginDll)));
        Assert.Equal("the zip has no DevDogs.SystemInfo.Core.dll", ex.Message);
    }

    [Fact]
    public void Read_SameFileTwice_Throws() =>
        Assert.Throws<UpdateException>(() => UpdatePackage.Read(Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll, UpdatePackage.PluginDll)));

    [Fact]
    public void Read_NotAZip_Throws()
    {
        var ex = Assert.Throws<UpdateException>(() => UpdatePackage.Read([1, 2, 3, 4]));
        Assert.Equal("the zip is damaged", ex.Message);
    }
}
