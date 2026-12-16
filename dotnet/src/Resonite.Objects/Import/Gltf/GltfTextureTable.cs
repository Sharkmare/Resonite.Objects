using System.Text.Json;
using Resonite.Assets.Gltf;
using Resonite.Assets.Packages;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>A StaticTexture2D per sampled texture and per unsampled image, each image written once.</summary>
internal sealed class GltfTextureTable(GltfFile file, string baseDirectory, ResonitePackageWriter package, GltfPackageOptions options)
{
    private const int Nearest = 9728, Linear = 9729, NearestMipmapNearest = 9984, LinearMipmapNearest = 9985, NearestMipmapLinear = 9986, LinearMipmapLinear = 9987;
    private const int Repeat = 10497, ClampToEdge = 33071, MirroredRepeat = 33648;

    private readonly Dictionary<TextureUse, string?> _ids = [];
    private readonly Dictionary<int, string> _imageUrls = [];

    public List<(string Label, string Line)> Written { get; } = [];

    public int ImagesWritten => _imageUrls.Count;

    /// <summary>An image no material samples gets a texture at the engine's defaults, so the object still holds it.</summary>
    public void AddImagesNoMaterialSamples()
    {
        for (int image = 0; image < file.Count("images"); image++)
        {
            if (_imageUrls.ContainsKey(image))
                continue;
            string id = $"image_{image}";
            Written.Add((GltfPackageWriter.Label(file.Item("images", image), "image", image) + " (no material samples it)", $"StaticTexture2D as {id} {{ URL = {String(ImageUrl(image))} }}"));
        }
    }

    public string? IdOf(TextureUse use)
    {
        if (_ids.TryGetValue(use, out string? known))
            return known;
        JsonElement texture = file.Item("textures", use.Texture);
        string? id = null;
        if (texture.TryGetProperty("source", out JsonElement source))
        {
            id = $"texture_{use.Texture}{(use.NormalMap ? "_normal" : "")}";
            Written.Add((GltfPackageWriter.Label(file.Item("images", source.GetInt32()), "image", source.GetInt32()) + (use.NormalMap ? " (normal map)" : ""), Line(id, texture, source.GetInt32(), use.NormalMap)));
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

    // A filter pairs magnification with the mip mode, and a sampler with neither leaves it to the viewer.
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
