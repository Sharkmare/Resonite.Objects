using Resonite.Code.Syntax;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

public static partial class UixWriter
{
    private sealed partial class Build
    {
        // default(T) as a literal: a string's is null, which no option equals.
        private static string? DefaultLiteral(string valueType) => valueType switch
        {
            "string" => null,
            "bool" => "false",
            _ => TypedNumber(valueType, 0),
        };

        private static string TypedNumber(string valueType, double value, string context = "")
        {
            UixSpecException Refused() => new([string.Create(CultureInfo.InvariantCulture, $"{context}: {value} cannot be held exactly by a {valueType}")]);
            bool whole = value == Math.Truncate(value);
            return valueType switch
            {
                "float" => float.IsFinite((float)value) ? Float((float)value) : throw Refused(),
                "double" => RcodeText.Double(value) ?? throw Refused(),
                "int" => whole && value is >= int.MinValue and <= int.MaxValue ? ((int)value).ToString(CultureInfo.InvariantCulture) : throw Refused(),
                _ => whole && Math.Abs(value) <= LargestExactInteger ? ((long)value).ToString(CultureInfo.InvariantCulture) : throw Refused(),
            };
        }

        private static double Double(JsonNode node, string context)
        {
            if (node.GetValueKind() != JsonValueKind.Number)
                throw new UixSpecException([$"{context} is a number"]);
            double number = node.GetValue<double>();
            return double.IsFinite(number) ? number : throw new UixSpecException([$"{context}: {node.ToJsonString()} does not fit a double"]);
        }

        // A radio's option, as its value type writes it.
        private static string Literal(string valueType, JsonNode node, string context)
        {
            switch (valueType)
            {
                case "bool":
                    return UiBuilder.Bool(Bool(node, context));
                case "string":
                    return RcodeText.String(node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString());
                case "int" or "long":
                    if (node.GetValueKind() == JsonValueKind.Number && node.AsValue().TryGetValue(out long whole) && (valueType == "long" || whole is >= int.MinValue and <= int.MaxValue))
                        return whole.ToString(CultureInfo.InvariantCulture);
                    throw new UixSpecException([$"{context} is not an {valueType}"]);
                default:
                    return TypedNumber(valueType, Double(node, context), context);
            }
        }

        private static UiPadding Padding(UixElement element)
        {
            if (element.Prop("padding") is { } node)
                return UixValues.Padding(node, element.Context("padding"));
            var sides = (float[])DefaultOf(element, "padding")!;
            return new UiPadding(sides[0], sides[1], sides[2], sides[3]);
        }

        private static UiAlignment? ChildAlignment(UixElement element) =>
            element.Prop("childAlignment") is { } node ? Alignment(node, element.Context("childAlignment")) : null;

        private static object? DefaultOf(UixElement element, string key) => PropSpecs.Of(element.Type, key).Default;

        private static float NumberProp(UixElement element, string key) =>
            element.Prop(key) is { } node ? Number(node, element.Context(key)) : (float)DefaultOf(element, key)!;

        private static double DoubleProp(UixElement element, string key) =>
            element.Prop(key) is { } node ? Double(node, element.Context(key)) : Convert.ToDouble(DefaultOf(element, key), CultureInfo.InvariantCulture);

        private static bool BoolProp(UixElement element, string key) =>
            element.Prop(key) is { } node ? Bool(node, element.Context(key)) : DefaultOf(element, key) is true;

        private static string StringProp(UixElement element, string key) =>
            element.Prop(key) is { } node ? String(node, element.Context(key)) : (string)DefaultOf(element, key)!;

        private static UiColor ColorProp(UixElement element, string key) =>
            element.Prop(key) is { } node ? Color(node, element.Context(key)) : Named((string)DefaultOf(element, key)!);

        private static UiFloat2 Float2Prop(UixElement element, string key)
        {
            if (element.Prop(key) is { } node)
                return Float2(node, element.Context(key));
            var parts = (float[])DefaultOf(element, key)!;
            return new UiFloat2(parts[0], parts[1]);
        }
    }
}
