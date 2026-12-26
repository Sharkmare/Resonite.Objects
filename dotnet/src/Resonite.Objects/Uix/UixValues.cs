using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Uix;

/// <summary>A colour as the engine holds it after the spec is read, in sRGB as every spec form is.</summary>
public readonly record struct UiColor(float R, float G, float B, float A)
{
    // color32 widens a byte by this factor (Elements.Core color32 to color), not by dividing by 255.
    private const float ByteToChannel = 0.003921569f;

    public static UiColor White { get; } = new(1, 1, 1, 1);
    public static UiColor Black { get; } = new(0, 0, 0, 1);
    public static UiColor Clear { get; } = new(0, 0, 0, 0);

    public static UiColor FromBytes(int r, int g, int b, int a) => new(r * ByteToChannel, g * ByteToChannel, b * ByteToChannel, a * ByteToChannel);

    public string Text => $"colorX({UixValues.Float(R)}, {UixValues.Float(G)}, {UixValues.Float(B)}, {UixValues.Float(A)}, sRGB)";
}

public readonly record struct UiFloat2(float X, float Y)
{
    public static UiFloat2 Zero { get; } = new(0, 0);
    public static UiFloat2 One { get; } = new(1, 1);
    public string Text => $"float2({UixValues.Float(X)}, {UixValues.Float(Y)})";
}

public readonly record struct UiFloat4(float X, float Y, float Z, float W)
{
    public string Text => $"float4({UixValues.Float(X)}, {UixValues.Float(Y)}, {UixValues.Float(Z)}, {UixValues.Float(W)})";
}

public readonly record struct UiPadding(float Top, float Right, float Bottom, float Left)
{
    public static UiPadding None { get; } = new(0, 0, 0, 0);
}

/// <summary>Elements.Core Alignment, in its declared order.</summary>
public enum UiAlignment
{
    TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight,
}

public static class UixValues
{
    public static readonly string[] NineSliceSizings = ["FixedSize", "TextureSize", "RectWidth", "RectHeight"];
    public static readonly string[] TextureFilterModes = ["Point", "Bilinear", "Trilinear", "Anisotropic"];

    // The RadiantUI_Constants a spec names a colour by, from FrooxEngine RadiantUI_Constants.
    private static readonly Dictionary<string, UiColor> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["background"] = Hex("#11151d"),
        ["dark"] = Hex("#11151d"),
        ["mid"] = Hex("#2b2f35"),
        ["darklight"] = Hex("#4a4a4d"),
        ["midlight"] = Hex("#86888b"),
        ["light"] = Hex("#e1e1e0"),
        ["disabled"] = Hex("#4d4d4d"),
        ["text"] = Hex("#e1e1e0"),
        ["button"] = Hex("#2b2f35"),
        ["highlight"] = Hex("#492f64"),
        ["header"] = Hex("#1a2a36"),
        ["heading"] = Hex("#ba64f2"),
        ["label"] = Hex("#f8f770"),
        ["yellow"] = Hex("#f8f770"),
        ["green"] = Hex("#59eb5c"),
        ["red"] = Hex("#ff7676"),
        ["purple"] = Hex("#ba64f2"),
        ["cyan"] = Hex("#61d1fa"),
        ["orange"] = Hex("#e69e50"),
        ["white"] = UiColor.White,
        ["black"] = UiColor.Black,
        ["clear"] = UiColor.Clear,
    };

    public static IEnumerable<string> ColorNames => NamedColors.Keys;

    public static UiColor Named(string name) => NamedColors[name];

    public static string Float(float value) => RcodeText.Float(value) ?? throw new UixSpecException([$"{value} is not a finite number"]);

    // color32.FromHexCode: 3, 4, 6 or 8 hex digits after an optional '#', each short digit doubled.
    public static bool TryHex(string text, out UiColor color)
    {
        color = default;
        string digits = text.Trim();
        if (digits.StartsWith('#'))
            digits = digits[1..];
        int width = digits.Length is 3 or 4 ? 1 : digits.Length is 6 or 8 ? 2 : 0;
        if (width == 0)
            return false;
        var channels = new int[4];
        channels[3] = 255;
        for (int index = 0; index < digits.Length / width; index++)
        {
            if (!int.TryParse(digits.AsSpan(index * width, width), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int channel))
                return false;
            channels[index] = width == 1 ? channel * 17 : channel;
        }
        color = UiColor.FromBytes(channels[0], channels[1], channels[2], channels[3]);
        return true;
    }

    public static UiColor Color(JsonNode? node, string context) => node?.GetValueKind() switch
    {
        JsonValueKind.String => StringColor(node.GetValue<string>(), context),
        JsonValueKind.Object => new UiColor(Channel(node, "r", 0, context), Channel(node, "g", 0, context), Channel(node, "b", 0, context), Channel(node, "a", 1, context)),
        JsonValueKind.Array => Floats(node.AsArray(), 4, 1, context) is var parts ? new UiColor(parts[0], parts[1], parts[2], parts[3]) : default,
        _ => throw Problem(context, "a colour is a \"#hex\" string, a named colour, {r,g,b,a} or [r,g,b,a]"),
    };

    private static UiColor StringColor(string text, string context)
    {
        if (text.StartsWith('#'))
            return TryHex(text, out var parsed) ? parsed : throw Problem(context, $"bad hex colour '{text}'");
        return NamedColors.TryGetValue(text, out var named)
            ? named
            : throw Problem(context, $"unknown colour '{text}'; use \"#rrggbb[aa]\", {{r,g,b,a}}, [r,g,b,a] or one of {string.Join(", ", NamedColors.Keys)}");
    }

    private static float Channel(JsonNode node, string channel, float fallback, string context) =>
        node[channel] is { } value ? Number(value, $"{context}.{channel}") : fallback;

    public static UiFloat2 Float2(JsonNode? node, string context) => node?.GetValueKind() switch
    {
        JsonValueKind.Array => Floats(node.AsArray(), 2, 0, context) is var parts ? new UiFloat2(parts[0], parts[1]) : default,
        JsonValueKind.Object => new UiFloat2(Channel(node, "x", 0, context), Channel(node, "y", 0, context)),
        JsonValueKind.Number => new UiFloat2(Number(node, context), Number(node, context)),
        _ => throw Problem(context, "expected [x,y], {x,y} or one number"),
    };

    public static UiFloat4 Float4(JsonNode? node, string context) => node?.GetValueKind() switch
    {
        JsonValueKind.Number => Number(node, context) is var all ? new UiFloat4(all, all, all, all) : default,
        JsonValueKind.Array => Floats(node.AsArray(), 4, 0, context) is var parts ? new UiFloat4(parts[0], parts[1], parts[2], parts[3]) : default,
        JsonValueKind.Object => new UiFloat4(Channel(node, "x", 0, context), Channel(node, "y", 0, context), Channel(node, "z", 0, context), Channel(node, "w", 0, context)),
        _ => throw Problem(context, "expected [x,y,z,w], {x,y,z,w} or one number"),
    };

    public static UiPadding Padding(JsonNode? node, string context) => node?.GetValueKind() switch
    {
        JsonValueKind.Number => Number(node, context) is var all ? new UiPadding(all, all, all, all) : default,
        JsonValueKind.Array => Floats(node.AsArray(), 4, 0, context) is var parts ? new UiPadding(parts[0], parts[1], parts[2], parts[3]) : default,
        _ => throw Problem(context, "padding is a number or [top,right,bottom,left]"),
    };

    public static UiAlignment Alignment(JsonNode? node, string context) =>
        Enum.TryParse<UiAlignment>(String(node, context), ignoreCase: true, out var alignment) && Enum.IsDefined(alignment)
            ? alignment
            : throw Problem(context, $"unknown alignment; valid: {string.Join(", ", Enum.GetNames<UiAlignment>())}");

    // Enum names are matched as Enum.TryParse(ignoreCase) matches them, and written as declared.
    public static string EnumName(JsonNode? node, string[] names, string what, string context)
    {
        string text = node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node?.ToJsonString() ?? "";
        return names.FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
            ?? throw Problem(context, $"unknown {what} '{text}'; valid: {string.Join(", ", names)}");
    }

    public static float Number(JsonNode? node, string context)
    {
        if (node?.GetValueKind() != JsonValueKind.Number)
            throw Problem(context, "expected a number");
        float narrowed = node.GetValue<float>();
        return float.IsFinite(narrowed) && (narrowed != 0 || node.GetValue<double>() == 0) ? narrowed
            : throw Problem(context, $"{node.ToJsonString()} does not fit a float");
    }

    public static bool Bool(JsonNode? node, string context) => node?.GetValueKind() switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Problem(context, "expected true or false"),
    };

    public static string String(JsonNode? node, string context) =>
        node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : throw Problem(context, "expected a string");

    public static string LayoutHorizontal(UiAlignment alignment) => ((int)alignment % 3) switch { 0 => "Left", 1 => "Center", _ => "Right" };

    public static string LayoutVertical(UiAlignment alignment) => ((int)alignment / 3) switch { 0 => "Top", 1 => "Middle", _ => "Bottom" };

    // A short array is padded with the fill value and a long one is cut, as UIXSpec.ParseFloatArray does.
    private static float[] Floats(JsonArray values, int count, float fill, string context)
    {
        var parts = Enumerable.Repeat(fill, count).ToArray();
        for (int index = 0; index < Math.Min(count, values.Count); index++)
            parts[index] = Number(values[index], $"{context}[{index}]");
        return parts;
    }

    private static UiColor Hex(string text) => TryHex(text, out var color) ? color : throw new InvalidOperationException(text);

    private static UixSpecException Problem(string context, string message) => new([$"{context}: {message}"]);
}
