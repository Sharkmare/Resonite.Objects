#if ENGINE
using FrooxEngine;
using Resonite.Assets.Packages;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;

namespace Resonite.Objects.EngineTests;

// A record read as text and saved again is proven the same object by the engine itself: both packages are loaded,
// the engine saves each loaded object (Slot.SaveObject, every member of every component), and the two saves must
// differ in nothing but the ids each load assigns again.
[Collection(OfflineEngineCollection.Name)]
public class RecordReaderEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    private readonly OfflineEngine _engine = fixture.Engine;
    private static Code.Catalogs.Catalog GltfCatalog { get; } = Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    public static TheoryData<string> Examples()
    {
        var examples = new TheoryData<string>();
        foreach (string path in Directory.GetFiles(Path.Combine(RepositoryPaths.Root, "examples"), "*.rcode").Order())
            examples.Add(Path.GetFileName(path));
        return examples;
    }

    public static TheoryData<string> GltfFixtureNames()
    {
        var names = new TheoryData<string>();
        foreach (string name in new[] { "morph_target_weights", "default_pbr_factors", "occlusion_texture", "alpha_modes", "double_sided", "unlit", "normal_scale", "second_uv_set", "emissive_strength", "sampler_wrap_mode", "sampler_filter", "texture_transform" })
            names.Add(name);
        return names;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void An_example_read_back_is_the_same_object_in_the_engine(string example)
    {
        string original = TempPackage();
        var record = SaveTestSupport.Save(File.ReadAllText(RepositoryPaths.Example(example)));
        ObjectSaver.Write(record, "Example", original);
        AssertSameInEngine(original, SaveTestSupport.Catalog);
    }

    [Theory]
    [MemberData(nameof(GltfFixtureNames))]
    public void A_gltf_package_read_back_is_the_same_object_in_the_engine(string fixtureName)
    {
        var (_, original) = GltfFixtures.Write(fixtureName, GltfCatalog, SaveTestSupport.Profile);
        AssertSameInEngine(original, GltfCatalog);
    }

    // The control: a package whose read-back text was changed by one value is a different object to the engine.
    [Fact]
    public void A_changed_read_back_is_a_different_object_in_the_engine()
    {
        string original = TempPackage();
        var record = SaveTestSupport.Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));
        ObjectSaver.Write(record, "Example", original);
        string text = RecordReader.Read(record, SaveTestSupport.Catalog).Replace("Metallic = 0.1", "Metallic = 0.2", StringComparison.Ordinal);
        Assert.NotEmpty(EngineDifferences(original, text, SaveTestSupport.Catalog));
    }

    private void AssertSameInEngine(string original, Code.Catalogs.Catalog catalog)
    {
        AssetsTree record;
        using (var package = ResonitePackage.Open(original))
            record = package.ReadMainTree();
        string text = RecordReader.Read(record, catalog);
        var differences = EngineDifferences(original, text, catalog);
        Assert.True(differences.Count == 0, string.Join("\n", differences) + "\n" + text);
    }

    private IReadOnlyList<string> EngineDifferences(string original, string text, Code.Catalogs.Catalog catalog)
    {
        AssetsTree record;
        using (var package = ResonitePackage.Open(original))
            record = package.ReadMainTree();
        var outcome = ObjectSaver.Build(text, catalog, SaveProfile.FromRecord(record));
        Assert.True(outcome.Tree is not null, string.Join("\n", outcome.Check.Findings));
        string readBack = TempPackage();
        WithAssetsOf(original, outcome.Tree!, readBack);
        try
        {
            return RecordEquality.Differences(SavedByEngine(original), SavedByEngine(readBack));
        }
        finally
        {
            File.Delete(original);
            File.Delete(readBack);
        }
    }

    // The read-back package carries the original's assets, so both loads find the same meshes and images.
    private static void WithAssetsOf(string source, AssetsTree tree, string path)
    {
        using var package = ResonitePackage.Open(source);
        using var writer = ResonitePackageWriter.Create(path);
        foreach (string signature in package.AssetSignatures)
            writer.WriteAsset(package.ReadAsset(signature));
        writer.WriteMainObject(tree, "Read Back");
    }

    private AssetsTree SavedByEngine(string package)
    {
        Slot root = _engine.LoadPackage(package);
        string saved = Path.Combine(Path.GetTempPath(), $"engine_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Frames(SettleFrames);
            _engine.Modify(() => Elements.Core.DataTreeConverter.Save(root.SaveObject(DependencyHandling.BreakAll).Root, saved, Elements.Core.DataTreeConverter.Compression.Brotli));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(saved);
        }
    }

    private static string TempPackage() => Path.Combine(Path.GetTempPath(), $"read_back_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
}
#endif
