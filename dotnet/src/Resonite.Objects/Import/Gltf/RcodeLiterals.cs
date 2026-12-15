using System.Globalization;
using System.Text;

namespace Resonite.Objects.Import.Gltf;

// Values written as Resonite Code literals, each one parsing back to exactly the value it was written from.
internal static class RcodeLiterals
{
    public static string Float(float value)
    {
        if (!float.IsFinite(value))
            throw new GltfPackageException([$"{value} is not a finite number, which a saved field cannot hold"]);
        // The shortest text that parses back to the same float; the language has no exponent form.
        string shortest = value.ToString("R", CultureInfo.InvariantCulture);
        return shortest.Contains('E') ? ((decimal)(double)value).ToString(CultureInfo.InvariantCulture) : shortest;
    }

    public static string Float2(float x, float y) => $"float2({Float(x)}, {Float(y)})";

    public static string LinearColor(float r, float g, float b, float a) => $"colorX({Float(r)}, {Float(g)}, {Float(b)}, {Float(a)}, Linear)";

    public static string String(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (char character in text)
            builder.Append(character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => character.ToString(),
            });
        return builder.Append('"').ToString();
    }
}
