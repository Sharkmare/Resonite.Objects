using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Reading;

public sealed class RecordReadException(IReadOnlyList<string> reasons)
    : Exception($"the record cannot be written as Resonite Code: {string.Join("; ", reasons)}")
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}

// A Slot.SaveObject record as Resonite Code, refusing all it cannot say rather than leaving it out.
public sealed partial class RecordReader
{
    // The slot fields a slot line may set, each written only when it differs from SlotFieldDefaults.
    private static readonly Dictionary<string, string> SlotFieldTypes = new(StringComparer.Ordinal)
    {
        ["Tag"] = "string", ["Active"] = "bool", ["Persistent"] = "bool", ["Position"] = "float3",
        ["Rotation"] = "floatQ", ["Scale"] = "float3", ["OrderOffset"] = "long",
    };

    private static readonly Dictionary<string, string> SlotFieldDefaults = new(StringComparer.Ordinal)
    {
        ["Tag"] = "null", ["Active"] = "true", ["Persistent"] = "true", ["Position"] = "float3(0, 0, 0)",
        ["Rotation"] = "floatQ(0, 0, 0, 1)", ["Scale"] = "float3(1, 1, 1)", ["OrderOffset"] = "0",
    };

    private const string NameField = "Name";
    private const string ComponentsField = "Components";
    private const string ParentField = "ParentReference";
    private const string IdKey = "ID";
    private const string DataKey = "Data";
    private const string IdOnlySuffix = "-ID";
    private const string UrlPrefix = "@";
    private const string Unreadable = "?";
    private const string SpaceComponent = "DynamicVariableSpace";
    private const string ValueVariableComponent = "DynamicValueVariable";
    private const string ReferenceVariableComponent = "DynamicReferenceVariable";

    [GeneratedRegex("^(bool|byte|sbyte|short|ushort|int|uint|long|ulong|float|double)([234])$")]
    private static partial Regex VectorName();

    private readonly Catalog _catalog;
    private readonly List<string> _reasons = [];
    private readonly Dictionary<string, Owner> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<object, string> _aliases = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _usedAliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> _declaredVariablePaths = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Encoded, int Arguments), CatalogComponent> _componentsByEncoding = [];
    private readonly Dictionary<string, string> _typesByEncoding = new(StringComparer.Ordinal);
    private List<string> _types = [];
    private Dictionary<string, int> _typeVersions = new(StringComparer.Ordinal);

    private sealed class SlotEntry(string path)
    {
        public string Path { get; } = path;
        public string Name { get; set; } = Unreadable;
        public DataTreeDictionary Fields { get; } = new();
        public List<ComponentEntry> Components { get; } = [];
        public List<SlotEntry> Children { get; } = [];
        public List<GraphEntry> Graphs { get; } = [];
        public List<string> Lines { get; } = [];
    }

    private sealed class ComponentEntry(string where)
    {
        public string Where { get; } = where;
        public string TypeText { get; set; } = Unreadable;
        public BoundComponent? Binding { get; set; }
        public DataTreeDictionary Data { get; init; } = new();
        public List<(string Key, string Text)> Members { get; } = [];
    }

    // What a saved id names: an element, one of its members, or an item of a list member.
    private sealed record Owner(object Element, string? Member, bool ListItem);

    private RecordReader(Catalog catalog)
    {
        _catalog = catalog;
        foreach (var component in catalog.Components.Values)
            _componentsByEncoding[(component.Encoded, component.TypeParameters.Count)] = component;
        foreach (var type in catalog.Types.Values)
            _typesByEncoding.TryAdd(type.Encoded, type.Name);
        IndexNodeDefinitions();
    }

    public static string Read(DataTreeDictionary record, Catalog catalog) => new RecordReader(catalog).ReadRecord(record);

    public static string Literal(Code.Syntax.Expression value, string typeName, Catalog catalog)
    {
        var reader = new RecordReader(catalog);
        string text = reader.Value(Saving.ValueEncoder.Encode(value, typeName, catalog), typeName, "the value");
        return reader._reasons.Count == 0 ? text : throw new RecordReadException(reader._reasons);
    }

    private string ReadRecord(DataTreeDictionary record)
    {
        _types = record.TryGet("Types", out var types) && types is DataTreeList typeList
            ? [.. typeList.Children.Select(entry => entry is DataTreeValue { Value: string encoded } ? encoded : Unreadable)]
            : [];
        _typeVersions = record.TryGet("TypeVersions", out var versions) && versions is DataTreeDictionary versionTable
            ? versionTable.Children.ToDictionary(pair => pair.Key, pair => Convert.ToInt32(((DataTreeValue)pair.Value).Value, CultureInfo.InvariantCulture), StringComparer.Ordinal)
            : new Dictionary<string, int>(StringComparer.Ordinal);
        if (!record.TryGet("Object", out var objectNode) || objectNode is not DataTreeDictionary objectSlot)
            throw new RecordReadException(["the record has no Object"]);

        var root = IndexSlot(objectSlot, "the object");
        // Every value is read first, because reading a reference is what gives its target an alias.
        ReadValues(root);
        var text = new StringBuilder();
        WriteSlot(text, root, depth: 0);
        if (_reasons.Count > 0)
            throw new RecordReadException(_reasons);
        return text.ToString();
    }

    private void Refuse(string reason) => _reasons.Add(reason);

    private void Claim(DataTreeNode? idNode, Owner owner, string where)
    {
        if (idNode is not DataTreeValue { Value: string id })
        {
            Refuse($"{where} has no id");
            return;
        }

        if (!_owners.TryAdd(id, owner))
            Refuse($"{where} has the id {id}, which an earlier element already has");
    }

    private SlotEntry IndexSlot(DataTreeDictionary data, string path)
    {
        var slot = new SlotEntry(path);
        foreach (var (key, value) in data.Children)
        {
            switch (key)
            {
                case IdKey:
                    Claim(value, new Owner(slot, null, false), path);
                    break;
                case ParentField:
                    Claim(value, new Owner(slot, ParentField, false), $"{path} {ParentField}");
                    break;
                case "Children":
                    foreach (var child in ((DataTreeList)value).Children.Cast<DataTreeDictionary>())
                    {
                        if (IndexGraph(child, $"{path}/{SlotName(child)}") is { } graph)
                            slot.Graphs.Add(graph);
                        else
                            slot.Children.Add(IndexSlot(child, $"{path}/{SlotName(child)}"));
                    }

                    break;
                case ComponentsField:
                    var bag = (DataTreeDictionary)value;
                    Claim(bag[IdKey], new Owner(slot, ComponentsField, false), $"{path} {ComponentsField}");
                    foreach (var entry in ((DataTreeList)bag[DataKey]).Children.Cast<DataTreeDictionary>())
                        slot.Components.Add(IndexComponent(entry, path));
                    break;
                default:
                    if (key != NameField && !SlotFieldTypes.ContainsKey(key))
                    {
                        Refuse($"slot {path} holds {key}, which is not a slot field Slot.Save writes");
                        break;
                    }

                    var field = (DataTreeDictionary)value;
                    Claim(field[IdKey], new Owner(slot, key, false), $"{path} {key}");
                    slot.Fields.Add(key, field[DataKey]);
                    break;
            }
        }

        if (slot.Fields.TryGet(NameField, out var name) && name is DataTreeValue { Value: string text })
            slot.Name = Unescape(text);
        else
            Refuse($"slot {path} has no name, which a text slot needs");
        return slot;
    }

    private static string SlotName(DataTreeDictionary data) =>
        data.TryGet(NameField, out var field) && field is DataTreeDictionary { Children: var children } && children.TryGetValue(DataKey, out var name) && name is DataTreeValue { Value: string text }
            ? Unescape(text)
            : Unreadable;

    private ComponentEntry IndexComponent(DataTreeDictionary entry, string slotPath)
    {
        int typeIndex = Convert.ToInt32(((DataTreeValue)entry["Type"]).Value, CultureInfo.InvariantCulture);
        string encoded = typeIndex >= 0 && typeIndex < _types.Count ? _types[typeIndex] : Unreadable;
        var data = (DataTreeDictionary)entry[DataKey];
        var resolved = ResolveComponentType(encoded);
        var component = resolved is { } binding
            ? new ComponentEntry($"{slotPath} {binding.Text}") { Binding = binding.Binding, TypeText = binding.Text, Data = data }
            : new ComponentEntry($"{slotPath} component {encoded}") { Data = data };
        if (component.Binding is { } bound)
        {
            int saved = _typeVersions.GetValueOrDefault(encoded);
            if (saved != bound.Definition.Version)
                Refuse($"{component.Where} was saved at type version {saved} and the catalog's is {bound.Definition.Version}; the engine would upgrade it on load, which the text cannot say");
        }
        else
        {
            Refuse($"{component.Where} is not a component of the catalog");
        }

        foreach (var (key, value) in component.Data.Children)
        {
            if (key == IdKey)
                Claim(value, new Owner(component, null, false), component.Where);
            else if (key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                Claim(value, new Owner(component, key[..^IdOnlySuffix.Length], false), $"{component.Where} {key}");
            else if (value is DataTreeDictionary field)
            {
                Claim(field[IdKey], new Owner(component, key, false), $"{component.Where} {key}");
                if (!field.TryGet(DataKey, out var fieldData))
                    ClaimStructure(component, key, field);
                else if (fieldData is DataTreeList items && items.Children.All(item => item is DataTreeDictionary listItem && listItem.TryGet(IdKey, out _)))
                    for (int index = 0; index < items.Children.Count; index++)
                    {
                        var item = (DataTreeDictionary)items.Children[index];
                        if (IsStructure(item))
                        {
                            Claim(item[IdKey], new Owner(component, $"{key}[{index}]", false), $"{component.Where} {key}[{index}]");
                            ClaimStructure(component, $"{key}[{index}]", item);
                        }
                        else
                        {
                            Claim(item[IdKey], new Owner(component, key, true), $"{component.Where} {key} item");
                        }
                    }
            }
        }

        return component;
    }

    // A list item with more than an id and data is a structure.
    private static bool IsStructure(DataTreeDictionary item) => item.Children.Keys.Any(key => key is not (IdKey or DataKey));

    private void ClaimStructure(ComponentEntry component, string path, DataTreeDictionary structure)
    {
        foreach (var (key, value) in structure.Children)
        {
            if (key == IdKey)
                continue;
            if (key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                Claim(value, new Owner(component, $"{path}.{key[..^IdOnlySuffix.Length]}", false), $"{component.Where} {path}.{key}");
            else if (value is DataTreeDictionary member)
            {
                Claim(member[IdKey], new Owner(component, $"{path}.{key}", false), $"{component.Where} {path}.{key}");
                if (!member.TryGet(DataKey, out _))
                    ClaimStructure(component, $"{path}.{key}", member);
            }
        }
    }

    // TypeManager.EncodeType gives "[Assembly]Namespace.Type<argument,argument?>", "?" for nullable.
    private (BoundComponent Binding, string Text)? ResolveComponentType(string encoded)
    {
        if (!SplitGeneric(encoded, out string baseName, out var arguments))
            return null;
        if (!_componentsByEncoding.TryGetValue((baseName, arguments.Count), out var definition))
            return null;
        var argumentNames = new List<Resonite.Code.Syntax.TypeName>();
        foreach (string argument in arguments)
        {
            if (ResolveArgument(argument) is not { } name)
                return null;
            argumentNames.Add(name);
        }

        var binding = new BoundComponent(definition, argumentNames);
        return (binding, binding.DisplayName);
    }

    private Resonite.Code.Syntax.TypeName? ResolveArgument(string encoded)
    {
        bool nullable = encoded.EndsWith('?');
        string bare = nullable ? encoded[..^1] : encoded;
        string? name = _typesByEncoding.GetValueOrDefault(bare);
        IReadOnlyList<Resonite.Code.Syntax.TypeName> inner = [];
        if (name is null)
        {
            if (ResolveComponentType(bare) is not { } component)
                return null;
            name = Catalog.KeyBaseName(component.Binding.Definition.Name);
            inner = component.Binding.Arguments;
        }

        return new Resonite.Code.Syntax.TypeName(name, inner, nullable, default);
    }

    internal static bool SplitGeneric(string encoded, out string baseName, out List<string> arguments)
    {
        arguments = [];
        int open = encoded.IndexOf('<');
        if (open < 0)
        {
            baseName = encoded;
            return true;
        }

        // The arguments may sit inside the name, as in FieldDriveBase<float>+Proxy.
        int depth = 0, start = open + 1;
        for (int index = start; index < encoded.Length; index++)
        {
            char character = encoded[index];
            if (character == '<')
                depth++;
            else if (character == '>' && depth > 0)
                depth--;
            else if (character == ',' && depth == 0)
            {
                arguments.Add(encoded[start..index]);
                start = index + 1;
            }
            else if (character == '>')
            {
                arguments.Add(encoded[start..index]);
                baseName = encoded[..open] + encoded[(index + 1)..];
                return true;
            }
        }

        baseName = encoded;
        return false;
    }

    private void ReadValues(SlotEntry slot)
    {
        foreach (var (field, value) in slot.Fields.Children)
        {
            if (field == NameField)
                continue;
            string written = Value(value, SlotFieldTypes[field], $"slot {slot.Path} {field}");
            if (written != SlotFieldDefaults[field])
                slot.Lines.Add($"{field} = {written}");
        }

        foreach (var component in slot.Components)
            ReadMembers(component);
        foreach (var graph in slot.Graphs)
            ReadGraph(graph);
        foreach (var child in slot.Children)
            ReadValues(child);
    }

    private void ReadMembers(ComponentEntry component)
    {
        if (component.Binding is not { } binding)
            return;
        foreach (var (key, value) in component.Data.Children)
        {
            if (key == IdKey || key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                continue;
            string where = $"{component.Where}.{key}";
            if (binding.Member(key) is not { } member)
                Refuse($"{where} is not a member of the catalog's {component.TypeText}");
            else if (!RcodeText.IsIdentifier(key))
                Refuse($"{where} is named with a keyword of the language, which a member line cannot hold");
            else if (member.Kind == MemberKind.Struct && value is DataTreeDictionary structure)
                component.Members.Add((key, Structure(member, structure, where)));
            else if (value is not DataTreeDictionary field || !field.TryGet(DataKey, out var data))
                Refuse($"{where} is saved without its data");
            else
                component.Members.Add((key, MemberValue(member, data, where)));
        }
    }

    private void WriteSlot(StringBuilder text, SlotEntry slot, int depth)
    {
        string indent = new(' ', depth * 2);
        string head = $"{(depth == 0 ? "object" : "slot")} {RcodeText.Name(slot.Name)}{AliasText(slot)}";
        var lines = slot.Lines.Concat(slot.Components.Select(ComponentLine)).ToList();
        if (lines.Count == 0 && slot.Children.Count == 0 && slot.Graphs.Count == 0 && depth > 0)
        {
            text.Append(indent).Append(head).Append('\n');
            return;
        }

        text.Append(indent).Append(head).Append(" {\n");
        foreach (string line in lines)
            text.Append(indent).Append("  ").Append(line).Append('\n');
        foreach (var child in slot.Children)
            WriteSlot(text, child, depth + 1);
        foreach (var graph in slot.Graphs)
            WriteGraph(text, graph, depth + 1);
        text.Append(indent).Append("}\n");
    }

    private string ComponentLine(ComponentEntry component)
    {
        if (DynamicVariableLine(component) is { } shortForm)
            return shortForm + AliasText(component);
        return component.Members.Count == 0
            ? $"{component.TypeText}{AliasText(component)}"
            : $"{component.TypeText}{AliasText(component)} {{ {string.Join("; ", component.Members.Select(member => $"{member.Key} = {member.Text}"))} }}";
    }

    // Only a component holding just what "space Arm" or "var Arm/Weight: float = 1" sets gets that form.
    private string? DynamicVariableLine(ComponentEntry component)
    {
        if (component.Binding is not { } binding)
            return null;
        string kind = Catalog.KeyBaseName(binding.Definition.Name);
        var keys = component.Members.Select(member => member.Key).ToList();
        if (kind == SpaceComponent && binding.Arguments.Count == 0 && keys.SequenceEqual(["SpaceName"]))
        {
            string? name = StringMember(component, "SpaceName");
            return name is not null && name.Length > 0 && Resonite.Code.Checking.Checker.IsValidVariableName(name) && !name.Contains('/')
                ? $"space {PathText(name)}"
                : null;
        }

        if (kind is not (ValueVariableComponent or ReferenceVariableComponent) || binding.Arguments.Count != 1)
            return null;
        string valueMember = kind == ValueVariableComponent ? "Value" : "Reference";
        if (!(keys.SequenceEqual(["VariableName"]) || keys.SequenceEqual(["VariableName", valueMember])))
            return null;
        string typeText = Resonite.Code.Catalogs.TypeText.Format(binding.Arguments[0]);
        string? path = StringMember(component, "VariableName");
        // The checker allows one "var" line per path, so a later one stays a component.
        if (path is null || Resonite.Code.Checking.Checker.VariablePathProblem(path) is not null || !_declaredVariablePaths.Add(path))
            return null;
        return keys.Count == 1
            ? $"var {PathText(path)}: {typeText}"
            : $"var {PathText(path)}: {typeText} = {component.Members[1].Text}";
    }

    private static string? StringMember(ComponentEntry component, string member) =>
        component.Data.TryGet(member, out var field) && field is DataTreeDictionary { Children: var children } && children.TryGetValue(DataKey, out var data) && data is DataTreeValue { Value: string text }
            ? PlainString(text)
            : null;

    private static string PathText(string path) => path.All(Resonite.Code.Syntax.Lexer.IsPathCharacter) ? path : RcodeText.String(path);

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
        var vector = VectorName().Match(type);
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
