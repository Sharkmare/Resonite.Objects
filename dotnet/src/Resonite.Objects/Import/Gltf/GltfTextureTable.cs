using System.Text.Json;
using Resonite.Assets.Gltf;
using Resonite.Assets.Packages;
using Resonite.Assets.Textures;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>A StaticTexture2D per sampled texture and per unsampled image, each image written once.</summary>
internal sealed class GltfTextureTable(GltfFile file, string baseDirectory, ResonitePackageWriter package, GltfPackageOptions options)
{
    private const int Nearest = 9728, Linear = 9729, NearestMipmapNearest = 9984, LinearMipmapNearest = 9985, NearestMipmapLinear = 9986, LinearMipmapLinear = 9987;
    private const int Repeat = 10497, ClampToEdge = 33071, MirroredRepeat = 33648;
    private const int SixteenBits = 16;

    private readonly Dictionary<TextureUse, string?> _ids = [];
    private readonly Dictionary<int, string> _imageUrls = [];
    private readonly Dictionary<int, int> _repacksOfTexture = [];
    private readonly HashSet<int> _repackedImages = [];

    public List<(string Label, string Line)> Written { get; } = [];

    public int ImagesWritten => _imageUrls.Count;

    /// <summary>What the import report names without refusing, such as a map rounded at 16 bits.</summary>
    public List<string> Findings { get; } = [];

    public int UnsampledImagesLeftOut { get; private set; }

    public void AddImagesNoMaterialSamples()
    {
        for (int image = 0; image < file.Count("images"); image++)
        {
            if (_imageUrls.ContainsKey(image))
                continue;
            if (!options.Keeps(GltfLeaveOut.UnsampledImages))
            {
                UnsampledImagesLeftOut++;
                continue;
            }
            string id = $"image_{image}";
            string kept = _repackedImages.Contains(image) ? " (kept as the file has it, a repacked copy is sampled)" : " (no material samples it)";
            Written.Add((GltfPackageWriter.Label(file.Item("images", image), "image", image) + kept, $"StaticTexture2D as {id} {{ {string.Join("; ", Kept([$"URL = {String(ImageUrl(image))}"]))} }}"));
        }
    }

    public string? IdOf(TextureUse use)
    {
        if (_ids.TryGetValue(use, out string? known))
            return known;
        JsonElement texture = file.Item("textures", use.Texture);
        string? id = null;
        if (texture.TryGetProperty("source", out JsonElement source) && use.Repack is { } repack)
        {
            int image = source.GetInt32();
            int earlier = _repacksOfTexture.GetValueOrDefault(use.Texture);
            _repacksOfTexture[use.Texture] = earlier + 1;
            id = $"texture_{use.Texture}_metallic{(earlier == 0 ? "" : $"_{earlier}")}";
            string label = GltfPackageWriter.Label(file.Item("images", image), "image", image);
            // Every PBS type reads metallic from red as sampled, so only a Linear map drew glTF's value.
            Written.Add((label + " (metallic map)", Line(id, texture, MetallicMapUrl(image, label, repack), use.NormalMap, "PreferredProfile = Linear")));
        }
        else if (texture.TryGetProperty("source", out source))
        {
            id = $"texture_{use.Texture}{(use.NormalMap ? "_normal" : "")}{(use.Occlusion ? "_occlusion" : "")}{(use.OcclusionToGreen ? "_green" : "")}{(use.Linear ? "_linear" : "")}";
            string label = GltfPackageWriter.Label(file.Item("images", source.GetInt32()), "image", source.GetInt32());
            string useLabel = use.NormalMap ? " (normal map)" : use.OcclusionToGreen ? " (occlusion map, red copied to green)" : use.Occlusion ? " (occlusion map)" : use.Linear ? " (linear data)" : "";
            // On all three PBS types a render matched occlusion to its baseline only as Linear.
            string? profile = use.Occlusion || use.Linear ? "PreferredProfile = Linear" : null;
            string url = use.OcclusionToGreen ? OcclusionInGreenUrl(source.GetInt32(), label) : ImageUrl(source.GetInt32());
            Written.Add((label + useLabel, Line(id, texture, url, use.NormalMap, profile)));
        }
        _ids[use] = id;
        return id;
    }

    // PBS_Metallic reads occlusion from green, so red is copied there and the rest stays.
    private string OcclusionInGreenUrl(int image, string label)
    {
        _repackedImages.Add(image);
        PixelImage source;
        try
        {
            source = ImageFile.Read(ImageBytes(file.Item("images", image))).Pixels.ToRgba();
        }
        catch (Exception unreadable) when (unreadable is NotSupportedException or InvalidDataException or ArgumentOutOfRangeException)
        {
            throw new GltfPackageException([$"image {label}: its occlusion map cannot be repacked: {unreadable.Message} Accept the loss with {GltfFindings.OcclusionTexture} in LeaveAtEngineDefault."]);
        }
        var samples = (byte[])source.Samples.Clone();
        int bytesPerSample = source.BytesPerSample;
        for (int pixel = 0; pixel < source.Width * source.Height; pixel++)
            Array.Copy(source.Samples, pixel * 4 * bytesPerSample, samples, (pixel * 4 + 1) * bytesPerSample, bytesPerSample);
        var repacked = new PixelImage(source.Width, source.Height, PixelLayout.Rgba, source.BitDepth, samples);
        return PackageLayout.AssetUrl(package.WriteAsset(PngFormat.Write(repacked)));
    }

    /// <summary>Whether a texture names an image the package can hold.</summary>
    public bool HasImage(int texture) => file.Item("textures", texture).TryGetProperty("source", out _);

    private string Line(string id, JsonElement texture, string url, bool normalMap, string? profile = null)
    {
        var members = new List<string> { $"URL = {String(url)}" };
        if (profile is not null)
            members.Add(profile);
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
        return $"StaticTexture2D as {id} {{ {string.Join("; ", Kept(members))} }}";
    }

    // Left out, the engine block-compresses the texture on the GPU (StaticTextureProvider).
    private List<string> Kept(List<string> members)
    {
        if (options.UncompressedTextures)
            members.Add("Uncompressed = true");
        return members;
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

    // Exact factors keep the source depth, any other factor writes 16 bits.
    private string MetallicMapUrl(int image, string label, MetallicRepack repack)
    {
        _repackedImages.Add(image);
        PixelImage source;
        RgbaImage map;
        try
        {
            source = ImageFile.Read(ImageBytes(file.Item("images", image))).Pixels;
            map = MetallicMap.FromGltfMetallicRoughness(source.ToRgbaImage(),
                new GltfMetallicMapOptions { MetallicFactor = repack.MetallicFactor, RoughnessFactor = repack.RoughnessFactor });
        }
        catch (Exception unreadable) when (unreadable is NotSupportedException or InvalidDataException or ArgumentOutOfRangeException)
        {
            throw new GltfPackageException([$"image {label}: its metallic map cannot be repacked: {unreadable.Message} Accept the loss with {GltfFindings.MetallicRoughnessTexture} in LeaveAtEngineDefault."]);
        }
        PixelImage pixels = PixelImage.FromRgbaImage(map, repack.Exact ? source.BitDepth : SixteenBits);
        if (!repack.Exact && source.BitDepth == SixteenBits)
        {
            double worst = WorstRoundingError(map, pixels);
            Findings.Add($"{GltfReportFindings.MetallicMapRounded}: image {label}: the metallic map with metallic factor {Float(repack.MetallicFactor)} and roughness factor {Float(repack.RoughnessFactor)} is rounded at 16 bits, worst error {worst.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} ({(worst * pixels.MaxSample).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} of a 16-bit step)");
        }
        return PackageLayout.AssetUrl(package.WriteAsset(PngFormat.Write(pixels)));
    }

    private static double WorstRoundingError(RgbaImage repacked, PixelImage rounded)
    {
        double worst = 0;
        for (int index = 0; index < repacked.Pixels.Length; index++)
        {
            int texel = index / RgbaImage.Channels;
            double stored = rounded.Sample(texel % rounded.Width, texel / rounded.Width, index % RgbaImage.Channels) / (double)rounded.MaxSample;
            worst = Math.Max(worst, Math.Abs(stored - repacked.Pixels[index]));
        }
        return worst;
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
