using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Resonite.Objects.Hands;

/// <summary>One array of an .npz archive: dtype descriptor ('<f4', '<f8', '<i4', '<i8', '|b1' or '<U<n>'), shape, and elements in C order.</summary>
public sealed record NumpyArray(string Descriptor, int[] Shape, Array Values)
{
    public int Length => Shape.Aggregate(1, (product, size) => product * size);

    public double[] AsDoubles() => Values switch
    {
        float[] floats => [.. floats.Select(v => (double)v)],
        double[] doubles => doubles,
        int[] ints => [.. ints.Select(v => (double)v)],
        long[] longs => [.. longs.Select(v => (double)v)],
        _ => throw new InvalidDataException($"A {Descriptor} array holds no numbers."),
    };

    public int[] AsInts() => Values switch
    {
        int[] ints => ints,
        long[] longs => [.. longs.Select(v => checked((int)v))],
        _ => throw new InvalidDataException($"A {Descriptor} array holds no integers."),
    };

    public string AsString() => Values is string[] { Length: 1 } text ? text[0] : throw new InvalidDataException($"A {Descriptor} array of shape ({string.Join(",", Shape)}) is not one string.");

    public static NumpyArray Of(float[] values, params int[] shape) => new("<f4", shape, values);
    public static NumpyArray Of(double[] values, params int[] shape) => new("<f8", shape, values);
    public static NumpyArray Of(int[] values, params int[] shape) => new("<i4", shape, values);
    public static NumpyArray Of(string text) => new($"<U{Math.Max(text.Length, 1)}", [], new[] { text });
}

/// <summary>The .npz container numpy.savez writes: a zip of version 1.0 .npy files.</summary>
public static partial class NumpyArchive
{
    private static readonly byte[] Magic = [0x93, (byte)'N', (byte)'U', (byte)'M', (byte)'P', (byte)'Y'];

    public static Dictionary<string, NumpyArray> Read(string path)
    {
        using ZipArchive zip = ZipFile.OpenRead(path);
        var arrays = new Dictionary<string, NumpyArray>(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using Stream stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            arrays[Path.GetFileNameWithoutExtension(entry.FullName)] = Parse(buffer.ToArray());
        }
        return arrays;
    }

    public static void Write(string path, IReadOnlyDictionary<string, NumpyArray> arrays)
    {
        using FileStream file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        foreach ((string name, NumpyArray array) in arrays)
        {
            using Stream entry = zip.CreateEntry(name + ".npy", CompressionLevel.Optimal).Open();
            byte[] encoded = Encode(array);
            entry.Write(encoded);
        }
    }

    private static NumpyArray Parse(byte[] bytes)
    {
        if (!bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Not a .npy array.");
        int major = bytes[6];
        int headerLength = major == 1 ? BitConverter.ToUInt16(bytes, 8) : BitConverter.ToInt32(bytes, 8);
        int headerStart = major == 1 ? 10 : 12;
        string header = Encoding.Latin1.GetString(bytes, headerStart, headerLength);
        string descriptor = DescriptorPattern().Match(header).Groups[1].Value;
        if (FortranPattern().Match(header).Groups[1].Value != "False")
            throw new InvalidDataException("Fortran-ordered arrays are not read.");
        int[] shape = [.. ShapePattern().Match(header).Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse)];
        int count = shape.Aggregate(1, (product, size) => product * size);
        ReadOnlySpan<byte> data = bytes.AsSpan(headerStart + headerLength);
        Array values = descriptor switch
        {
            "<f4" => Copy<float>(data, count),
            "<f8" => Copy<double>(data, count),
            "<i4" => Copy<int>(data, count),
            "<i8" => Copy<long>(data, count),
            "|b1" => data[..count].ToArray().Select(b => b != 0).ToArray(),
            _ when descriptor.StartsWith("<U", StringComparison.Ordinal) => Strings(data, int.Parse(descriptor[2..]), count),
            _ => throw new InvalidDataException($"The dtype {descriptor} is not read."),
        };
        return new NumpyArray(descriptor, shape, values);
    }

    private static T[] Copy<T>(ReadOnlySpan<byte> data, int count) where T : unmanaged =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, T>(data)[..count].ToArray();

    private static string[] Strings(ReadOnlySpan<byte> data, int width, int count)
    {
        var strings = new string[count];
        for (int i = 0; i < count; i++)
            strings[i] = Encoding.UTF32.GetString(data.Slice(i * width * 4, width * 4)).TrimEnd('\0');
        return strings;
    }

    private static byte[] Encode(NumpyArray array)
    {
        string shape = array.Shape.Length switch
        {
            0 => "()",
            1 => $"({array.Shape[0]},)",
            _ => "(" + string.Join(", ", array.Shape) + ")",
        };
        string header = $"{{'descr': '{array.Descriptor}', 'fortran_order': False, 'shape': {shape}, }}";
        int unpadded = Magic.Length + 4 + header.Length + 1;
        header = header.PadRight(header.Length + (64 - unpadded % 64) % 64) + "\n";
        using var output = new MemoryStream();
        output.Write(Magic);
        output.Write([1, 0]);
        output.Write(BitConverter.GetBytes((ushort)header.Length));
        output.Write(Encoding.Latin1.GetBytes(header));
        switch (array.Values)
        {
            case float[] floats: output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(floats.AsSpan())); break;
            case double[] doubles: output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(doubles.AsSpan())); break;
            case int[] ints: output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ints.AsSpan())); break;
            case string[] strings:
                int width = int.Parse(array.Descriptor[2..]);
                foreach (string text in strings)
                    output.Write(Encoding.UTF32.GetBytes(text.PadRight(width, '\0')));
                break;
            default: throw new InvalidDataException($"The dtype {array.Descriptor} is not written.");
        }
        return output.ToArray();
    }

    [GeneratedRegex(@"'descr':\s*'([^']+)'")]
    private static partial Regex DescriptorPattern();

    [GeneratedRegex(@"'fortran_order':\s*(True|False)")]
    private static partial Regex FortranPattern();

    [GeneratedRegex(@"'shape':\s*\(([^)]*)\)")]
    private static partial Regex ShapePattern();
}
