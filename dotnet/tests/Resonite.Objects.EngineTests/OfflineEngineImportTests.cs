#if ENGINE
using FrooxEngine;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;
using LayerCatalog = Resonite.Code.Catalogs.Catalog;

namespace Resonite.Objects.EngineTests;

// OfflineEngine.ImportPackage, apart from the layer tests that rely on it: every packdb asset the record names is moved
// into the local database, and the engine loads the asset the package holds. LoadPackage, which leaves the URLs as they
// are, is the contrast that shows the rewrite is what makes the clips arrive.
[Collection(OfflineEngineCollection.Name)]
public class OfflineEngineImportTests(OfflineEngineFixture fixture)
{
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly LayerCatalog Catalog = LayerCatalog.Load(LayerFixtures.Catalog);
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void An_imported_package_has_its_assets_in_the_local_database_and_they_load()
    {
        var stack = LayerFixtures.Stack();
        string package = TempPath(ObjectSaver.PackageExtension);
        LayerStackPackageWriter.Write(stack, package, Catalog, Profile);
        Slot root = _engine.ImportPackage(package);
        try
        {
            var providers = root.GetComponentsInChildren<StaticAnimationProvider>();
            Assert.Equal(1 + stack.Layers.Count, providers.Count);
            Assert.All(providers, provider => Assert.Equal("local", provider.URL.Value.Scheme));
            Assert.Equal(providers.Count, providers.Select(provider => provider.URL.Value).Distinct().Count());
            Assert.True(_engine.FramesUntil(() => providers.All(provider => provider.IsAssetAvailable), ClipLoadTimeout), "the clips did not load from the local database");
            // each provider holds the clip the package was written with
            var expected = new[] { stack.BaseClip! }.Concat(stack.Layers.Select(layer => layer.Clip)).ToDictionary(clip => clip.Name, clip => clip.Tracks.Count);
            foreach (var provider in providers)
            {
                var clip = provider.Asset.Data;
                Assert.True(expected.TryGetValue(clip.Name, out int tracks), $"a provider loaded a clip the package does not hold: {clip.Name}");
                Assert.Equal(tracks, clip.TrackCount);
                Assert.Equal(LayerFixtures.ClipSeconds, clip.GlobalDuration);
            }
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }

    [Fact]
    public void A_loaded_package_keeps_its_packdb_urls()
    {
        string package = TempPath(ObjectSaver.PackageExtension);
        LayerStackPackageWriter.Write(LayerFixtures.Stack(), package, Catalog, Profile);
        Slot root = _engine.LoadPackage(package);
        try
        {
            var providers = root.GetComponentsInChildren<StaticAnimationProvider>();
            Assert.NotEmpty(providers);
            Assert.All(providers, provider => Assert.Equal("packdb", provider.URL.Value.Scheme));
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }
}
#endif
