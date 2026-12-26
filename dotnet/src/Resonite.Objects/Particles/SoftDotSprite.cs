using System.IO.Compression;
using Resonite.Assets.Textures;

namespace Resonite.Objects.Particles;

public static class SoftDotSprite
{
    public const int DefaultSize = 64;

    public static float Alpha(float distance)
    {
        float t = Math.Clamp(1f - distance, 0f, 1f);
        float smooth = t * t * (3f - 2f * t);
        return smooth * smooth;
    }

    public static byte[,] AlphaGrid(int size)
    {
        var grid = new byte[size, size];
        float radius = size / 2f;
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                float dx = (column + 0.5f - radius) / radius, dy = (row + 0.5f - radius) / radius;
                grid[row, column] = (byte)Math.Round(Alpha(MathF.Sqrt(dx * dx + dy * dy)) * 255f);
            }
        }
        return grid;
    }

    public static byte[] Png(int size = DefaultSize)
    {
        if (size < 2)
            throw new ArgumentOutOfRangeException(nameof(size), size, "a dot needs at least 2 pixels a side");
        var alpha = AlphaGrid(size);
        var image = new PixelImage(size, size, PixelLayout.Rgba, 8);
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
                ((ReadOnlySpan<byte>)[255, 255, 255, alpha[row, column]]).CopyTo(image.Samples.AsSpan((row * size + column) * image.Channels));
        return PngFormat.Write(image, new PngWriteOptions { Filter = PngFilterChoice.None, Compression = CompressionLevel.SmallestSize });
    }
}
