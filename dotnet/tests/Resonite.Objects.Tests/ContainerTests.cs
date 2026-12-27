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

    [Theory]
    [InlineData("import-gltf", ".gltf", """{ "asset": { "version": "1.0" } }""", "glTF version 1.0")]
    [InlineData("import-gltf", ".gltf", "{ not json", "glTF JSON cannot be read")]
    [InlineData("read", ".brson", "FrDT\0\0\0\0\u0003 not a Brotli stream", "Brotli")]
    public void A_file_the_asset_library_refuses_is_reported_not_thrown(string command, string extension, string content, string expected)
    {
        var path = TempPath(extension);
        File.WriteAllText(path, content);
        try
        {
            var errors = new StringWriter();
            string[] arguments = command == "read" ? [command, path, "--catalog", RepositoryPaths.TestCatalog]
                : [command, path, "--out", TempPath(ObjectSaver.PackageExtension), "--catalog", RepositoryPaths.TestCatalog, "--profile", RepositoryPaths.Profile];

            Assert.Equal(Program.Misuse, Program.Run(arguments, new StringWriter(), errors));
            Assert.Contains(expected, errors.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_package_with_a_wrong_checksum_is_reported_not_thrown()
    {
        var path = TempPath(ObjectSaver.PackageExtension);
        try
        {
            var errors = new StringWriter();
            Assert.Equal(Program.Saved, Program.Run(["save", RepositoryPaths.Example("crate.rcode"), "--out", path,
                "--catalog", RepositoryPaths.TestCatalog, "--profile", RepositoryPaths.Profile], new StringWriter(), errors));
            BreakChecksums(path);

            Assert.Equal(Program.Misuse, Program.Run(["read", path, "--catalog", RepositoryPaths.TestCatalog], new StringWriter(), errors));
            Assert.Contains("CRC32", errors.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void BreakChecksums(string path)
    {
        const int ChecksumOffset = 16;
        ReadOnlySpan<byte> centralHeader = [0x50, 0x4B, 0x01, 0x02];
        var bytes = File.ReadAllBytes(path);
        for (int at = 0; at <= bytes.Length - centralHeader.Length; at++)
            if (bytes.AsSpan(at, centralHeader.Length).SequenceEqual(centralHeader))
                bytes[at + ChecksumOffset] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    [Fact]
    public void ProfileFromAnEngineRecordMatchesTheShippedProfile()
    {
        var fromRecord = SaveProfile.FromRecord(Crate());
        Assert.Equal(Profile.VersionNumber, fromRecord.VersionNumber);
        Assert.Equal(Profile.FeatureFlags, fromRecord.FeatureFlags);
    }
}
