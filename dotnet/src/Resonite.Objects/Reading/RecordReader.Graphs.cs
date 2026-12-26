using System.Globalization;
using System.Text.Json.Nodes;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Link;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Reading;

public sealed partial class RecordReader
{
    private const string GlobalReferenceFamily = "GlobalReference";
    private const string GlobalValueFamily = "GlobalValue";
    private const string DriveMember = "Drive";
    private const string LiteralKey = "text";
    private const string ValueKey = "value";
    internal static readonly string[] ProxyFamilies = ["FieldDriveBase.Proxy", "ReferenceDrive.Proxy"];

    private readonly Dictionary<(string Encoded, int Arguments), CatalogNode> _nodesByEncoding = [];

    private sealed record NodeEntry(string Key, string SlotName, string Type, CatalogNode Definition, IReadOnlyList<string> Arguments, DataTreeDictionary Data,
        IReadOnlyList<(string Encoded, DataTreeDictionary Data)> Others);

    private sealed record GraphEntry(string Where, string Name, List<NodeEntry> Nodes)
    {
        public IReadOnlyList<string> Lines { get; set; } = [];
    }

    private void IndexNodeDefinitions()
    {
        foreach (var node in _catalog.Nodes.Values)
            _nodesByEncoding.TryAdd((node.Encoded, node.TypeParameters.Count), node);
    }

    private static List<(string Encoded, DataTreeDictionary Data)> ComponentsOf(DataTreeDictionary slot, List<string> types) =>
        slot.TryGet(ComponentsField, out var bag) && bag is DataTreeDictionary components && components.TryGet(DataKey, out var list) && list is DataTreeList entries
            ? [.. entries.Children.OfType<DataTreeDictionary>().Select(entry =>
            {
                int index = Convert.ToInt32(((DataTreeValue)entry["Type"]).Value, CultureInfo.InvariantCulture);
                return (index >= 0 && index < types.Count ? types[index] : Unreadable, (DataTreeDictionary)entry[DataKey]);
            })]
            : [];

    private static IEnumerable<DataTreeDictionary> ChildSlots(DataTreeDictionary slot) =>
        slot.TryGet("Children", out var children) && children is DataTreeList list ? list.Children.OfType<DataTreeDictionary>() : [];

    private (CatalogNode Definition, List<string> Arguments, string Type)? ResolveNodeType(string encoded)
    {
        if (!SplitGeneric(encoded, out string baseName, out var arguments) || !_nodesByEncoding.TryGetValue((baseName, arguments.Count), out var definition))
            return null;
        var names = new List<string>();
        foreach (string argument in arguments)
        {
            if (ResolveArgument(argument) is not { } name)
                return null;
            names.Add(Resonite.Code.Catalogs.TypeText.Format(name));
        }

        string family = Catalog.KeyBaseName(definition.Name);
        return (definition, names, names.Count == 0 ? family : $"{family}<{string.Join(",", names)}>");
    }

    // A slot with no component of its own whose children each hold a node is a graph.
    private GraphEntry? IndexGraph(DataTreeDictionary slot, string path)
    {
        var nodeSlots = ChildSlots(slot).ToList();
        if (nodeSlots.Count == 0 || ComponentsOf(slot, _types).Count > 0)
            return null;
        var nodes = new List<NodeEntry>();
        foreach (var nodeSlot in nodeSlots)
        {
            var components = ComponentsOf(nodeSlot, _types);
            int main = components.FindIndex(component => ResolveNodeType(component.Encoded) is not null);
            if (main < 0 || ChildSlots(nodeSlot).Any())
                return null;
            var (definition, arguments, type) = ResolveNodeType(components[main].Encoded)!.Value;
            var data = components[main].Data;
            if (data[IdKey] is not DataTreeValue { Value: string key })
                return null;
            nodes.Add(new NodeEntry(key, SlotName(nodeSlot), type, definition, arguments, data, [.. components.Where((_, index) => index != main)]));
        }

        return new GraphEntry(path, SlotName(slot), nodes);
    }

    private static DataTreeNode? MemberData(DataTreeDictionary component, string member) =>
        component.TryGet(member, out var field) && field is DataTreeDictionary holder && holder.TryGet(DataKey, out var data) ? data : null;

    private static string? HeldId(DataTreeNode? data) => data is DataTreeValue { Value: string id } ? id : null;

    private void ReadGraph(GraphEntry graph)
    {
        var wholeNodes = graph.Nodes.ToDictionary(node => node.Key, StringComparer.Ordinal);
        var members = new Dictionary<string, (string Node, string Member)>(StringComparer.Ordinal);
        var companionMembers = new Dictionary<string, (string Node, string Port)>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            foreach (var (key, value) in node.Data.Children)
            {
                if (key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && HeldId(value) is { } outputId)
                    members[outputId] = (node.Key, key[..^IdOnlySuffix.Length]);
                else if (value is DataTreeDictionary field && field.TryGet(IdKey, out var memberId) && HeldId(memberId) is { } id)
                    members[id] = (node.Key, key);
            }

        (string Node, string? Member)? Resolve(string id) =>
            wholeNodes.ContainsKey(id) ? (id, null) : members.TryGetValue(id, out var member) ? (member.Node, member.Member) : null;

        var shape = new GraphShape();
        var graphNodes = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
        var values = graph.Nodes.ToDictionary(node => node.Key, _ => new Dictionary<string, ShapeValue>(StringComparer.Ordinal), StringComparer.Ordinal);
        var drives = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            string where = $"graph {graph.Where} {node.Type}";
            graphNodes[node.Key] = new GraphNode(node.Definition, node.SlotName, node.Arguments);
            var companions = node.Others.Where(other => other.Data[IdKey] is DataTreeValue { Value: string })
                .ToDictionary(other => (string)((DataTreeValue)other.Data[IdKey]).Value!, StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);

            foreach (var port in node.Definition.Inputs.Keys.Concat(node.Definition.References.Keys))
            {
                if (HeldId(MemberData(node.Data, port)) is not { } target)
                    continue;
                if (node.Definition.References.ContainsKey(port) && node.Definition.Globals.Contains(port))
                {
                    if (!companions.TryGetValue(target, out var companion))
                    {
                        Refuse($"{where}.{port} holds no companion of its own slot");
                        continue;
                    }

                    used.Add(target);
                    values[node.Key][port] = Companion(companion.Encoded, companion.Data, node, port, $"{where}.{port}", companionMembers);
                }
                else if (Resolve(target) is { } source)
                {
                    shape.Reads.Add(new ShapeRead(source.Node, source.Member, node.Key, port));
                }
                else
                {
                    Refuse($"{where}.{port} reads {target}, which is no node of the graph");
                }
            }

            foreach (var port in node.Definition.ImpulseOutputs)
            {
                if (HeldId(MemberData(node.Data, port)) is not { } target)
                    continue;
                if (Resolve(target) is { } fired)
                    shape.Impulses.Add(new ShapeImpulse(node.Key, port, fired.Node, fired.Member));
                else
                    Refuse($"{where}.{port} fires {target}, which is no node of the graph");
            }

            foreach (var (name, member) in node.Definition.Members.Where(pair => !pair.Key.StartsWith('_')))
            {
                if (MemberData(node.Data, name) is not { } data)
                    continue;
                if (member.Kind is MemberKind.Reference or MemberKind.Drive)
                {
                    if (data is not DataTreeValue { IsNull: true })
                        values[node.Key][name] = new ShapeElement(Reference(data, $"{where}.{name}"));
                    continue;
                }

                string type = Resonite.Code.Catalogs.TypeText.Substitute(member.Type ?? "", node.Definition.TypeParameters, node.Arguments);
                values[node.Key][name] = new ShapeLiteral(Literal(data, type, $"{where}.{name}"));
            }

            foreach (var (id, other) in companions.Where(pair => !used.Contains(pair.Key)))
            {
                if (ComponentFamilyOf(other.Encoded) is { } family && ProxyFamilies.Contains(family) && MemberData(other.Data, DriveMember) is { } driven)
                    drives[node.Key] = HeldId(driven) ?? Unreadable;
                else
                    Refuse($"{where} has a further component {other.Encoded} on its slot, which the text cannot hold");
            }
        }

        foreach (var node in graph.Nodes)
        {
            string? driveTarget = null;
            (string Node, string Port)? drivesCompanion = null;
            if (drives.TryGetValue(node.Key, out var target))
            {
                if (companionMembers.TryGetValue(target, out var companion))
                    drivesCompanion = companion;
                else
                    driveTarget = Reference(new DataTreeValue(target), $"graph {graph.Where} {node.Type} drive")[1..];
            }

            shape.Nodes.Add(new ShapeNode(node.Key, node.Type, values[node.Key], driveTarget is null ? null : "@" + driveTarget, drivesCompanion));
        }

        if (_reasons.Count == 0)
            graph.Lines = GraphText.Write(shape, graphNodes, field => field[LiteralKey]?.GetValue<string>());
    }

    private string? ComponentFamilyOf(string encoded) => ResolveComponentType(encoded) is { } binding ? Catalog.KeyBaseName(binding.Binding.Definition.Name) : null;

    private JsonObject Literal(DataTreeNode data, string type, string where)
    {
        var field = new JsonObject { [LiteralKey] = Value(data, type, where) };
        if (data is DataTreeValue { Value: string text })
            field[ValueKey] = Unescape(text);
        else if (data is DataTreeValue { Value: bool flag })
            field[ValueKey] = flag;
        return field;
    }

    private ShapeValue Companion(string encoded, DataTreeDictionary data, NodeEntry node, string port, string where, Dictionary<string, (string Node, string Port)> companionMembers)
    {
        string? family = ComponentFamilyOf(encoded);
        bool holdsValue = family == GlobalValueFamily;
        if (!holdsValue && family != GlobalReferenceFamily)
        {
            Refuse($"{where} holds a {encoded}, which the text cannot hold");
            return new ShapeGlobal(null, null);
        }

        string held = holdsValue ? "Value" : "Reference";
        if (data.TryGet(held, out var field) && field is DataTreeDictionary holder && holder.TryGet(IdKey, out var id) && HeldId(id) is { } memberId)
            companionMembers[memberId] = (node.Key, port);
        if (MemberData(data, held) is not { } value || value is DataTreeValue { IsNull: true })
            return new ShapeGlobal(null, null);
        if (!holdsValue)
            return new ShapeGlobal(Reference(value, where), null);
        var binding = ResolveComponentType(encoded)!.Value.Binding;
        return new ShapeGlobal(null, Literal(value, Resonite.Code.Catalogs.TypeText.Format(binding.Arguments[0]), where));
    }

    private static void WriteGraph(System.Text.StringBuilder text, GraphEntry graph, int depth)
    {
        string indent = new(' ', depth * 2);
        text.Append(indent).Append("graph ").Append(RcodeText.Name(graph.Name)).Append(" {\n");
        foreach (string line in graph.Lines)
            text.Append(indent).Append("  ").Append(line).Append('\n');
        text.Append(indent).Append("}\n");
    }
}
