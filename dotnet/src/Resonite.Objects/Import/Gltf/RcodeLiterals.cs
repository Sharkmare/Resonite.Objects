using Resonite.Code.Syntax;

namespace Resonite.Objects.Import.Gltf;

internal static class RcodeLiterals
{
    public static string Float(float value) =>
        RcodeText.Float(value) ?? throw new GltfPackageException([$"{value} is not a finite number, which a saved field cannot hold"]);

    public static void Named(string where, Action write)
    {
        try
        {
            write();
        }
        catch (GltfPackageException refused)
        {
            throw new GltfPackageException([.. refused.Reasons.Select(reason => $"{where}: {reason}")]);
        }
    }

    public static string Float2(float x, float y) => $"float2({Float(x)}, {Float(y)})";

    public static string Float3(float x, float y, float z) => $"float3({Float(x)}, {Float(y)}, {Float(z)})";

    public static string FloatQ(float x, float y, float z, float w) => $"floatQ({Float(x)}, {Float(y)}, {Float(z)}, {Float(w)})";

    public static string LinearColor(float r, float g, float b, float a) => $"colorX({Float(r)}, {Float(g)}, {Float(b)}, {Float(a)}, Linear)";

    public static string String(string text) => RcodeText.String(text);
}
