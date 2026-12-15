using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Resonite.Objects.Particles;

/// <summary>A white dot fading clear at its edge, drawn from a formula so no third-party image is carried.</summary>
public static class SoftDotSprite
{
    public const int DefaultSize = 64;
    private const byte NoFilter = 0;
    private const int RgbaBytes = 4;
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Alpha at distance 0 (centre) to 1 (edge): a smoothstep from 1 to 0, squared for a softer falloff.</summary>
    public static float Alpha(float distance)
    {
        float t = Math.Clamp(1f - distance, 0f, 1f);
        float smooth = t * t * (3f - 2f * t);
        return smooth * smooth;
    }

    /// <summary>The alpha of each pixel, sampled at the pixel's centre, rows from the top.</summary>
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
        var scanlines = new byte[size * (1 + size * RgbaBytes)];
        int at = 0;
        for (int row = 0; row < size; row++)
        {
            scanlines[at++] = NoFilter;
            for (int column = 0; column < size; column++)
            {
                scanlines[at++] = 255;
                scanlines[at++] = 255;
                scanlines[at++] = 255;
                scanlines[at++] = alpha[row, column];
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8;   // bit depth
        header[9] = 6;   // colour type: RGBA

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(scanlines);

        using var png = new MemoryStream();
        png.Write(Signature);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32([.. typeBytes, .. data]));
        output.Write(number);
    }

    // The CRC-32 the PNG specification names for chunks (ISO 3309, reflected polynomial 0xEDB88320).
    internal static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}
