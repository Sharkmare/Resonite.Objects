using System.Text.Json.Nodes;
using Resonite.Assets.Textures;
using Resonite.Objects.Import.Images;

namespace Resonite.Objects.Tests;

public class ImageDecoderTests
{
    private static string ImagesFolder => Path.Combine(RepositoryPaths.Root, "fixtures", "images");
    private static JsonObject Expected { get; } = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(ImagesFolder, "images.json")))!;

    public static TheoryData<string> Fixtures()
    {
        var names = new TheoryData<string>();
        foreach (var (name, _) in Expected)
            names.Add(name);
        return names;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Each_image_decodes_to_the_values_it_stores(string name)
    {
        var expected = Expected[name]!;
        var decoded = ImageDecoder.Decode(File.ReadAllBytes(Path.Combine(ImagesFolder, name)));
        Assert.Equal((int)expected["bits"]!, decoded.BitsPerChannel);
        Assert.Equal((int)expected["width"]!, decoded.Image.Width);
        Assert.Equal((int)expected["height"]!, decoded.Image.Height);
        int maximum = (1 << decoded.BitsPerChannel) - 1, tolerance = (int)expected["tolerance"]!;
        var stored = expected["rgba"]!.AsArray().SelectMany(pixel => pixel!.AsArray().Select(value => (int)value!)).ToArray();
        var read = decoded.Image.Pixels.Select(value => (int)MathF.Round(value * maximum)).ToArray();
        Assert.Equal(stored.Length, read.Length);
        for (int index = 0; index < stored.Length; index++)
            Assert.True(Math.Abs(stored[index] - read[index]) <= tolerance, $"{name} channel {index}: stored {stored[index]}, read {read[index]}");
    }

    // The DDS storage chosen for a decoded image holds every value it decoded, so 16-bit channels are not narrowed to 8.
    // Level 0 is compared; the levels below it are generated from it, as a linear data texture's are.
    [Theory]
    [InlineData("rgba_8bit.png", DdsStorage.Bgra8)]
    [InlineData("rgba_16bit.png", DdsStorage.Rgba32F)]
    [InlineData("grey_16bit.png", DdsStorage.Rgba32F)]
    public void A_decoded_image_keeps_its_depth_through_the_dds_storage(string name, DdsStorage levelZeroStorage)
    {
        var decoded = ImageDecoder.Decode(File.ReadAllBytes(Path.Combine(ImagesFolder, name)));
        Assert.Equal(levelZeroStorage, DdsStorages.Choose([decoded.Image]));
        var chain = MipChain.Build(decoded.Image, new ChainSettings { ColourSpace = ColourSpace.Linear });
        var storage = DdsStorages.Choose(chain);
        var written = DdsFormat.Decode(DdsFormat.Encode(storage, chain));
        Assert.Equal(decoded.Image.Pixels, written.Levels[0].Pixels);
    }

    [Fact]
    public void A_cut_off_16_bit_image_is_refused()
    {
        byte[] whole = File.ReadAllBytes(Path.Combine(ImagesFolder, "rgba_16bit.png"));
        var refusal = Assert.Throws<ImageDecodeException>(() => ImageDecoder.Decode(whole[..(whole.Length - 30)]));
        Assert.StartsWith("the 16-bit image does not decode", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bytes_that_are_no_image_are_refused()
    {
        var refusal = Assert.Throws<ImageDecodeException>(() => ImageDecoder.Decode("not an image"u8.ToArray()));
        Assert.StartsWith("the image does not decode", refusal.Message, StringComparison.Ordinal);
    }
}
