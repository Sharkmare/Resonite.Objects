using System.Globalization;
using System.Text.RegularExpressions;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

/// <summary>Encodes a checked literal as the engine saves it: small integers as 32-bit, enums by name.</summary>
public static partial class ValueEncoder
{
    [GeneratedRegex("^(bool|byte|sbyte|short|ushort|int|uint|long|ulong|float|double)([234])$")]
    private static partial Regex VectorName();

    public static DataTreeNode Encode(Expression value, string typeName, Catalog catalog)
    {
        var type = typeName.TrimEnd('?');
        if (value is LiteralExpression { Kind: LiteralKind.Null })
            return DataTreeValue.Null;
        if (catalog.FindType(type) is { Kind: TypeKind.Enum } enumType)
            return new DataTreeValue(EnumText(value, enumType));

        var vector = VectorName().Match(type);
        if (vector.Success)
            return EncodeElements(((CallExpression)value).Arguments, vector.Groups[1].Value, catalog);
        switch (type)
        {
            case "floatQ" or "doubleQ":
                return EncodeQuaternion((CallExpression)value, type == "floatQ" ? "float" : "double", catalog);
            case "color":
                return EncodeElements(((CallExpression)value).Arguments, "float", catalog);
            case "colorX":
            {
                var arguments = ((CallExpression)value).Arguments;
                var color = EncodeElements(arguments.Take(4).ToList(), "float", catalog);
                color.Add(new DataTreeValue(((NameExpression)arguments[4].Value).Name));
                return color;
            }
        }

        return EncodeScalar((LiteralExpression)value, type);
    }

    public static DataTreeValue EncodeScalar(LiteralExpression literal, string type) => type switch
    {
        "bool" => new DataTreeValue((bool)literal.Value!),
        "string" => new DataTreeValue(EscapeString((string)literal.Value!)),
        "Uri" => new DataTreeValue(UrlPrefix + (string)literal.Value!),
        "byte" => new DataTreeValue((int)checked((byte)Whole(literal))),
        "sbyte" => new DataTreeValue((int)checked((sbyte)Whole(literal))),
        "short" => new DataTreeValue((int)checked((short)Whole(literal))),
        "ushort" => new DataTreeValue((int)checked((ushort)Whole(literal))),
        "int" => new DataTreeValue(checked((int)Whole(literal))),
        "uint" => new DataTreeValue(unchecked((int)checked((uint)Whole(literal)))),
        "long" => new DataTreeValue(checked((long)Whole(literal))),
        "ulong" => new DataTreeValue(unchecked((long)checked((ulong)Whole(literal)))),
        "float" => new DataTreeValue((double)Single(literal)),
        "double" => new DataTreeValue(Double(literal)),
        _ => throw new ObjectSaveException($"version 1 cannot save a {type} value"),
    };

    // DataTreeValue saves a Uri as "@text", so the string "@x" is saved as "@@x" (docs/records.md).
    private const string UrlPrefix = "@";

    public static string EscapeString(string text) => text.Length > 1 && text[0] == '@' ? UrlPrefix + text : text;

    // FrooxEngine floatQ.Euler then floatQ.EulerRad, in single precision as the engine computes it.
    public static (float X, float Y, float Z, float W) EulerToQuaternion(float x, float y, float z)
    {
        const float degreesToRadians = (float)Math.PI / 180f;
        var halfX = x * degreesToRadians * 0.5f;
        var halfY = y * degreesToRadians * 0.5f;
        var halfZ = z * degreesToRadians * 0.5f;
        var sinX = MathF.Sin(halfX);
        var sinY = MathF.Sin(halfY);
        var sinZ = MathF.Sin(halfZ);
        var cosX = MathF.Cos(halfX);
        var cosY = MathF.Cos(halfY);
        var cosZ = MathF.Cos(halfZ);
        return (cosY * sinX * cosZ + sinY * cosX * sinZ,
            sinY * cosX * cosZ - cosY * sinX * sinZ,
            cosY * cosX * sinZ - sinY * sinX * cosZ,
            cosY * cosX * cosZ + sinY * sinX * sinZ);
    }

    private static DataTreeList EncodeQuaternion(CallExpression call, string element, Catalog catalog)
    {
        if (call.Type.Name != "euler")
            return EncodeElements(call.Arguments, element, catalog);
        var angles = call.Arguments.Select(argument => Single((LiteralExpression)argument.Value)).ToArray();
        var (x, y, z, w) = EulerToQuaternion(angles[0], angles[1], angles[2]);
        var list = new DataTreeList();
        foreach (var component in new[] { x, y, z, w })
            list.Add(new DataTreeValue((double)component));
        return list;
    }

    private static DataTreeList EncodeElements(IReadOnlyList<Argument> arguments, string element, Catalog catalog)
    {
        var list = new DataTreeList();
        foreach (var argument in arguments)
            list.Add(Encode(argument.Value, element, catalog));
        return list;
    }

    // Enum.ToString of a flags value, which DataTreeValue.FromEnum writes, joins names with ", ".
    private static string EnumText(Expression value, CatalogType enumType)
    {
        var names = new List<string>();
        Collect(value, names);
        return string.Join(", ", enumType.Values.Where(names.Contains));
    }

    private static void Collect(Expression value, List<string> names)
    {
        if (value is NameExpression name)
        {
            names.Add(name.Name);
        }
        else if (value is BinaryExpression { Operator: "|" } flags)
        {
            Collect(flags.Left, names);
            Collect(flags.Right, names);
        }
    }

    internal static float Single(LiteralExpression literal)
    {
        double number = Double(literal);
        float narrowed = (float)number;
        return float.IsFinite(narrowed) && (narrowed != 0 || number == 0) ? narrowed
            : throw new ObjectSaveException(string.Create(CultureInfo.InvariantCulture, $"{number} does not fit a float, which would save it as {narrowed}"));
    }

    internal static double Double(LiteralExpression literal)
    {
        double number = Number(literal);
        return double.IsFinite(number) ? number
            : throw new ObjectSaveException(string.Create(CultureInfo.InvariantCulture, $"the number is too large for a double and would save as {number}"));
    }

    private static decimal Whole(LiteralExpression literal) => (decimal)literal.Value!;

    private static double Number(LiteralExpression literal) => literal.Value is decimal whole ? (double)whole : (double)literal.Value!;
}
