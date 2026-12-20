#if ENGINE
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>A material override loaded by the engine holds its members and drives its field.</summary>
[Collection(OfflineEngineCollection.Name)]
public class GltfMaterialOverrideEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3, PanFrames = 6;
    private const double FrameSeconds = 1.0 / 60.0;
    private const float Tolerance = 1e-4f;
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void The_toon_override_loads_with_its_members_and_textures()
    {
        WithOverride(root =>
        {
            var material = root.GetComponentInChildren<XiexeToonMaterial>();
            Assert.NotNull(material);
            Assert.Null(root.GetComponentInChildren<PBS_Metallic>());
            Assert.Equal(new colorX(0.25f, 0.5f, 0.75f, 1f, ColorProfile.Linear), material.Color.Value);
            Assert.Equal(0.375f, material.Glossiness.Value);
            Assert.Equal(0.625f, material.RimIntensity.Value);
            Assert.Equal(0.2f, material.OutlineWidth.Value);
            Assert.Equal(XiexeToonMaterial.OutlineStyle.Lit, material.Outline.Value);
            Assert.True(material.UseVertexColors.Value);
            Assert.Equal(GltfFixtures.ImageUrl(GltfMetallicMapFixtures.Fixture, 0), Assert.IsType<StaticTexture2D>(material.MainTexture.Target).URL.Value?.ToString());
            var metallic = Assert.IsType<StaticTexture2D>(material.MetallicGlossMap.Target);
            Assert.Equal(ColorProfile.Linear, metallic.PreferredProfile.Value);
            Assert.NotEqual(GltfFixtures.ImageUrl(GltfMetallicMapFixtures.Fixture, 0), metallic.URL.Value?.ToString());
            Assert.Equal(ColorProfile.Linear, Assert.IsType<StaticTexture2D>(material.OcclusionMap.Target).PreferredProfile.Value);
        });
    }

    // Proven by the effect: the offset moves by speed times elapsed time.
    [Fact]
    public void The_panner_moves_the_texture_offset_as_frames_run()
    {
        WithOverride(root =>
        {
            var material = root.GetComponentInChildren<XiexeToonMaterial>();
            Assert.True(material.MainTextureOffset.IsDriven);
            float2 before = material.MainTextureOffset.Value;
            _engine.Frames(PanFrames);
            float2 moved = material.MainTextureOffset.Value - before;
            float2 expected = new float2(0.5f, -0.25f) * (float)(PanFrames * FrameSeconds);
            Assert.True(WrappedClose(moved.x, expected.x) && WrappedClose(moved.y, expected.y), $"moved {moved}, expected {expected}");
        });
    }

    // Repeat is 1, so a move of one whole unit leaves the offset where it was.
    private static bool WrappedClose(float moved, float expected)
    {
        float gap = MathF.Abs(moved - expected) % 1f;
        return gap < Tolerance || 1f - gap < Tolerance;
    }

    private void WithOverride(Action<Slot> check)
    {
        var options = new GltfPackageOptions { MaterialOverrides = GltfMaterialOverrides.Parse(GltfMaterialOverrideFixtures.ToonOverride) };
        var (_, package) = GltfFixtures.WriteFile(GltfFixtures.PathOf(GltfMetallicMapFixtures.Fixture), GltfCatalog, Profile, options);
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.LoadPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            GltfEngineReads.AssertAssetsInPackage(root, package);
            check(root);
            Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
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
