using System.Globalization;
using System.Text;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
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

    private void ReadValues(SlotEntry slot)
    {
        foreach (var (field, value) in slot.Fields.Children)
        {
            if (field == NameField)
                continue;
            string written = Value(value, SlotProperties.Types[field], $"slot {slot.Path} {field}");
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

}
