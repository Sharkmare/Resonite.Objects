#if ENGINE
using System.Text.Json.Nodes;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using Resonite.Assets.Packages;
using Renderite.Shared;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

[Collection(OfflineEngineCollection.Name)]
public class GltfLightEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    private const float DirectionTolerance = 1e-5f;
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static readonly float[] NodeRotation = [0.1f, 0.2f, 0.3f, 0.9273618f];

    [Fact]
    public void A_spot_light_loads_with_the_files_values_shining_down_the_nodes_minus_z()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject
        {
            ["type"] = "spot", ["color"] = new JsonArray(1, 0.5, 0.25), ["intensity"] = 20, ["range"] = 7.5,
            ["spot"] = new JsonObject { ["innerConeAngle"] = 0.25, ["outerConeAngle"] = 0.5 },
        }, node => node["rotation"] = new JsonArray([.. NodeRotation.Select(part => JsonValue.Create(part))]));
        WithLoaded(variant, [.. GltfLightText.LossNames], (root, _) =>
        {
            var light = Assert.Single(root.GetComponentsInChildren<Light>());
            Assert.Equal(LightType.Spot, light.LightType.Value);
            Assert.Equal(20f, light.Intensity.Value);
            Assert.Equal(new colorX(1f, 0.5f, 0.25f, 1f, ColorProfile.Linear), light.Color.Value);
            Assert.Equal(7.5f, light.Range.Value);
            Assert.Equal((float)(2 * 0.5 * 180 / Math.PI), light.SpotAngle.Value);
            Assert.Equal("Triangle", light.Slot.Parent.Name);

            var rotation = new System.Numerics.Quaternion(NodeRotation[0], NodeRotation[1], NodeRotation[2], NodeRotation[3]);
            var gltfDirection = System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, System.Numerics.Quaternion.Normalize(rotation));
            var expected = new float3(-gltfDirection.X, gltfDirection.Y, gltfDirection.Z);
            float3 shining = light.Slot.LocalDirectionToGlobal(float3.Forward);
            Assert.True(MathX.Distance(expected, shining) < DirectionTolerance, $"the light shines along {shining}, the file's light along {expected}");
        });
    }

    [Fact]
    public void A_directional_light_loads_with_its_value_past_the_renderers_clamp()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "directional", ["intensity"] = 4098, ["color"] = new JsonArray(0.7758222, 0.47932017, 0.2383975) });
        WithLoaded(variant, [GltfLightText.PhotometricIntensity, GltfLightText.IntensityClamped], (root, _) =>
        {
            var light = Assert.Single(root.GetComponentsInChildren<Light>());
            Assert.Equal(LightType.Directional, light.LightType.Value);
            Assert.Equal(4098f, light.Intensity.Value);
            Assert.Equal(new colorX(0.7758222f, 0.47932017f, 0.2383975f, 1f, ColorProfile.Linear), light.Color.Value);
        });
    }

    [Fact]
    public void Each_skin_gets_its_own_mesh_with_that_skins_bones()
    {
        WithLoaded(GltfSceneFixtures.SkinnedTwice(), [], (root, package) =>
        {
            var first = Renderer(root, "Body");
            var second = Renderer(root, "Second Body");
            Assert.Equal(["Hips", "Spine", "node 2"], BoneSlotNames(first));
            Assert.Equal(["node 2", "Spine", "Hips"], BoneSlotNames(second));
            MeshX firstMesh = MeshOf(first, package), secondMesh = MeshOf(second, package);
            Assert.Equal(3, firstMesh.BoneCount);
            Assert.Equal(Enumerable.Range(0, 3).Select(bone => firstMesh.GetBone(bone).Name).Reverse(), Enumerable.Range(0, 3).Select(bone => secondMesh.GetBone(bone).Name));
            Assert.Equal(firstMesh.VertexCount, secondMesh.VertexCount);
        });
    }

    [Fact]
    public void A_node_without_a_skin_gets_a_mesh_without_bones_and_the_skinned_node_keeps_them()
    {
        WithLoaded(GltfSceneFixtures.SkinnedAndStatic(), [], (root, package) =>
        {
            var skinned = Renderer(root, "Body");
            var staticRenderer = Assert.Single(root.FindChild("Static Body").GetComponents<MeshRenderer>());
            Assert.IsNotType<SkinnedMeshRenderer>(staticRenderer);
            MeshX skinnedMesh = MeshOf(skinned, package), staticMesh = MeshOf(staticRenderer, package);
            Assert.Equal(3, skinnedMesh.BoneCount);
            Assert.True(skinnedMesh.HasBoneBindings);
            Assert.Equal(0, staticMesh.BoneCount);
            Assert.False(staticMesh.HasBoneBindings);
            Assert.Equal(skinnedMesh.VertexCount, staticMesh.VertexCount);
        });
    }

    private static SkinnedMeshRenderer Renderer(Slot root, string slotName) => Assert.Single(root.FindChild(slotName).GetComponents<SkinnedMeshRenderer>());

    private static string[] BoneSlotNames(SkinnedMeshRenderer renderer) => [.. renderer.Bones.Select(bone => bone.Name)];

    private static MeshX MeshOf(MeshRenderer renderer, string package)
    {
        using var opened = ResonitePackage.Open(package);
        byte[] bytes = opened.ReadAsset(PackageLayout.SignatureFromUrl(((StaticMesh)renderer.Mesh.Target).URL.Value.ToString())!);
        return new MeshX(new MemoryStream(bytes));
    }

    private void WithLoaded(string gltfPath, string[] lightLosses, Action<Slot, string> check)
    {
        var (_, package) = GltfFixtures.WriteFile(gltfPath, GltfCatalog, Profile, new GltfPackageOptions { LightLosses = lightLosses });
        int refusedBefore = _engine.RefusedDownloads.Count, swallowedBefore = _engine.SwallowedExceptions.Count;
        Slot root = _engine.LoadPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            GltfEngineReads.AssertAssetsInPackage(root, package);
            check(root, package);
            Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
            Assert.Equal(Array.Empty<string>(), _engine.SwallowedExceptions.Skip(swallowedBefore).ToArray());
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
