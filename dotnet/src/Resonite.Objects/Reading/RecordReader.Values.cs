using System.Globalization;
using System.Text;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Syntax;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Reading;

public sealed partial class RecordReader
{
    private string MemberValue(CatalogMember member, DataTreeNode data, string where) => member.Kind switch
    {
        MemberKind.Field => Value(data, member.Type!, where),
        MemberKind.Reference or MemberKind.Drive => Reference(data, where),
        MemberKind.List => List(data, item => Value(item, member.Type!, where), where),
        MemberKind.ReferenceList => List(data, item => Reference(item, where), where),
        MemberKind.StructList when member.Value is { Kind: MemberKind.Struct } element => List(data, item => Structure(element, item, where), where, structures: true),
        _ => RefuseValue($"{where} is a {member.Kind} member, which the language cannot write yet"),
    };

    // A structure as { Name = value }, read from the saver's layout.
    private string Structure(CatalogMember member, DataTreeNode node, string where)
    {
        if (node is not DataTreeDictionary structure)
            return RefuseValue($"{where} is a structure and holds no members");
        var members = _catalog.SyncObjectMembers(member.Type ?? "");
        if (members is null)
            return RefuseValue($"{where} is a {member.Type} structure, which the catalog does not describe");
        var written = new List<string>();
        foreach (var (key, value) in structure.Children)
        {
            if (key == IdKey || key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                continue;
            string memberWhere = $"{where}.{key}";
            if (!members.TryGetValue(key, out var inner))
                Refuse($"{memberWhere} is not a member of the catalog's {member.Type}");
            else if (!RcodeText.IsIdentifier(key))
                Refuse($"{memberWhere} is named with a keyword of the language, which a member line cannot hold");
            else if (inner.Kind == MemberKind.Struct)
                written.Add($"{key} = {Structure(inner, value, memberWhere)}");
            else if (value is DataTreeDictionary field && field.TryGet(DataKey, out var data))
                written.Add($"{key} = {MemberValue(inner, data, memberWhere)}");
            else
                Refuse($"{memberWhere} is saved without its data");
        }

        return written.Count == 0 ? "{ }" : $"{{ {string.Join("; ", written)} }}";
    }

    private string RefuseValue(string reason)
    {
        Refuse(reason);
        return Unreadable;
    }

    private string List(DataTreeNode data, Func<DataTreeNode, string> item, string where, bool structures = false)
    {
        if (data is not DataTreeList list)
            return RefuseValue($"{where} is a list member and holds no list");
        return "[" + string.Join(", ", list.Children.Select(entry => structures ? item(entry)
            : entry is DataTreeDictionary field && field.TryGet(DataKey, out var value) ? item(value) : RefuseValue($"{where} holds a list item with no data"))) + "]";
    }

    private string Reference(DataTreeNode data, string where)
    {
        if (data is DataTreeValue { IsNull: true })
            return "null";
        if (data is not DataTreeValue { Value: string id })
            return RefuseValue($"{where} is a reference and holds no id");
        if (!_owners.TryGetValue(id, out var owner))
            return RefuseValue($"{where} points at {id}, which is not in the record; the text reaches what an object does not hold through an external");
        if (owner.ListItem)
            return RefuseValue($"{where} points at an item of {owner.Member}, which a reference in the text cannot name");
        if (owner.Member is ComponentsField or ParentField)
            return RefuseValue($"{where} points at a slot's {owner.Member}, which a reference in the text cannot name");
        string alias = Alias(owner.Element);
        if (owner.Member is null)
            return "@" + alias;
        // The writer resolves "@alias.Name" of a slot to the slot's name field, as any other slot field.
        return IsMemberPath(owner.Member) ? $"@{alias}.{owner.Member}" : RefuseValue($"{where} points at the member {owner.Member}, whose name a reference cannot hold");
    }

    // A member, or a path into structures such as ColorDrivers[0].NormalColor.
    private static bool IsMemberPath(string path) => path.Split('.').All(part =>
    {
        int bracket = part.IndexOf('[');
        return RcodeText.IsIdentifier(bracket < 0 ? part : part[..bracket]) && (bracket < 0 || part[bracket..].All(character => char.IsDigit(character) || character is '[' or ']'));
    });

    private string AliasText(object element) => _aliases.TryGetValue(element, out string? alias) ? $" as {alias}" : "";

    private string Alias(object element)
    {
        if (_aliases.TryGetValue(element, out string? alias))
            return alias;
        string stem = element switch
        {
            SlotEntry slot => Words(slot.Name),
            // A dynamic variable is known by its name, the part of its path after the space.
            ComponentEntry component when StringMember(component, "VariableName") is { Length: > 0 } path => Words(path[(path.IndexOf('/') + 1)..]),
            ComponentEntry component => Words(component.Binding is { } binding ? Catalog.KeyBaseName(binding.Definition.Name) : "component"),
            _ => "element",
        };
        if (stem.Length == 0 || !Code.Syntax.Lexer.IsIdentifierStart(stem[0]))
            stem = "element_" + stem;
        alias = stem;
        for (int number = 2; !_usedAliases.Add(alias) || Code.Syntax.Lexer.Keywords.Contains(alias); number++)
            alias = $"{stem}_{number}";
        _aliases[element] = alias;
        return alias;
    }

    // "Supply Crate" to supply_crate, "PBS_Metallic" to pbs_metallic, so an alias echoes its name.
    private static string Words(string name)
    {
        var builder = new StringBuilder();
        char previous = ' ';
        foreach (char character in name)
        {
            if (char.IsLetterOrDigit(character))
            {
                if (char.IsUpper(character) && char.IsLower(previous) && builder.Length > 0)
                    builder.Append('_');
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }

            previous = character;
        }

        return builder.ToString().Trim('_');
    }

    // A saved value as a literal of its type: DataTreeConverter's encodings read back (see ValueEncoder).
    private string Value(DataTreeNode data, string typeName, string where)
    {
        if (data is DataTreeValue { IsNull: true })
            return "null";
        string type = typeName.TrimEnd('?');
        if (_catalog.FindType(type) is { Kind: TypeKind.Enum } enumType)
            return Enum(data, enumType, where);
        var vector = ValueEncoder.VectorName().Match(type);
        if (vector.Success)
            return Call(type, data, vector.Groups[1].Value, int.Parse(vector.Groups[2].Value, CultureInfo.InvariantCulture), where);
        switch (type)
        {
            case "floatQ" or "doubleQ":
                return Call(type, data, type == "floatQ" ? "float" : "double", 4, where);
            case "color":
                return Call(type, data, "float", 4, where);
            case "colorX":
                if (data is DataTreeList { Children.Count: 5 } color && color.Children[4] is DataTreeValue { Value: string profile } && RcodeText.IsIdentifier(profile))
                    return $"colorX({string.Join(", ", color.Children.Take(4).Select(channel => Scalar(channel, "float", where)))}, {profile})";
                return RefuseValue($"{where} is a colorX and does not hold four channels and a profile");
        }

        return Scalar(data, type, where);
    }

    private string Call(string type, DataTreeNode data, string element, int count, string where)
    {
        if (data is not DataTreeList { Children.Count: var length } list || length != count)
            return RefuseValue($"{where} is a {type} and does not hold {count} values");
        return $"{type}({string.Join(", ", list.Children.Select(item => Value(item, element, where)))})";
    }

    private string Enum(DataTreeNode data, CatalogType enumType, string where)
    {
        if (data is not DataTreeValue { Value: string text })
            return RefuseValue($"{where} is a {enumType.Name} and holds no name");
        var names = text.Split(", ");
        var unknown = names.Where(name => !enumType.Values.Contains(name)).ToList();
        return unknown.Count == 0
            ? string.Join(" | ", names)
            : RefuseValue($"{where} holds {string.Join(", ", unknown)}, which the catalog's {enumType.Name} does not have");
    }

    private string Scalar(DataTreeNode data, string type, string where)
    {
        if (data is not DataTreeValue { Value: { } value })
            return RefuseValue($"{where} is a {type} and holds no value");
        try
        {
            return type switch
            {
                "bool" => (bool)value ? "true" : "false",
                "string" => PlainString((string)value) is { } plain ? RcodeText.String(plain) : RefuseValue($"{where} is a string saved as a URL"),
                "Uri" => ((string)value).StartsWith(UrlPrefix, StringComparison.Ordinal) && !((string)value).StartsWith(UrlPrefix + UrlPrefix, StringComparison.Ordinal)
                    ? RcodeText.String(((string)value)[UrlPrefix.Length..])
                    : RefuseValue($"{where} is a Uri saved without the \"@\" DataTreeValue gives one"),
                "byte" or "sbyte" or "short" or "ushort" or "int" => Whole(Convert.ToInt64(value, CultureInfo.InvariantCulture), type, where),
                "uint" => unchecked((uint)Convert.ToInt32(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
                "long" => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                "ulong" => unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
                "float" => RcodeText.Float((float)Convert.ToDouble(value, CultureInfo.InvariantCulture)) ?? RefuseValue($"{where} holds {value}, which a literal cannot write"),
                "double" => RcodeText.Double(Convert.ToDouble(value, CultureInfo.InvariantCulture)) ?? RefuseValue($"{where} holds {value}, which a literal cannot write"),
                _ => RefuseValue($"{where} is a {type}, which the language has no literal for"),
            };
        }
        catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
        {
            return RefuseValue($"{where} is a {type} and holds {value} ({value.GetType().Name})");
        }
    }

    private string Whole(long value, string type, string where)
    {
        bool fits = type switch
        {
            "byte" => value is >= byte.MinValue and <= byte.MaxValue,
            "sbyte" => value is >= sbyte.MinValue and <= sbyte.MaxValue,
            "short" => value is >= short.MinValue and <= short.MaxValue,
            "ushort" => value is >= ushort.MinValue and <= ushort.MaxValue,
            _ => value is >= int.MinValue and <= int.MaxValue,
        };
        return fits ? value.ToString(CultureInfo.InvariantCulture) : RefuseValue($"{where} holds {value}, which a {type} cannot");
    }

    // A string field never holds DataTreeValue's URL form: "@" and more text, the "@" not doubled.
    private static string? PlainString(string text) => text.Length > 1 && text[0] == '@' && text[1] != '@' ? null : Unescape(text);

    // DataTreeValue.PreprocessString doubles the "@" a string starts with, so it is not read as a URL.
    private static string Unescape(string text) => text.Length > 2 && text.StartsWith(UrlPrefix + UrlPrefix, StringComparison.Ordinal) ? text[UrlPrefix.Length..] : text;
}
