using System.Text.Json;
using Resonite.Assets.Gltf;
using Resonite.Assets.Meshes;
using Resonite.Assets.Values;
using Resonite.Objects.Import.Gltf;

namespace Resonite.Objects.Hands;

public readonly record struct BoneInfluence(int Bone, float Weight);

/// <summary>A triangle mesh skinned linearly by up to four bones per vertex, as the engine's renderer does.</summary>
public sealed class SkinnedMesh
{
    public const int InfluencesPerVertex = 4;

    private readonly Double4x4[] bindPoses;
    private readonly int[] skinBones;

    /// <summary>influences holds InfluencesPerVertex entries per vertex, each Bone an index into skinBones.</summary>
    public SkinnedMesh(Double3[] restPositions, int[] triangles, BoneInfluence[] influences, int[] skinBones, Double4x4[] bindPoses)
    {
        if (triangles.Length % 3 != 0)
            throw new ArgumentException($"{triangles.Length} triangle indices is not a whole number of triangles.");
        if (influences.Length != restPositions.Length * InfluencesPerVertex)
            throw new ArgumentException($"{influences.Length} influences for {restPositions.Length} vertices; expected {InfluencesPerVertex} each.");
        if (skinBones.Length != bindPoses.Length)
            throw new ArgumentException($"{skinBones.Length} skin bones and {bindPoses.Length} bind poses.");
        foreach (int index in triangles)
        {
            if (index < 0 || index >= restPositions.Length)
                throw new ArgumentException($"A triangle names vertex {index}; the mesh has {restPositions.Length}.");
        }
        RestPositions = restPositions;
        Triangles = triangles;
        Influences = influences;
        this.skinBones = skinBones;
        this.bindPoses = bindPoses;
        DominantBone = new int[restPositions.Length];
        for (int vertex = 0; vertex < restPositions.Length; vertex++)
        {
            int best = 0;
            for (int slot = 1; slot < InfluencesPerVertex; slot++)
            {
                if (influences[vertex * InfluencesPerVertex + slot].Weight > influences[vertex * InfluencesPerVertex + best].Weight)
                    best = slot;
            }
            BoneInfluence dominant = influences[vertex * InfluencesPerVertex + best];
            DominantBone[vertex] = dominant.Weight > 0 ? skinBones[dominant.Bone] : -1;
        }
    }

    public Double3[] RestPositions { get; }
    public int[] Triangles { get; }
    public BoneInfluence[] Influences { get; }
    public int TriangleCount => Triangles.Length / 3;
    public int VertexCount => RestPositions.Length;

    /// <summary>The bone with each vertex's largest weight (the first of equal ones), or -1 when unweighted.</summary>
    public int[] DominantBone { get; }

    public Double3[] Pose(Double4x4[] boneWorld)
    {
        var skinning = new Double4x4[skinBones.Length];
        for (int bone = 0; bone < skinBones.Length; bone++)
            skinning[bone] = boneWorld[skinBones[bone]] * bindPoses[bone];
        var posed = new Double3[RestPositions.Length];
        Parallel.For(0, RestPositions.Length, vertex =>
        {
            Double3 rest = RestPositions[vertex], sum = Double3.Zero;
            double total = 0;
            for (int slot = 0; slot < InfluencesPerVertex; slot++)
            {
                BoneInfluence influence = Influences[vertex * InfluencesPerVertex + slot];
                if (influence.Weight <= 0)
                    continue;
                sum += skinning[influence.Bone].TransformPoint(rest) * influence.Weight;
                total += influence.Weight;
            }
            posed[vertex] = total > 0 ? sum * (1 / total) : rest;
        });
        return posed;
    }
}

/// <summary>An imported avatar, BlendShapeWeights listing every shape applied at a nonzero weight.</summary>
public sealed record SkinnedAvatar(Skeleton Skeleton, SkinnedMesh Mesh, string MeshName, IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, double> BlendShapeWeights);

/// <summary>As the engine imports glTF: every node a bone, position X and rotation Y and Z negated.</summary>
public static class GltfSkinnedAvatar
{
    public static SkinnedAvatar Load(string path, int? meshIndex = null, IReadOnlyDictionary<string, double>? blendShapeWeights = null)
    {
        using GltfFile file = GltfFile.Read(path);
        return Load(file, meshIndex, blendShapeWeights);
    }

    /// <summary>The engine's import starts blend shapes at 0, so pass the in-world weights by name.</summary>
    public static SkinnedAvatar Load(GltfFile file, int? meshIndex = null, IReadOnlyDictionary<string, double>? blendShapeWeights = null)
    {
        Skeleton skeleton = ReadSkeleton(file);
        int mesh = meshIndex ?? LargestSkinnedMesh(file);
        int node = Enumerable.Range(0, file.Count("nodes")).FirstOrDefault(n => SkinnedNodeOf(file, n, mesh), -1);
        if (node < 0)
            throw new InvalidDataException($"No node draws mesh {mesh} with a skin.");
        int[] joints = [.. file.Item("skins", file.Item("nodes", node).GetProperty("skin").GetInt32()).GetProperty("joints").EnumerateArray().Select(j => j.GetInt32())];

        // The engine's import also trims to four influences, so the pose measured here is the engine's.
        GltfMeshConversion conversion = GltfToMesh.Convert(file, new GltfMeshOptions { MeshIndex = mesh, AllowedLosses = GltfToMesh.LossNames });
        Mesh converted = conversion.Mesh;
        if (converted.BoneBindings is null || converted.Bones.Count != joints.Length)
            throw new InvalidDataException($"Mesh {mesh} converted with {converted.Bones.Count} bones for a skin of {joints.Length} joints.");

        var influences = new BoneInfluence[converted.VertexCount * SkinnedMesh.InfluencesPerVertex];
        for (int vertex = 0; vertex < converted.VertexCount; vertex++)
        {
            BoneBinding binding = converted.BoneBindings[vertex];
            int at = vertex * SkinnedMesh.InfluencesPerVertex;
            influences[at] = new(binding.BoneIndex0, binding.Weight0);
            influences[at + 1] = new(binding.BoneIndex1, binding.Weight1);
            influences[at + 2] = new(binding.BoneIndex2, binding.Weight2);
            influences[at + 3] = new(binding.BoneIndex3, binding.Weight3);
        }
        int[] triangles = [.. converted.Submeshes.Where(s => s is { Topology: SubmeshTopology.Triangles }).SelectMany(s => s!.Indices)];
        double[] weights = BlendShapeWeights(file, node, mesh, converted, blendShapeWeights);
        var skinned = new SkinnedMesh(
            WithBlendShapes(converted, weights), triangles, influences, joints,
            [.. converted.Bones.Select(bone => Double4x4.From(bone.BindPose))]);
        var warnings = conversion.Losses.Select(loss => $"mesh conversion: {loss}").Concat(conversion.Warnings).ToList();
        var applied = Enumerable.Range(0, weights.Length).Where(shape => weights[shape] != 0)
            .ToDictionary(shape => converted.BlendShapes[shape].Name, shape => weights[shape]);
        return new SkinnedAvatar(skeleton, skinned, NameOf(file.Item("meshes", mesh)) ?? $"meshes[{mesh}]", warnings, applied);
    }

    private static double[] BlendShapeWeights(GltfFile file, int node, int mesh, Mesh converted, IReadOnlyDictionary<string, double>? overrides)
    {
        var weights = new double[converted.BlendShapes.Count];
        // GltfToMesh adds one shape per morph target in order, so a default weight's index names its shape.
        if (file.Item("nodes", node).TryGetProperty("weights", out JsonElement defaults) || file.Item("meshes", mesh).TryGetProperty("weights", out defaults))
        {
            int index = 0;
            foreach (JsonElement weight in defaults.EnumerateArray().Take(weights.Length))
                weights[index++] = weight.ReadHandNumber($"nodes[{node}]: weights");
        }
        foreach ((string name, double weight) in overrides ?? new Dictionary<string, double>())
        {
            int shape = converted.BlendShapes.FindIndex(candidate => candidate.Name == name);
            if (shape < 0)
                throw new ArgumentException($"The mesh has no blend shape '{name}'.");
            weights[shape] = weight;
        }
        return weights;
    }

    private static Double3[] WithBlendShapes(Mesh converted, double[] weights)
    {
        Double3[] positions = [.. converted.Positions.Select(Double3.From)];
        for (int shape = 0; shape < weights.Length; shape++)
        {
            if (weights[shape] == 0)
                continue;
            BlendShape blendShape = converted.BlendShapes[shape];
            // A glTF morph target converts to one frame at weight 1, so a delta scales with the weight.
            if (blendShape.Frames.Count != 1)
                throw new InvalidDataException($"Blend shape '{blendShape.Name}' has {blendShape.Frames.Count} frames; only single-frame shapes are applied.");
            BlendShapeFrame frame = blendShape.Frames[0];
            Float3[] deltas = frame.DensePositions(positions.Length);
            double scale = weights[shape] / frame.Weight;
            for (int vertex = 0; vertex < positions.Length; vertex++)
                positions[vertex] += Double3.From(deltas[vertex]) * scale;
        }
        return positions;
    }

    public static Skeleton ReadSkeleton(GltfFile file)
    {
        int count = file.Count("nodes");
        var parent = Enumerable.Repeat(-1, count).ToArray();
        for (int node = 0; node < count; node++)
        {
            if (!file.Item("nodes", node).TryGetProperty("children", out JsonElement children))
                continue;
            foreach (JsonElement child in children.EnumerateArray())
                parent[child.GetInt32()] = node;
        }
        var bones = new List<SkeletonBone>(count);
        for (int node = 0; node < count; node++)
        {
            JsonElement element = file.Item("nodes", node);
            (Double3 position, DoubleQ rotation, Double3 scale) = LocalTransform(element, $"nodes[{node}]");
            string name = NameOf(element) is { Length: > 0 } named ? named : $"nodes[{node}]";
            bones.Add(new SkeletonBone(name, parent[node],
                new Double3(-position.X, position.Y, position.Z), new DoubleQ(rotation.X, -rotation.Y, -rotation.Z, rotation.W), scale));
        }
        return new Skeleton(bones);
    }

    private static (Double3, DoubleQ, Double3) LocalTransform(JsonElement node, string where)
    {
        if (node.TryGetProperty("matrix", out JsonElement matrix))
            return Decompose([.. matrix.EnumerateArray().Select(v => v.ReadHandNumber($"{where}: matrix"))]);
        Double3 position = node.TryGetProperty("translation", out JsonElement t) ? Vector(t, $"{where}: translation") : Double3.Zero;
        Double3 scale = node.TryGetProperty("scale", out JsonElement s) ? Vector(s, $"{where}: scale") : new Double3(1, 1, 1);
        DoubleQ rotation = DoubleQ.Identity;
        if (node.TryGetProperty("rotation", out JsonElement r))
        {
            double[] q = [.. r.EnumerateArray().Select(v => v.ReadHandNumber($"{where}: rotation"))];
            rotation = new DoubleQ(q[0], q[1], q[2], q[3]);
        }
        return (position, rotation, scale);
    }

    // A column-major TRS matrix back into its parts, refusing shear or a reflection that has none.
    private static (Double3, DoubleQ, Double3) Decompose(double[] columnMajor)
    {
        Double3 Column(int column) => new(columnMajor[column * 4], columnMajor[column * 4 + 1], columnMajor[column * 4 + 2]);
        Double3 x = Column(0), y = Column(1), z = Column(2);
        var scale = new Double3(x.Magnitude(), y.Magnitude(), z.Magnitude());
        Double3 ax = x * (1 / scale.X), ay = y * (1 / scale.Y), az = z * (1 / scale.Z);
        if (Math.Abs(Double3.Dot(ax, ay)) > 1e-4 || Math.Abs(Double3.Dot(ax, az)) > 1e-4 || Math.Abs(Double3.Dot(ay, az)) > 1e-4 || Double3.Dot(Double3.Cross(ax, ay), az) < 0)
            throw new InvalidDataException("A node matrix with shear or a reflection cannot be a slot transform.");
        double trace = ax.X + ay.Y + az.Z;
        DoubleQ rotation;
        if (trace > 0)
        {
            double s = Math.Sqrt(trace + 1) * 2;
            rotation = new DoubleQ((ay.Z - az.Y) / s, (az.X - ax.Z) / s, (ax.Y - ay.X) / s, s / 4);
        }
        else if (ax.X > ay.Y && ax.X > az.Z)
        {
            double s = Math.Sqrt(1 + ax.X - ay.Y - az.Z) * 2;
            rotation = new DoubleQ(s / 4, (ay.X + ax.Y) / s, (az.X + ax.Z) / s, (ay.Z - az.Y) / s);
        }
        else if (ay.Y > az.Z)
        {
            double s = Math.Sqrt(1 + ay.Y - ax.X - az.Z) * 2;
            rotation = new DoubleQ((ay.X + ax.Y) / s, s / 4, (az.Y + ay.Z) / s, (az.X - ax.Z) / s);
        }
        else
        {
            double s = Math.Sqrt(1 + az.Z - ax.X - ay.Y) * 2;
            rotation = new DoubleQ((az.X + ax.Z) / s, (az.Y + ay.Z) / s, s / 4, (ax.Y - ay.X) / s);
        }
        return (new Double3(columnMajor[12], columnMajor[13], columnMajor[14]), rotation.Normalized(), scale);
    }

    private static Double3 Vector(JsonElement values, string where)
    {
        double[] v = [.. values.EnumerateArray().Select(e => e.ReadHandNumber(where))];
        return new Double3(v[0], v[1], v[2]);
    }

    private static string? NameOf(JsonElement element) =>
        element.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;

    private static bool SkinnedNodeOf(GltfFile file, int node, int mesh)
    {
        JsonElement element = file.Item("nodes", node);
        return element.TryGetProperty("mesh", out JsonElement m) && m.GetInt32() == mesh && element.TryGetProperty("skin", out _);
    }

    private static int LargestSkinnedMesh(GltfFile file)
    {
        var skinned = Enumerable.Range(0, file.Count("nodes"))
            .Select(n => file.Item("nodes", n))
            .Where(e => e.TryGetProperty("mesh", out _) && e.TryGetProperty("skin", out _))
            .Select(e => e.GetProperty("mesh").GetInt32())
            .Distinct()
            .ToList();
        if (skinned.Count == 0)
            throw new InvalidDataException("The file has no skinned mesh.");
        return skinned.MaxBy(mesh => file.Item("meshes", mesh).GetProperty("primitives").EnumerateArray()
            .Sum(p => file.AccessorCount(p.GetProperty("attributes").GetProperty("POSITION").GetInt32())));
    }
}
