#if ENGINE
using System.Text.Json.Nodes;
using Elements.Core;
using FrooxEngine;
using Resonite.Assets.Gltf;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>A glTF scene's package, loaded by the engine, holds what the file holds.</summary>
[Collection(OfflineEngineCollection.Name)]
public class GltfSceneEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    public static TheoryData<string> Cases => new(GltfSceneCases.Names);

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_loaded_slots_are_the_node_tree(string scene) => WithLoaded(scene, (root, file, _) =>
    {
        var nodes = (JsonArray)file["nodes"]!;
        Assert.Equal(GltfSceneReads.Roots(file).Select(node => GltfSceneReads.Label(nodes, node)), GltfSceneReads.Children(root).Select(slot => slot.Name));
        foreach (var (node, slot) in GltfSceneReads.Pairs(root, file))
            Assert.Equal(GltfSceneReads.ChildIndices(nodes[node]!).Select(child => GltfSceneReads.Label(nodes, child)), slot.Children.Select(child => child.Name));
    });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_slot_holds_its_node_transform_mirrored_on_x(string scene) => WithLoaded(scene, (root, file, _) =>
    {
        foreach (var (node, slot) in GltfSceneReads.Pairs(root, file))
        {
            double[,] expected = GltfSceneReads.MirroredLocalMatrix(file["nodes"]![node]!);
            double largest = Math.Max(1, expected.Cast<double>().Max(Math.Abs));
            double error = GltfSceneReads.MatrixError(expected, slot.TRS);
            Assert.True(error <= GltfSceneReads.FloatTolerance * largest, $"{scene} node {node} ({slot.Name}): the slot's matrix is {error:G3} off the file's");
        }
    });

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_parts_transform_is_held_bit_for_bit(string scene) => WithLoaded(scene, (root, file, _) =>
    {
        foreach (var (node, slot) in GltfSceneReads.Pairs(root, file))
        {
            JsonNode description = file["nodes"]![node]!;
            if (description["translation"] is JsonArray translation)
                Assert.Equal(new float3(-(float)translation[0]!, (float)translation[1]!, (float)translation[2]!), slot.LocalPosition);
            // Slot.LocalRotation's setter keeps value.FastNormalized, so the slot holds it normalized.
            if (description["rotation"] is JsonArray rotation)
                Assert.Equal(new floatQ((float)rotation[0]!, -(float)rotation[1]!, -(float)rotation[2]!, (float)rotation[3]!).FastNormalized, slot.LocalRotation);
            if (description["scale"] is JsonArray scale)
                Assert.Equal(new float3((float)scale[0]!, (float)scale[1]!, (float)scale[2]!), slot.LocalScale);
        }
    });

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_node_with_a_mesh_renders_it_with_a_material_per_primitive(string scene) => WithLoaded(scene, (root, file, _) =>
    {
        var meshUrls = GltfSceneReads.MeshUrls(root);
        foreach (var (node, slot) in GltfSceneReads.Pairs(root, file))
        {
            var renderers = slot.GetComponents<MeshRenderer>();
            if (file["nodes"]![node]!["mesh"] is not JsonNode meshIndex)
            {
                Assert.Empty(renderers);
                continue;
            }
            var renderer = Assert.Single(renderers);
            Assert.Equal(meshUrls[(int)meshIndex], ((StaticMesh)renderer.Mesh.Target).URL.Value);
            Assert.Equal(GltfSceneReads.Primitives(file, (int)meshIndex).Count(), renderer.Materials.Count);
            Assert.All(renderer.Materials, material => Assert.NotNull(material));
        }
    });

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_package_holds_every_mesh_and_image_once(string scene) => WithLoaded(scene, (root, file, package) =>
    {
        using GltfFile source = GltfFile.Read(GltfSceneCases.Path(scene));
        int meshes = source.Count("meshes"), images = GltfSceneReads.DistinctImages(source);
        using var opened = ResonitePackage.Open(package);
        // the main object's tree is a package asset too
        Assert.Equal(meshes + images + 1, opened.AssetSignatures.Count());
        Assert.Equal(meshes, GltfSceneReads.MeshUrls(root).Count);
        Assert.Equal(images, root.GetComponentsInChildren<StaticTexture2D>().Select(texture => texture.URL.Value).Distinct().Count());
    });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_mesh_the_engine_reads_is_the_files_primitives(string scene) => WithLoaded(scene, (root, file, package) =>
    {
        using var opened = ResonitePackage.Open(package);
        using GltfFile source = GltfFile.Read(GltfSceneCases.Path(scene));
        var meshUrls = GltfSceneReads.MeshUrls(root);
        for (int mesh = 0; mesh < meshUrls.Count; mesh++)
        {
            byte[] bytes = opened.ReadAsset(PackageLayout.SignatureFromUrl(meshUrls[mesh].ToString())!);
            var engineMesh = new Elements.Assets.MeshX(new MemoryStream(bytes));
            var expected = GltfSceneReads.Elements(source, mesh);
            Assert.Equal(expected.Count, engineMesh.SubmeshCount);
            for (int submesh = 0; submesh < expected.Count; submesh++)
                Assert.Equal(expected[submesh], GltfSceneReads.Elements(engineMesh, submesh));
        }
    });

    private void WithLoaded(string scene, Action<Slot, JsonObject, string> check)
    {
        var (_, package) = GltfFixtures.WriteFile(GltfSceneCases.Path(scene), GltfCatalog, Profile, GltfSceneCases.Options(scene));
        JsonObject file = GltfSceneCases.Json(scene);
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.LoadPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            GltfEngineReads.AssertAssetsInPackage(root, package);
            check(root, file, package);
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

/// <summary>The scenes the engine tests load: Resonite.Assets fixtures and variants of them.</summary>
internal static class GltfSceneCases
{
    private static readonly Dictionary<string, (Func<string> Path, GltfPackageOptions Options)> All = new()
    {
        ["scene_parts"] = (() => GltfFixtures.PathOf(GltfSceneFixtures.SceneParts), new GltfPackageOptions { LeaveOut = new HashSet<string> { GltfLeaveOut.Cameras } }),
        ["alpha_modes"] = (() => GltfFixtures.PathOf("alpha_modes"), new GltfPackageOptions()),
        ["primitives"] = (() => GltfFixtures.PathOf(GltfSceneFixtures.Primitives), new GltfPackageOptions()),
        ["negative_scale_placed"] = (GltfSceneFixtures.PlacedNegativeScale, new GltfPackageOptions()),
        ["rotated_parts"] = (() => GltfFixtures.Variant("clean_triangle", file =>
        {
            file["nodes"]![0]!["translation"] = new JsonArray(0.25, -1.5, 2);
            file["nodes"]![0]!["rotation"] = new JsonArray(0.1, 0.2, 0.3, 0.9273618);
            file["nodes"]![0]!["scale"] = new JsonArray(2, 0.5, -1);
        }), new GltfPackageOptions()),
        // A column-major matrix: 40 degrees about (1, 2, 3), scale (1.5, 0.5, 2), at (0.3, -0.7, 1.1).
        ["rotated_matrix"] = (() => GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(RotatedMatrix())), new GltfPackageOptions()),
        ["unused_images"] = (() => GltfSceneFixtures.WithUnusedImages("normal_scale"), new GltfPackageOptions()),
    };

    private static readonly Dictionary<string, string> Paths = [];

    public static IEnumerable<string> Names => All.Keys;

    public static string Path(string scene)
    {
        if (!Paths.TryGetValue(scene, out string? path))
            Paths[scene] = path = All[scene].Path();
        return path;
    }

    public static GltfPackageOptions Options(string scene) => All[scene].Options;

    public static JsonObject Json(string scene)
    {
        using GltfFile file = GltfFile.Read(Path(scene));
        return JsonNode.Parse(file.Root.GetRawText())!.AsObject();
    }

    private static JsonNode[] RotatedMatrix()
    {
        double angle = 40 * Math.PI / 180, length = Math.Sqrt(14);
        double x = 1 / length, y = 2 / length, z = 3 / length, cos = Math.Cos(angle), sin = Math.Sin(angle), rest = 1 - cos;
        double[,] rotation =
        {
            { cos + x * x * rest, x * y * rest - z * sin, x * z * rest + y * sin },
            { y * x * rest + z * sin, cos + y * y * rest, y * z * rest - x * sin },
            { z * x * rest - y * sin, z * y * rest + x * sin, cos + z * z * rest },
        };
        double[] scale = [1.5, 0.5, 2], position = [0.3, -0.7, 1.1];
        var columnMajor = new List<JsonNode>();
        for (int column = 0; column < 4; column++)
            for (int row = 0; row < 4; row++)
                columnMajor.Add((float)(column == 3 ? (row == 3 ? 1 : position[row]) : row == 3 ? 0 : rotation[row, column] * scale[column]));
        return [.. columnMajor];
    }
}

/// <summary>Engine and file reads kept out of the test class, which xUnit reflects over before resolvers run.</summary>
internal static class GltfSceneReads
{
    // A transform rebuilt from float parts is off by a few float roundings of its largest element.
    public const double FloatTolerance = 1e-6;

    private const int TrianglesMode = 4, StripMode = 5, FanMode = 6, PointsMode = 0;

    public static IEnumerable<int> Roots(JsonObject file) => ChildIndices(file["scenes"]![(int?)file["scene"] ?? 0]!, "nodes");

    public static IEnumerable<int> ChildIndices(JsonNode node, string property = "children") =>
        node[property] is JsonArray children ? children.Select(child => (int)child!) : [];

    public static string Label(JsonArray nodes, int node) => (string?)nodes[node]!["name"] is { Length: > 0 } name ? name : $"node {node}";

    // The object's own children, less the Assets slot that holds what the nodes use.
    public static IEnumerable<Slot> Children(Slot root) => root.Children.Where(child => child.Name != "Assets");

    public static IEnumerable<(int Node, Slot Slot)> Pairs(Slot root, JsonObject file)
    {
        var pending = new Stack<(int, Slot)>(Roots(file).Zip(Children(root)));
        while (pending.TryPop(out var pair))
        {
            yield return pair;
            foreach (var child in ChildIndices(file["nodes"]![pair.Item1]!).Zip(pair.Item2.Children))
                pending.Push(child);
        }
    }

    // A package stores bytes once, so two images of the same bytes are one asset.
    public static int DistinctImages(GltfFile file) => Enumerable.Range(0, file.Count("images")).Select(image =>
    {
        var description = file.Item("images", image);
        if (description.TryGetProperty("bufferView", out var viewIndex))
        {
            var view = file.Item("bufferViews", viewIndex.GetInt32());
            int offset = view.TryGetProperty("byteOffset", out var start) ? start.GetInt32() : 0;
            return Convert.ToHexString(file.Buffer(view.GetProperty("buffer").GetInt32()).Span.Slice(offset, view.GetProperty("byteLength").GetInt32()));
        }
        return description.GetProperty("uri").GetString()!;
    }).Distinct().Count();

    public static List<Uri> MeshUrls(Slot root) =>
        [.. root.FindChild("Assets").FindChild("Meshes").Children.Select(holder => holder.GetComponent<StaticMesh>().URL.Value)];

    public static IEnumerable<JsonNode> Primitives(JsonObject file, int mesh) =>
        file["meshes"]![mesh]!["primitives"]!.AsArray().Where(primitive => ((int?)primitive!["mode"] ?? TrianglesMode) is PointsMode or TrianglesMode or StripMode or FanMode)!;

    /// <summary>The node's local matrix from the file, conjugated by diag(-1, 1, 1) into the engine's space.</summary>
    public static double[,] MirroredLocalMatrix(JsonNode node)
    {
        double[,] local = new double[4, 4];
        if (node["matrix"] is JsonArray matrix)
        {
            for (int column = 0; column < 4; column++)
                for (int row = 0; row < 4; row++)
                    local[row, column] = (float)matrix[column * 4 + row]!;
        }
        else
        {
            double[] t = node["translation"] is JsonArray translation ? [.. translation.Select(value => (double)(float)value!)] : [0, 0, 0];
            double[] q = node["rotation"] is JsonArray rotation ? [.. rotation.Select(value => (double)(float)value!)] : [0, 0, 0, 1];
            double[] s = node["scale"] is JsonArray scale ? [.. scale.Select(value => (double)(float)value!)] : [1, 1, 1];
            double[,] r = Rotation(q[0], q[1], q[2], q[3]);
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                    local[row, column] = r[row, column] * s[column];
                local[row, 3] = t[row];
            }
            local[3, 3] = 1;
        }
        for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
                local[row, column] *= (row == 0 ? -1 : 1) * (column == 0 ? -1 : 1);
        return local;
    }

    public static double MatrixError(double[,] expected, float4x4 actual)
    {
        float[] engine = [actual.m00, actual.m01, actual.m02, actual.m03, actual.m10, actual.m11, actual.m12, actual.m13,
            actual.m20, actual.m21, actual.m22, actual.m23, actual.m30, actual.m31, actual.m32, actual.m33];
        double worst = 0;
        for (int index = 0; index < 16; index++)
            worst = Math.Max(worst, Math.Abs(expected[index / 4, index % 4] - engine[index]));
        return worst;
    }

    /// <summary>Each submesh of a glTF mesh as the engine should hold it: mirrored positions, triangles wound back.</summary>
    public static List<List<float3[]>> Elements(GltfFile file, int mesh)
    {
        var submeshes = new List<List<float3[]>>();
        foreach (var primitive in file.Item("meshes", mesh).GetProperty("primitives").EnumerateArray())
        {
            int mode = primitive.TryGetProperty("mode", out var found) ? found.GetInt32() : TrianglesMode;
            if (mode is not (PointsMode or TrianglesMode or StripMode or FanMode))
                continue;
            float[] positions = file.ReadFloats(primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32());
            uint[] indices = primitive.TryGetProperty("indices", out var indexAccessor)
                ? file.ReadUnsigned(indexAccessor.GetInt32())
                : [.. Enumerable.Range(0, positions.Length / 3).Select(index => (uint)index)];
            float3 At(uint index) => new(-positions[index * 3], positions[index * 3 + 1], positions[index * 3 + 2]);
            var elements = new List<float3[]>();
            if (mode == PointsMode)
                elements.AddRange(indices.Select(index => new[] { At(index) }));
            else
                foreach (var (a, b, c) in Triangles(indices, mode))
                    elements.Add(FromLowestCorner([At(c), At(b), At(a)]));
            submeshes.Add(elements);
        }
        return submeshes;
    }

    public static List<float3[]> Elements(Elements.Assets.MeshX mesh, int submesh)
    {
        var target = mesh.Submeshes.ElementAt(submesh);
        int perElement = target.IndiciesPerElement;
        return [.. Enumerable.Range(0, target.Count).Select(element =>
            FromLowestCorner([.. Enumerable.Range(0, perElement).Select(corner => mesh.RawPositions[target.RawIndicies[element * perElement + corner]])]))];
    }

    // A strip or fan triangle may start at any corner, so both start at the lowest, winding kept.
    private static float3[] FromLowestCorner(float3[] corners)
    {
        int lowest = 0;
        for (int corner = 1; corner < corners.Length; corner++)
            if (Before(corners[corner], corners[lowest]))
                lowest = corner;
        return [.. Enumerable.Range(0, corners.Length).Select(step => corners[(lowest + step) % corners.Length])];
    }

    private static bool Before(float3 first, float3 second) =>
        first.x != second.x ? first.x < second.x : first.y != second.y ? first.y < second.y : first.z < second.z;

    // glTF 2.0 section 3.7.2.1: a strip alternates its winding, a fan turns about its first vertex.
    private static IEnumerable<(uint, uint, uint)> Triangles(uint[] indices, int mode)
    {
        if (mode == TrianglesMode)
            for (int corner = 0; corner + 2 < indices.Length; corner += 3)
                yield return (indices[corner], indices[corner + 1], indices[corner + 2]);
        else if (mode == StripMode)
            for (int start = 0; start + 2 < indices.Length; start++)
                yield return start % 2 == 0 ? (indices[start], indices[start + 1], indices[start + 2]) : (indices[start + 1], indices[start], indices[start + 2]);
        else
            for (int start = 1; start + 1 < indices.Length; start++)
                yield return (indices[0], indices[start], indices[start + 1]);
    }

    private static double[,] Rotation(double x, double y, double z, double w) => new[,]
    {
        { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
        { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
        { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
    };
}
#endif
