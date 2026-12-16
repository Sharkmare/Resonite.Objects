using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

// The glTF fixtures Resonite.Assets made for its import findings, and packages written from them.
internal static class GltfFixtures
{
    private const uint GlbMagic = 0x46546C67, JsonChunk = 0x4E4F534A;

    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "gltf-package-catalog.json");

    public static string FindingsCatalog => Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "catalog", "import_findings.json");

    // A bare name is an import check fixture, a name with a folder is another, as "gltf/scene_parts".
    public static string PathOf(string fixture) =>
        Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "fixtures", fixture.Contains('/') ? "" : "import_checks", fixture + ".glb");

    public static JsonObject Json(string fixture) => ReadJson(File.ReadAllBytes(PathOf(fixture)));

    public static (GltfPackageResult Result, string Path) Write(string fixture, Catalog catalog, SaveProfile profile, params string[] leaveAtEngineDefault) =>
        WriteFile(PathOf(fixture), catalog, profile, leaveAtEngineDefault);

    public static (GltfPackageResult Result, string Path) WriteFile(string gltfPath, Catalog catalog, SaveProfile profile, params string[] leaveAtEngineDefault) =>
        WriteFile(gltfPath, catalog, profile, new GltfPackageOptions { LeaveAtEngineDefault = leaveAtEngineDefault.ToHashSet() });

    public static (GltfPackageResult Result, string Path) WriteFile(string gltfPath, Catalog catalog, SaveProfile profile, GltfPackageOptions options)
    {
        string package = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gltf_package_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        try
        {
            return (GltfPackageWriter.Write(gltfPath, package, catalog, profile, options), package);
        }
        catch
        {
            File.Delete(package);
            throw;
        }
    }

    /// <summary>A copy of a fixture with its JSON changed, written beside the temp folder, for cases no fixture has.</summary>
    public static string Variant(string fixture, Action<JsonObject> change)
    {
        byte[] glb = File.ReadAllBytes(PathOf(fixture));
        JsonObject json = ReadJson(glb);
        change(json);
        int jsonLength = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        byte[] rest = glb[(20 + jsonLength)..];
        byte[] text = Encoding.UTF8.GetBytes(json.ToJsonString());
        int padded = (text.Length + 3) / 4 * 4;
        var output = new byte[12 + 8 + padded + rest.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(output, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(8), output.Length);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(12), padded);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(16), JsonChunk);
        text.CopyTo(output, 20);
        output.AsSpan(20 + text.Length, padded - text.Length).Fill((byte)' ');
        rest.CopyTo(output, 20 + padded);
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gltf_variant_{Guid.NewGuid():N}.glb");
        File.WriteAllBytes(path, output);
        return path;
    }

    /// <summary>The package URL an image of a GLB fixture gets: its bytes' SHA-256, read here from the binary chunk.</summary>
    public static string ImageUrl(string fixture, int image)
    {
        byte[] glb = File.ReadAllBytes(PathOf(fixture));
        JsonObject json = ReadJson(glb);
        int jsonLength = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        int binaryStart = 20 + jsonLength + 8;
        var view = json["bufferViews"]![(int)json["images"]![image]!["bufferView"]!]!;
        int offset = (int?)view["byteOffset"] ?? 0;
        return Resonite.Assets.Packages.PackageLayout.AssetUrl(Resonite.Assets.Packages.PackageLayout.Signature(glb.AsSpan(binaryStart + offset, (int)view["byteLength"]!)));
    }

    public static float[] Floats(JsonNode list) => [.. list.AsArray().Select(item => (float)item!)];

    private static JsonObject ReadJson(byte[] glb)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        return JsonNode.Parse(glb.AsSpan(20, length))!.AsObject();
    }
}
