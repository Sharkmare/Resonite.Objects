using Resonite.Assets.DataTrees;
using Resonite.Assets.Packages;
using Resonite.Objects.Cli;
using Resonite.Objects.Saving;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

// A saved object is read back by Resonite.Assets, the independent reader of both containers.
public sealed class ContainerTests
{
    private static DataTreeDictionary Crate() => Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));

    [Fact]
    public void BrsonRecordReadsBackUnchanged()
    {
        var record = Crate();
        var path = TempPath(ObjectSaver.BrsonExtension);
        try
        {
            ObjectSaver.Write(record, "Supply Crate", path);
            var header = File.ReadAllBytes(path)[..4];
            Assert.Equal("FrDT"u8.ToArray(), header);
            Assert.Equal(DataTreeJson.ToJson(record), DataTreeJson.ToJson(DataTreeFile.Read(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PackageMainRecordReadsBackUnchanged()
    {
        var record = Crate();
        var path = TempPath(ObjectSaver.PackageExtension);
        try
        {
            ObjectSaver.Write(record, "Supply Crate", path);
            using var package = ResonitePackage.Open(path);
            Assert.Contains(PackageLayout.MainRecordId, package.RecordIds);
            Assert.Equal("Supply Crate", package.ReadRecord()["name"]?.GetValue<string>());
            Assert.Equal(DataTreeJson.ToJson(record), DataTreeJson.ToJson(package.ReadMainTree()));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnUnknownContainerIsRefused() =>
        Assert.Throws<ObjectSaveException>(() => ObjectSaver.FormatFor("crate.json"));

    [Fact]
    public void CliSavesAndReportsExitCodes()
    {
        var path = TempPath(ObjectSaver.PackageExtension);
        var unsaved = TempPath(ObjectSaver.BrsonExtension);
        var broken = TempPath(".rcode");
        File.WriteAllText(broken, "object Broken { NoSuchComponent }");
        try
        {
            string[] common = ["--catalog", RepositoryPaths.TestCatalog, "--profile", RepositoryPaths.Profile];
            var output = new StringWriter();
            var errors = new StringWriter();

            Assert.Equal(Program.Saved, Program.Run(["save", RepositoryPaths.Example("crate.rcode"), "--out", path, .. common], output, errors));
            Assert.True(File.Exists(path));
            Assert.Equal(Program.FoundErrors, Program.Run(["save", broken, "--out", unsaved, .. common], output, errors));
            Assert.False(File.Exists(unsaved));
            Assert.Equal(Program.Misuse, Program.Run(["save", RepositoryPaths.Example("crate.rcode"), "--out", "crate.json", .. common], output, errors));
            Assert.Equal(Program.Misuse, Program.Run(["save", RepositoryPaths.Example("crate.rcode"), "--catalog", RepositoryPaths.TestCatalog], output, errors));
            Assert.Equal(Program.Misuse, Program.Run(["frobnicate"], output, errors));
        }
        finally
        {
            File.Delete(path);
            File.Delete(broken);
        }
    }

    [Fact]
    public void ProfileFromAnEngineRecordMatchesTheShippedProfile()
    {
        var fromRecord = SaveProfile.FromRecord(Crate());
        Assert.Equal(Profile.VersionNumber, fromRecord.VersionNumber);
        Assert.Equal(Profile.FeatureFlags, fromRecord.FeatureFlags);
    }
}
