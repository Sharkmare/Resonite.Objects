using System.Globalization;
using System.Text;
using System.Text.Json;
using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using Resonite.Assets.Meshes;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>What was written: the object as Resonite Code, the checker's result, and what the mesh conversion reported.</summary>
public sealed record GltfPackageResult(string Text, CheckResult Check, IReadOnlyList<ConversionLoss> MeshLosses, IReadOnlyList<string> Warnings);

/// <summary>
/// Writes one mesh of a glTF file as a ResonitePackage: the mesh and images as package assets, and an object whose
/// materials, textures and renderer hold what the file's author wrote (GltfMaterialText). The object is written as
/// Resonite Code and saved through the checker, so the catalog holds every component and member it uses.
/// </summary>
public static class GltfPackageWriter
{
    private const int TrianglesMode = 4, TriangleStripMode = 5, TriangleFanMode = 6, PointsMode = 0;

    public static GltfPackageResult Write(string gltfPath, string packagePath, Catalog catalog, SaveProfile profile, GltfPackageOptions? options = null)
    {
        options ??= new GltfPackageOptions();
        options.Validate();
        using GltfFile file = GltfFile.Read(gltfPath);
        string baseDirectory = Path.GetDirectoryName(Path.GetFullPath(gltfPath))!;
        // a skin is refused before the conversion, which would otherwise report the skin's own losses first
        if (file.Count("meshes") == 1 || options.Mesh.MeshIndex is not null || options.Mesh.MeshName is not null)
            RefuseSkins(file, MeshIndex(file, options.Mesh));
        GltfMeshConversion conversion = GltfToMesh.Convert(file, options.Mesh);
        int meshIndex = MeshIndex(file, options.Mesh);

        using var package = ResonitePackageWriter.Create(packagePath);
        string meshUrl = PackageLayout.AssetUrl(package.WriteAsset(MeshXFormat.ToArray(conversion.Mesh)));
        var textures = new TextureTable(file, baseDirectory, package, options);
        var refusals = new List<string>();
        // Resonite.Assets warns that a lone MeshX drops the materials and textures; this package carries those, so the
        // warning is replaced by one naming what the package itself leaves out.
        var warnings = conversion.Warnings.Where(warning => !warning.Contains(" is converted alone;", StringComparison.Ordinal)).ToList();

        JsonElement mesh = file.Item("meshes", meshIndex);
        var materialIds = new List<string>();
        var materialLines = new Dictionary<string, (string Label, string Line)>(StringComparer.Ordinal);
        foreach (JsonElement primitive in mesh.GetProperty("primitives").EnumerateArray())
        {
            int mode = primitive.TryGetProperty("mode", out JsonElement modeElement) ? modeElement.GetInt32() : TrianglesMode;
            if (mode is not (PointsMode or TrianglesMode or TriangleStripMode or TriangleFanMode))
                continue;   // Resonite.Assets leaves line primitives out of the mesh, so they have no submesh to colour
            int? material = primitive.TryGetProperty("material", out JsonElement materialElement) ? materialElement.GetInt32() : null;
            string id = material is int index ? $"material_{index}" : "default_material";
            if (!materialLines.ContainsKey(id))
            {
                JsonElement? description = material is int found ? file.Item("materials", found) : null;
                string label = material is int named ? Label(description!.Value, "material", named) : "default (the file names none)";
                materialLines[id] = (label, GltfMaterialText.Write(description, label, id, options, textures.IdOf, refusals));
            }
            materialIds.Add(id);
        }
        if (refusals.Count > 0)
            throw new GltfPackageException(refusals);
        if (LeftOut(file, textures.ImagesWritten) is { Count: > 0 } leftOut)
            warnings.Add($"the package holds mesh {meshIndex} with its materials and textures; it leaves out {string.Join(", ", leftOut)}");

        string objectName = options.ObjectName ?? Path.GetFileNameWithoutExtension(gltfPath);
        string text = ObjectText(objectName, Label(mesh, "mesh", meshIndex), meshUrl, conversion.Mesh, mesh, file, meshIndex, materialIds, materialLines, textures, options, warnings);
        var outcome = ObjectSaver.Build(text, catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the object written from the glTF file does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
        package.WriteMainObject(outcome.Tree!, objectName);
        return new GltfPackageResult(text, outcome.Check, conversion.Losses, warnings);
    }

    private static string ObjectText(string objectName, string meshName, string meshUrl, Mesh converted, JsonElement mesh, GltfFile file, int meshIndex,
        List<string> materialIds, Dictionary<string, (string Label, string Line)> materials, TextureTable textures, GltfPackageOptions options, List<string> warnings)
    {
        var text = new StringBuilder();
        text.AppendLine($"object {String(objectName)} {{");
        text.AppendLine($"  slot {String(meshName)} {{");
        string mats = $"Materials = [{string.Join(", ", materialIds.Select(id => "@" + id))}]";
        if (converted.BlendShapes.Count > 0)
        {
            string weights = "";
            if (options.Follows(GltfFindings.MorphTargetWeights) && Weights(file, mesh, meshIndex) is { } values)
            {
                if (values.Length != converted.BlendShapes.Count)
                    warnings.Add($"the file gives {values.Length} default morph target weights for {converted.BlendShapes.Count} blendshapes; the first {Math.Min(values.Length, converted.BlendShapes.Count)} are written");
                var written = Enumerable.Range(0, converted.BlendShapes.Count).Select(index => index < values.Length ? values[index] : 0f);
                weights = $"; BlendShapeWeights = [{string.Join(", ", written.Select(Float))}]";
            }
            text.AppendLine($"    SkinnedMeshRenderer {{ Mesh = @mesh; {mats}{weights} }}");
        }
        else
            text.AppendLine($"    MeshRenderer {{ Mesh = @mesh; {mats} }}");
        text.AppendLine("  }");
        text.AppendLine("  slot Assets {");
        text.AppendLine($"    slot Mesh {{ StaticMesh as mesh {{ URL = {String(meshUrl)} }} }}");
        foreach (var (_, (label, line)) in materials)
            text.AppendLine($"    slot {String("Material: " + label)} {{ {line} }}");
        foreach (var texture in textures.Written)
            text.AppendLine($"    slot {String("Texture: " + texture.Label)} {{ {texture.Line} }}");
        text.AppendLine("  }");
        text.AppendLine("}");
        return text.ToString();
    }

    private static List<string> LeftOut(GltfFile file, int imagesWritten)
    {
        var leftOut = new List<string>();
        void Count(int amount, string what)
        {
            if (amount > 0)
                leftOut.Add($"{amount} {what}");
        }
        Count(file.Count("meshes") - 1, "other meshes");
        Count(file.Count("animations"), "animations");
        Count(file.Count("cameras"), "cameras");
        if (file.Root.TryGetProperty("extensions", out JsonElement extensions) && extensions.TryGetProperty("KHR_lights_punctual", out JsonElement lights) && lights.TryGetProperty("lights", out JsonElement lightList))
            Count(lightList.GetArrayLength(), "lights");
        Count(Enumerable.Range(0, file.Count("nodes")).Count(node => HasTransform(file.Item("nodes", node))), "node transforms");
        Count(file.Count("images") - imagesWritten, "images no written material samples");
        return leftOut;
    }

    private static bool HasTransform(JsonElement node) =>
        node.TryGetProperty("matrix", out _) || node.TryGetProperty("translation", out _) || node.TryGetProperty("rotation", out _) || node.TryGetProperty("scale", out _);

    // glTF 2.0: a node's weights override its mesh's.
    private static float[]? Weights(GltfFile file, JsonElement mesh, int meshIndex)
    {
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (description.TryGetProperty("mesh", out JsonElement used) && used.GetInt32() == meshIndex && description.TryGetProperty("weights", out JsonElement nodeWeights))
                return [.. nodeWeights.EnumerateArray().Select(weight => weight.GetSingle())];
        }
        return mesh.TryGetProperty("weights", out JsonElement weights) ? [.. weights.EnumerateArray().Select(weight => weight.GetSingle())] : null;
    }

    private static int MeshIndex(GltfFile file, GltfMeshOptions options)
    {
        if (options.MeshIndex is int index)
            return index;
        if (options.MeshName is string name)
            return Enumerable.Range(0, file.Count("meshes")).Single(candidate => file.Item("meshes", candidate).TryGetProperty("name", out JsonElement found) && found.GetString() == name);
        return 0;   // the only mesh: GltfToMesh.Convert refuses a file with several meshes and no choice
    }

    // A skinned mesh needs the bone slots of the node tree, which this writer does not build yet.
    private static void RefuseSkins(GltfFile file, int meshIndex)
    {
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (description.TryGetProperty("mesh", out JsonElement used) && used.GetInt32() == meshIndex && description.TryGetProperty("skin", out _))
                throw new GltfPackageException([$"mesh {meshIndex} is skinned, and the package writer does not build the bone slots of a node tree yet"]);
        }
    }

    internal static string Label(JsonElement element, string kind, int index) =>
        element.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } text ? text : $"{kind} {index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The StaticTexture2D of each texture a material samples, its image written to the package once.</summary>
    private sealed class TextureTable(GltfFile file, string baseDirectory, ResonitePackageWriter package, GltfPackageOptions options)
    {
        private const int Nearest = 9728, Linear = 9729, NearestMipmapNearest = 9984, LinearMipmapNearest = 9985, NearestMipmapLinear = 9986, LinearMipmapLinear = 9987;
        private const int Repeat = 10497, ClampToEdge = 33071, MirroredRepeat = 33648;

        private readonly Dictionary<TextureUse, string?> _ids = [];
        private readonly Dictionary<int, string> _imageUrls = [];

        public List<(string Label, string Line)> Written { get; } = [];

        public int ImagesWritten => _imageUrls.Count;

        public string? IdOf(TextureUse use)
        {
            if (_ids.TryGetValue(use, out string? known))
                return known;
            JsonElement texture = file.Item("textures", use.Texture);
            string? id = null;
            if (texture.TryGetProperty("source", out JsonElement source))
            {
                id = $"texture_{use.Texture}{(use.NormalMap ? "_normal" : "")}";
                Written.Add((Label(file.Item("images", source.GetInt32()), "image", source.GetInt32()) + (use.NormalMap ? " (normal map)" : ""), Line(id, texture, source.GetInt32(), use.NormalMap)));
            }
            _ids[use] = id;
            return id;
        }

        private string Line(string id, JsonElement texture, int image, bool normalMap)
        {
            var members = new List<string> { $"URL = {String(ImageUrl(image))}" };
            if (normalMap)
                members.Add("IsNormalMap = true");
            JsonElement? sampler = texture.TryGetProperty("sampler", out JsonElement samplerIndex) ? file.Item("samplers", samplerIndex.GetInt32()) : null;
            if (sampler is { } found)
            {
                if (options.Follows(GltfFindings.SamplerWrapMode))
                {
                    members.Add($"WrapModeU = {Wrap(found, "wrapS")}");
                    members.Add($"WrapModeV = {Wrap(found, "wrapT")}");
                }
                if (options.Follows(GltfFindings.SamplerFilter) && Filter(found, id) is { } filter)
                {
                    members.Add($"FilterMode = {filter.Mode}");
                    if (!filter.MipMaps)
                        members.Add("MipMaps = false");
                }
            }
            return $"StaticTexture2D as {id} {{ {string.Join("; ", members)} }}";
        }

        private static string Wrap(JsonElement sampler, string axis) =>
            (sampler.TryGetProperty(axis, out JsonElement mode) ? mode.GetInt32() : Repeat) switch
            {
                ClampToEdge => "Clamp",
                MirroredRepeat => "Mirror",
                _ => "Repeat",
            };

        // A filter is the magnification filter and the minification filter's mip mode together; a sampler that sets
        // neither leaves the choice to the viewer, as glTF does.
        private (string Mode, bool MipMaps)? Filter(JsonElement sampler, string id)
        {
            int? magnify = sampler.TryGetProperty("magFilter", out JsonElement mag) ? mag.GetInt32() : null;
            int? minify = sampler.TryGetProperty("minFilter", out JsonElement min) ? min.GetInt32() : null;
            if (magnify is null && minify is null)
                return null;
            bool nearest = (magnify ?? (minify is Nearest or NearestMipmapNearest or NearestMipmapLinear ? Nearest : Linear)) == Nearest;
            (bool minifyNearest, bool mipMaps, bool mipLinear) = minify switch
            {
                Nearest => (true, false, false),
                Linear => (false, false, false),
                NearestMipmapNearest => (true, true, false),
                LinearMipmapNearest => (false, true, false),
                NearestMipmapLinear => (true, true, true),
                LinearMipmapLinear => (false, true, true),
                _ => (nearest, true, !nearest),
            };
            if (nearest != minifyNearest || (nearest && mipLinear))
                throw new GltfPackageException([$"texture {id}: its sampler magnifies with {(nearest ? "nearest" : "linear")} filtering and minifies with filter {minify}, and a StaticTexture2D has one filter mode for both. Accept the loss with {GltfFindings.SamplerFilter} in LeaveAtEngineDefault."]);
            return (nearest ? "Point" : mipLinear ? "Trilinear" : "Bilinear", mipMaps);
        }

        private string ImageUrl(int image)
        {
            if (!_imageUrls.TryGetValue(image, out string? url))
                _imageUrls[image] = url = PackageLayout.AssetUrl(package.WriteAsset(ImageBytes(file.Item("images", image))));
            return url;
        }

        private byte[] ImageBytes(JsonElement image)
        {
            if (image.TryGetProperty("bufferView", out JsonElement viewIndex))
            {
                JsonElement view = file.Item("bufferViews", viewIndex.GetInt32());
                int offset = view.TryGetProperty("byteOffset", out JsonElement start) ? start.GetInt32() : 0;
                return file.Buffer(view.GetProperty("buffer").GetInt32()).Slice(offset, view.GetProperty("byteLength").GetInt32()).ToArray();
            }
            string uri = image.GetProperty("uri").GetString() ?? "";
            const string base64Marker = ";base64,";
            if (uri.StartsWith("data:", StringComparison.Ordinal))
            {
                int marker = uri.IndexOf(base64Marker, StringComparison.Ordinal);
                return marker >= 0 ? Convert.FromBase64String(uri[(marker + base64Marker.Length)..]) : throw new NotSupportedException("A data URI image that is not base64.");
            }
            return File.ReadAllBytes(Path.Combine(baseDirectory, Uri.UnescapeDataString(uri)));
        }
    }
}
