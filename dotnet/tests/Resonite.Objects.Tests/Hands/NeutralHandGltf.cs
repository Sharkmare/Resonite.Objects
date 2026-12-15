using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Resonite.Objects.Hands;

namespace Resonite.Objects.Tests.Hands;

/// <summary>The neutral hand as a skinned GLB, mirrored out of engine space so importing it gives the hand again; bones are nodes 0..N-1.</summary>
internal static class NeutralHandGltf
{
    private const uint GlbMagic = 0x46546C67, JsonChunk = 0x4E4F534A, BinaryChunk = 0x004E4942;
    private const int FloatType = 5126, UnsignedShortType = 5123, UnsignedIntType = 5125;

    public sealed record MorphTarget(string Name, Vec3[] Deltas);

    public static string Write(NeutralHand hand, IReadOnlyList<MorphTarget>? targets = null, IReadOnlyList<double>? defaultWeights = null)
    {
        targets ??= [];
        var binary = new MemoryStream();
        var views = new JsonArray();
        var accessors = new JsonArray();

        int Add(byte[] bytes, int componentType, string type, int count, JsonObject? extra = null)
        {
            while (binary.Length % 4 != 0)
                binary.WriteByte(0);
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = binary.Length, ["byteLength"] = bytes.Length });
            binary.Write(bytes);
            var accessor = new JsonObject { ["bufferView"] = views.Count - 1, ["componentType"] = componentType, ["count"] = count, ["type"] = type };
            foreach ((string key, JsonNode? value) in extra ?? [])
                accessor[key] = value?.DeepClone();
            accessors.Add(accessor);
            return accessors.Count - 1;
        }

        SkinnedMesh mesh = hand.Mesh;
        Vec3[] mirrored = [.. mesh.RestPositions.Select(Mirror)];
        int positions = Add(Floats(mirrored.SelectMany(p => new[] { p.X, p.Y, p.Z })), FloatType, "VEC3", mirrored.Length, Bounds(mirrored));
        int indices = Add(UnsignedInts(mesh.Triangles), UnsignedIntType, "SCALAR", mesh.Triangles.Length);
        int joints = Add(UnsignedShorts(mesh.Influences.Select(influence => influence.Bone)), UnsignedShortType, "VEC4", mesh.VertexCount);
        int weights = Add(Floats(mesh.Influences.Select(influence => (double)influence.Weight)), FloatType, "VEC4", mesh.VertexCount);

        Mat4[] world = hand.Skeleton.WorldMatrices();
        var inverseBinds = world.Select(matrix => MirrorMatrix(matrix).AffineInverse())
            .SelectMany(matrix => Enumerable.Range(0, 16).Select(i => matrix[i % 4, i / 4]));
        int binds = Add(Floats(inverseBinds), FloatType, "MAT4", world.Length);

        var morphs = new JsonArray();
        foreach (MorphTarget target in targets)
        {
            Vec3[] deltas = [.. target.Deltas.Select(Mirror)];
            morphs.Add(new JsonObject { ["POSITION"] = Add(Floats(deltas.SelectMany(p => new[] { p.X, p.Y, p.Z })), FloatType, "VEC3", deltas.Length, Bounds(deltas)) });
        }

        var nodes = new JsonArray();
        IReadOnlyList<SkeletonBone> bones = hand.Skeleton.Bones;
        for (int bone = 0; bone < bones.Count; bone++)
        {
            Vec3 position = Mirror(bones[bone].Position);
            Quat rotation = bones[bone].Rotation;
            var node = new JsonObject
            {
                ["name"] = bones[bone].Name,
                ["translation"] = new JsonArray(position.X, position.Y, position.Z),
                ["rotation"] = new JsonArray(rotation.X, -rotation.Y, -rotation.Z, rotation.W),
            };
            int[] children = [.. hand.Skeleton.Children(bone)];
            if (children.Length > 0)
                node["children"] = new JsonArray([.. children.Select(child => (JsonNode)child)]);
            nodes.Add(node);
        }
        nodes.Add(new JsonObject { ["name"] = "Hand Skin", ["mesh"] = 0, ["skin"] = 0 });

        var primitive = new JsonObject
        {
            ["attributes"] = new JsonObject { ["POSITION"] = positions, ["JOINTS_0"] = joints, ["WEIGHTS_0"] = weights },
            ["indices"] = indices,
        };
        var meshJson = new JsonObject { ["name"] = "Hand Skin", ["primitives"] = new JsonArray(primitive) };
        if (targets.Count > 0)
        {
            primitive["targets"] = morphs;
            meshJson["extras"] = new JsonObject { ["targetNames"] = new JsonArray([.. targets.Select(target => (JsonNode)target.Name)]) };
        }
        if (defaultWeights is not null)
            meshJson["weights"] = new JsonArray([.. defaultWeights.Select(weight => (JsonNode)weight)]);

        int[] roots = [.. Enumerable.Range(0, bones.Count).Where(bone => bones[bone].Parent < 0)];
        var document = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray([.. roots.Append(bones.Count).Select(node => (JsonNode)node)]) }),
            ["nodes"] = nodes,
            ["meshes"] = new JsonArray(meshJson),
            ["skins"] = new JsonArray(new JsonObject
            {
                ["joints"] = new JsonArray([.. Enumerable.Range(0, bones.Count).Select(bone => (JsonNode)bone)]),
                ["inverseBindMatrices"] = binds,
            }),
            ["accessors"] = accessors,
            ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = binary.Length }),
        };
        string path = Path.Combine(Path.GetTempPath(), $"neutral-hand-{Guid.NewGuid():N}.glb");
        File.WriteAllBytes(path, Glb(document.ToJsonString(), binary.ToArray()));
        return path;
    }

    private static Vec3 Mirror(Vec3 value) => new(-value.X, value.Y, value.Z);

    // Conjugation by diag(-1, 1, 1): the same mirror applied to a whole transform.
    private static Mat4 MirrorMatrix(Mat4 m) => Mat4.FromRows(
        m[0, 0], -m[0, 1], -m[0, 2], -m[0, 3],
        -m[1, 0], m[1, 1], m[1, 2], m[1, 3],
        -m[2, 0], m[2, 1], m[2, 2], m[2, 3],
        0, 0, 0, 1);

    private static JsonObject Bounds(Vec3[] points) => new()
    {
        ["min"] = new JsonArray((float)points.Min(p => p.X), (float)points.Min(p => p.Y), (float)points.Min(p => p.Z)),
        ["max"] = new JsonArray((float)points.Max(p => p.X), (float)points.Max(p => p.Y), (float)points.Max(p => p.Z)),
    };

    private static byte[] Floats(IEnumerable<double> values)
    {
        float[] floats = [.. values.Select(value => (float)value)];
        var bytes = new byte[floats.Length * 4];
        for (int i = 0; i < floats.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), floats[i]);
        return bytes;
    }

    private static byte[] UnsignedInts(IEnumerable<int> values)
    {
        int[] ints = [.. values];
        var bytes = new byte[ints.Length * 4];
        for (int i = 0; i < ints.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), (uint)ints[i]);
        return bytes;
    }

    private static byte[] UnsignedShorts(IEnumerable<int> values)
    {
        int[] ints = [.. values];
        var bytes = new byte[ints.Length * 2];
        for (int i = 0; i < ints.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), checked((ushort)ints[i]));
        return bytes;
    }

    private static byte[] Glb(string json, byte[] binary)
    {
        byte[] text = Encoding.UTF8.GetBytes(json);
        int textLength = (text.Length + 3) / 4 * 4, binaryLength = (binary.Length + 3) / 4 * 4;
        var output = new byte[12 + 8 + textLength + 8 + binaryLength];
        BinaryPrimitives.WriteUInt32LittleEndian(output, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(8), output.Length);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(12), textLength);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(16), JsonChunk);
        text.CopyTo(output, 20);
        output.AsSpan(20 + text.Length, textLength - text.Length).Fill((byte)' ');
        int binaryStart = 20 + textLength;
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(binaryStart), binaryLength);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(binaryStart + 4), BinaryChunk);
        binary.CopyTo(output, binaryStart + 8);
        return output;
    }
}
