using Resonite.Code.Syntax;
using System.Globalization;

namespace Resonite.Objects.Import.Gltf;

// Each Resonite Code literal written here parses back to exactly the value it was written from.
internal static class RcodeLiterals
{
    public static string Float(float value)
    {
        if (!float.IsFinite(value))
            throw new GltfPackageException([$"{value} is not a finite number, which a saved field cannot hold"]);
        // The shortest text that parses back to the same float, as the language has no exponent form.
        string shortest = value.ToString("R", CultureInfo.InvariantCulture);
        return shortest.Contains('E') ? ((decimal)(double)value).ToString(CultureInfo.InvariantCulture) : shortest;
    }

    public static string Float2(float x, float y) => $"float2({Float(x)}, {Float(y)})";

    public static string Float3(float x, float y, float z) => $"float3({Float(x)}, {Float(y)}, {Float(z)})";

    public static string FloatQ(float x, float y, float z, float w) => $"floatQ({Float(x)}, {Float(y)}, {Float(z)}, {Float(w)})";

    public static string LinearColor(float r, float g, float b, float a) => $"colorX({Float(r)}, {Float(g)}, {Float(b)}, {Float(a)}, Linear)";

    public static string String(string text) => RcodeText.String(text);
}
