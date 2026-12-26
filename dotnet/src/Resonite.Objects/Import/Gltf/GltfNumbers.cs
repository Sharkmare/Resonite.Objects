using System.Text.Json;

namespace Resonite.Objects.Import.Gltf;

internal static class GltfNumbers
{
    public static float ReadSingle(this JsonElement number, string member)
    {
        float narrowed = number.GetSingle();
        return float.IsFinite(narrowed) ? narrowed : throw new GltfPackageException([PastRange(number, member)]);
    }

    // The hand model computes in double, and the engine it predicts holds floats.
    public static double ReadHandNumber(this JsonElement number, string member) =>
        float.IsFinite(number.GetSingle()) ? number.GetDouble() : throw new InvalidDataException(PastRange(number, member));

    private static string PastRange(JsonElement number, string member) => $"{member} is {number.GetRawText()}, past the range of a float";
}
