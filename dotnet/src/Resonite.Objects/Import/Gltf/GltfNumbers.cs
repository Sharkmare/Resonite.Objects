using System.Text.Json;

namespace Resonite.Objects.Import.Gltf;

internal static class GltfNumbers
{
    // Exporters write double.MaxValue as the bounds of infinite data, and nothing reads them.
    private static bool IsNeverRead(string path, string name) =>
        name == "extras" || (name is "min" or "max" && path.StartsWith("accessors[", StringComparison.Ordinal));

    public static IEnumerable<string> Unfit(JsonElement element, string path = "")
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject().Where(property => !IsNeverRead(path, property.Name)))
                    foreach (string found in Unfit(property.Value, path.Length == 0 ? property.Name : $"{path}.{property.Name}"))
                        yield return found;
                break;
            case JsonValueKind.Array:
                int index = 0;
                foreach (JsonElement item in element.EnumerateArray())
                    foreach (string found in Unfit(item, $"{path}[{index++}]"))
                        yield return found;
                break;
            case JsonValueKind.Number:
                string written = element.GetRawText();
                float narrowed = element.GetSingle();
                bool writtenNonZero = written.Split('e', 'E')[0].AsSpan().IndexOfAnyInRange('1', '9') >= 0;
                if (!float.IsFinite(narrowed) || (narrowed == 0 && writtenNonZero))
                    yield return $"{path} is {written}, which does not fit a float";
                break;
        }
    }
}
