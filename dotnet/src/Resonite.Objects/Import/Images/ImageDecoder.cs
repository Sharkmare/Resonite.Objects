using System.Runtime.InteropServices;
using Resonite.Assets.Textures;
using StbImageSharp;

namespace Resonite.Objects.Import.Images;

public sealed class ImageDecodeException(string message) : Exception(message);

/// <summary>An image decoded at the depth it was stored at: <see cref="BitsPerChannel"/> is 8 or 16, and every channel
/// of <see cref="Image"/> is the stored integer over its maximum, so multiplying back gives the stored value.</summary>
public sealed record DecodedImage(RgbaImage Image, int BitsPerChannel);

// PNG, JPEG and the other formats stb_image reads (StbImageSharp 2.30.16), as RGBA with no colour conversion: the
// stored values, as a data texture needs them. stb_image applies no gamma on its 8 and 16 bit paths; its float path
// (stbi_loadf) converts with a 2.2 gamma, so it is never used.
public static class ImageDecoder
{
    private const int Rgba = 4;
    private const float EightBitMaximum = byte.MaxValue;
    private const float SixteenBitMaximum = ushort.MaxValue;

    public static DecodedImage Decode(byte[] bytes)
    {
        bool sixteenBit;
        using (var probe = new MemoryStream(bytes, writable: false))
            sixteenBit = StbImage.stbi__is_16_main(new StbImage.stbi__context(probe)) != 0;
        return sixteenBit ? DecodeSixteenBit(bytes) : DecodeEightBit(bytes);
    }

    private static DecodedImage DecodeEightBit(byte[] bytes)
    {
        ImageResult decoded;
        try
        {
            decoded = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (InvalidOperationException exception)
        {
            throw new ImageDecodeException($"the image does not decode: {exception.Message}");
        }

        var image = new RgbaImage(decoded.Width, decoded.Height);
        for (int index = 0; index < decoded.Data.Length; index++)
            image.Pixels[index] = decoded.Data[index] / EightBitMaximum;
        return new DecodedImage(image, 8);
    }

    // ImageResult has no 16-bit form, so this calls the stb_image function it would: stbi__load_and_postprocess_16bit,
    // whose buffer CRuntime.malloc took with Marshal.AllocHGlobal and Marshal.FreeHGlobal returns.
    private static unsafe DecodedImage DecodeSixteenBit(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        int width, height, channels;
        ushort* pixels = StbImage.stbi__load_and_postprocess_16bit(new StbImage.stbi__context(stream), &width, &height, &channels, Rgba);
        if (pixels is null)
            throw new ImageDecodeException($"the 16-bit image does not decode: {StbImage.stbi__g_failure_reason}");
        try
        {
            var image = new RgbaImage(width, height);
            for (int index = 0; index < image.Pixels.Length; index++)
                image.Pixels[index] = pixels[index] / SixteenBitMaximum;
            return new DecodedImage(image, 16);
        }
        finally
        {
            Marshal.FreeHGlobal((nint)pixels);
        }
    }
}
