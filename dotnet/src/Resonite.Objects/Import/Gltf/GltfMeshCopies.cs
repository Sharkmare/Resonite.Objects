using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Assets.Gltf;

namespace Resonite.Objects.Import.Gltf;

internal static class GltfMeshCopies
{
    public const int NoSkin = -1;

    private const uint GlbMagic = 0x46546C67, GlbVersion = 2, JsonChunk = 0x4E4F534A, BinaryChunk = 0x004E4942;
    private const int GlbHeaderBytes = 12, ChunkHeaderBytes = 8, ChunkAlignment = 4;

    public static SortedSet<int> PlacingSkins(GltfFile file, int meshIndex)
    {
        var skins = new SortedSet<int>();
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (description.TryGetProperty("mesh", out JsonElement placed) && placed.GetInt32() == meshIndex)
                skins.Add(description.TryGetProperty("skin", out JsonElement skin) ? skin.GetInt32() : NoSkin);
        }
        return skins;
    }

    public static bool HasJoints(GltfFile file, int meshIndex) =>
        file.Item("meshes", meshIndex).GetProperty("primitives").EnumerateArray()
            .Any(primitive => primitive.GetProperty("attributes").EnumerateObject().Any(attribute => attribute.Name.StartsWith("JOINTS_", StringComparison.Ordinal)));

    // GltfToMesh has no skin option, so the file it reads is rewritten.
    public static GltfFile WithPlacingSkin(GltfFile file, int meshIndex, int skin, string baseDirectory)
    {
        JsonObject root = JsonNode.Parse(file.Root.GetRawText())!.AsObject();
        foreach (JsonObject node in (root["nodes"] as JsonArray ?? []).Select(node => node!.AsObject()))
        {
            if (node["mesh"] is not JsonValue placed || placed.GetValue<int>() != meshIndex)
                continue;
            if (skin == NoSkin)
                node.Remove("skin");
            else
                node["skin"] = skin;
        }

        byte[]? binary = null;
        if (root["buffers"] is JsonArray { Count: > 0 } buffers)
        {
            buffers[0]!.AsObject().Remove("uri");
            binary = file.Buffer(0).ToArray();
        }
        using var glb = new MemoryStream(Glb(Encoding.UTF8.GetBytes(root.ToJsonString()), binary));
        return GltfFile.Read(glb, baseDirectory);
    }

    private static byte[] Glb(byte[] json, byte[]? binary)
    {
        int jsonPadded = Padded(json.Length), binaryPadded = binary is null ? 0 : Padded(binary.Length);
        long length = GlbHeaderBytes + ChunkHeaderBytes + (long)jsonPadded + (binary is null ? 0 : ChunkHeaderBytes + (long)binaryPadded);
        if (length > int.MaxValue)
            throw new GltfPackageException([$"a copy of the file for one skin would be {length} bytes, past the {int.MaxValue} a GLB in memory holds"]);
        var output = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(output, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), GlbVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(8), (uint)length);
        int position = GlbHeaderBytes;
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(position), jsonPadded);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(position + 4), JsonChunk);
        json.CopyTo(output, position + ChunkHeaderBytes);
        output.AsSpan(position + ChunkHeaderBytes + json.Length, jsonPadded - json.Length).Fill((byte)' ');
        position += ChunkHeaderBytes + jsonPadded;
        if (binary is not null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(position), binaryPadded);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(position + 4), BinaryChunk);
            binary.CopyTo(output, position + ChunkHeaderBytes);
        }
        return output;
    }

    private static int Padded(int length) => (length + ChunkAlignment - 1) / ChunkAlignment * ChunkAlignment;
}
