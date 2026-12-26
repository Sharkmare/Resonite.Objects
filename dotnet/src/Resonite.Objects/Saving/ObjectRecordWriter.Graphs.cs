using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Layout;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

/// <summary>Graphs as Slot.SaveObject saves one built in the world, held to it by GraphRecordEngineTests.</summary>
public sealed partial class ObjectRecordWriter
{
    private const string WholeOutput = "*";
    private const string GlobalReferenceType = "GlobalReference";
    private const string GlobalValueType = "GlobalValue";
    private const string HeldReference = "Reference";
    private const string HeldValue = "Value";

    // The catalog key of the proxy component each drive family keeps its target on.
    private static readonly IReadOnlyDictionary<string, string> DriveProxies = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ValueFieldDrive"] = "FieldDriveBase.Proxy",
        ["ObjectFieldDrive"] = "FieldDriveBase.Proxy",
        ["ReferenceDrive"] = "ReferenceDrive.Proxy",
    };

    private readonly Dictionary<(string Node, string Port), object> _companions = [];

    // One object per global port, so everything pointing at its companion shares the same ids.
    private object CompanionOf(string nodeId, string port)
    {
        if (!_companions.TryGetValue((nodeId, port), out var companion))
            _companions[(nodeId, port)] = companion = new object();
        return companion;
    }

    private DataTreeDictionary WriteGraph(GraphDeclaration declaration, LayoutResult layout)
    {
        var graph = layout.Graph;
        var nodes = new Dictionary<string, (FluxNode Node, CatalogNode Definition, object Owner)>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            var type = NodeTypeName(node.Type);
            var definition = _catalog.FindNode(type.Name, type.Arguments.Count)
                ?? throw new ObjectSaveException($"graph {declaration.Name}: node {node.Id} is a {node.Type}, which the catalog has no node for");
            if (!nodes.TryAdd(node.Id, (node, definition, node)))
                throw new ObjectSaveException($"graph {declaration.Name}: two nodes have the id {node.Id}");
        }

        var memberValues = new Dictionary<string, List<(string Member, DataTreeNode Value)>>(StringComparer.Ordinal);
        void Set(string nodeId, string member, DataTreeNode value)
        {
            if (!memberValues.TryGetValue(nodeId, out var values))
                memberValues[nodeId] = values = [];
            if (values.Any(written => written.Member == member))
                throw new ObjectSaveException($"graph {declaration.Name}: node {nodeId} has two values for {member}");
            values.Add((member, value));
        }

        foreach (var wire in graph.Reads)
        {
            var (_, targetDefinition, _) = Node(nodes, declaration, wire.Target);
            var (source, sourceDefinition, sourceOwner) = Node(nodes, declaration, wire.Source);
            if (wire.Shape == InputShape.ListElement)
                throw new ObjectSaveException($"graph {declaration.Name}: {wire.Target}.{wire.TargetPort} is a list port, which version 1 does not save");
            if (!targetDefinition.Inputs.ContainsKey(wire.TargetPort) && !targetDefinition.References.ContainsKey(wire.TargetPort))
                throw new ObjectSaveException($"graph {declaration.Name}: {targetDefinition.Name} has no input {wire.TargetPort}");
            string output = wire.SourceOutput ?? WholeOutput;
            if (wire.Shape == InputShape.Input && !sourceDefinition.Outputs.ContainsKey(output))
                throw new ObjectSaveException($"graph {declaration.Name}: {sourceDefinition.Name} has no output {output}");
            string sourceId = wire.Shape == InputShape.Reference || output == WholeOutput ? IdOf(sourceOwner) : MemberIdOf(source, output);
            Set(wire.Target, wire.TargetPort, new DataTreeValue(sourceId));
        }

        foreach (var wire in graph.Impulses)
        {
            var (_, sourceDefinition, _) = Node(nodes, declaration, wire.Source);
            var (_, targetDefinition, targetOwner) = Node(nodes, declaration, wire.Target);
            if (wire.ListElement)
                throw new ObjectSaveException($"graph {declaration.Name}: {wire.Source}.{wire.SourcePort} is a list port, which version 1 does not save");
            if (!sourceDefinition.ImpulseOutputs.Contains(wire.SourcePort))
                throw new ObjectSaveException($"graph {declaration.Name}: {sourceDefinition.Name} has no impulse output {wire.SourcePort}");
            if (!targetDefinition.Operations.Contains(wire.TargetOperation ?? WholeOutput))
                throw new ObjectSaveException(wire.TargetOperation is null
                    ? $"graph {declaration.Name}: {targetDefinition.Name} has the operations {string.Join(", ", targetDefinition.Operations)}, and the wire from {wire.Source}.{wire.SourcePort} does not say which it fires"
                    : $"graph {declaration.Name}: {targetDefinition.Name} has no operation {wire.TargetOperation}");
            Set(wire.Source, wire.SourcePort, new DataTreeValue(wire.TargetOperation is null ? IdOf(targetOwner) : MemberIdOf(targetOwner, wire.TargetOperation)));
        }

        var graphSlot = new DataTreeDictionary();
        graphSlot.Add("ID", new DataTreeValue(NewId()));
        graphSlot.Add("Components", Field(NewId(), new DataTreeList()));
        AddSlotFields(graphSlot, declaration.Name, DefaultPosition);
        graphSlot.Add("ParentReference", new DataTreeValue(NewId()));
        var children = new DataTreeList();
        foreach (var node in graph.Nodes)
        {
            var (_, definition, owner) = nodes[node.Id];
            if (!layout.Positions.TryGetValue(node.Id, out var position))
                throw new ObjectSaveException($"graph {declaration.Name}: the layout gives node {node.Id} no position");
            var content = node.Content ?? NodeContent.Empty;
            bool drives = DriveProxies.ContainsKey(definition.Name.Split('<')[0]);
            if (content.DriveTarget is not null && content.DrivesCompanion is not null)
                throw new ObjectSaveException($"graph {declaration.Name}: drive node {node.Id} is given both a field and a companion to drive");
            if ((content.DriveTarget is not null || content.DrivesCompanion is not null) != drives)
                throw new ObjectSaveException(drives
                    ? $"graph {declaration.Name}: drive node {node.Id} names no field to drive"
                    : $"graph {declaration.Name}: node {node.Id} is a {definition.Name}, which drives nothing, and is given a field to drive");

            var components = new DataTreeList();
            var nodeData = new DataTreeDictionary();
            nodeData.Add("ID", new DataTreeValue(IdOf(owner)));
            foreach (var (member, value) in memberValues.GetValueOrDefault(node.Id) ?? [])
                AddNodeMember(nodeData, owner, member, value);
            var companions = new List<DataTreeDictionary>();
            foreach (var (member, value) in content.Members)
                AddNodeMember(nodeData, owner, member, NodeMemberValue(declaration, node, member, value, companions));
            _componentData[owner] = nodeData;
            components.Add(ComponentEntry(NodeTypeIndex(node.Type, definition), nodeData));
            if (drives)
                components.Add(DriveProxy(node, definition, owner, DriveTargetId(declaration, nodes, content)));
            foreach (var companion in companions)
                components.Add(companion);

            var nodeSlot = new DataTreeDictionary();
            nodeSlot.Add("ID", new DataTreeValue(NewId()));
            nodeSlot.Add("Components", Field(NewId(), components));
            AddSlotFields(nodeSlot, node.Name ?? FluxGraph.Family(node.Type), [position.X, position.Y, position.Z]);
            nodeSlot.Add("ParentReference", new DataTreeValue(NewId()));
            nodeSlot.Add("Children", new DataTreeList());
            children.Add(nodeSlot);
        }

        graphSlot.Add("Children", children);
        return graphSlot;
    }

    private static readonly double[] DefaultPosition = [0, 0, 0];

    private static (FluxNode Node, CatalogNode Definition, object Owner) Node(
        Dictionary<string, (FluxNode Node, CatalogNode Definition, object Owner)> nodes, GraphDeclaration declaration, string id) =>
        nodes.TryGetValue(id, out var node) ? node : throw new ObjectSaveException($"graph {declaration.Name}: a wire names the node {id}, which the graph does not hold");

    private void AddNodeMember(DataTreeDictionary data, object owner, string member, DataTreeNode value)
    {
        if (data.TryGet(member, out _))
            throw new ObjectSaveException($"node member {member} is both wired and given a value");
        data.Add(member, Field(MemberIdOf(owner, member), value));
        _writtenMembers.Add((owner, member));
    }

    private DataTreeNode NodeMemberValue(GraphDeclaration declaration, FluxNode node, string member, NodeValue value, List<DataTreeDictionary> companions)
    {
        switch (value)
        {
            case LiteralNodeValue literal:
                return Named($"graph {declaration.Name}: {node.Id}.{member}", () => ValueEncoder.Encode(literal.Value, literal.Type, _catalog));
            case ElementNodeValue element:
                return ReferenceValue(element.Reference);
            case GlobalNodeValue global:
                if (!_catalog.FindNode(NodeTypeName(node.Type).Name, NodeTypeName(node.Type).Arguments.Count)!.Globals.Contains(member))
                    throw new ObjectSaveException($"graph {declaration.Name}: {node.Id}.{member} is given a companion, and it is not a global port");
                var companion = CompanionOf(node.Id, member);
                var (family, held) = global.HoldsValue ? (GlobalValueType, HeldValue) : (GlobalReferenceType, HeldReference);
                var definition = _catalog.FindComponent(family, 1)
                    ?? throw new ObjectSaveException($"graph {declaration.Name}: the catalog has no component {family}<T> for {node.Id}.{member}");
                DataTreeNode heldValue = global.HoldsValue ? Named($"graph {declaration.Name}: {node.Id}.{member}", () => ValueEncoder.Encode(global.Value!, global.Type, _catalog))
                    : global.Reference is null ? DataTreeValue.Null : ReferenceValue(global.Reference);
                var data = new DataTreeDictionary();
                data.Add("ID", new DataTreeValue(IdOf(companion)));
                data.Add(held, Field(MemberIdOf(companion, held), heldValue));
                companions.Add(ComponentEntry(TypeIndex(new BoundComponent(definition, [NodeTypeName(global.Type)])), data));
                return new DataTreeValue(IdOf(companion));
            default:
                throw new ObjectSaveException($"graph {declaration.Name}: node {node.Id} has a value of a kind version 1 does not save");
        }
    }

    // A drive targets a field of the object or the member another node's global port companion holds.
    private DataTreeValue DriveTargetId(GraphDeclaration declaration, Dictionary<string, (FluxNode Node, CatalogNode Definition, object Owner)> nodes, NodeContent content)
    {
        if (content.DriveTarget is { } target)
            return ReferenceValue(target);
        var (nodeId, port) = content.DrivesCompanion!;
        var (driven, _, _) = Node(nodes, declaration, nodeId);
        if (driven.Content?.Members.GetValueOrDefault(port) is not GlobalNodeValue global)
            throw new ObjectSaveException($"graph {declaration.Name}: a drive names the companion of {nodeId}.{port}, which is not a global port with a companion");
        return new DataTreeValue(MemberIdOf(CompanionOf(nodeId, port), global.HoldsValue ? HeldValue : HeldReference));
    }

    // ProtoFluxEngineProxy.Path stays at its empty default, since a node here sits in no nested group.
    private DataTreeDictionary DriveProxy(FluxNode node, CatalogNode definition, object owner, DataTreeValue target)
    {
        var type = NodeTypeName(node.Type);
        string proxyName = DriveProxies[definition.Name.Split('<')[0]];
        var proxy = _catalog.FindComponent(proxyName, type.Arguments.Count)
            ?? throw new ObjectSaveException($"the catalog has no component {proxyName}<T> for the drive node {node.Id}");
        var data = new DataTreeDictionary();
        data.Add("ID", new DataTreeValue(NewId()));
        data.Add("Node", Field(NewId(), new DataTreeValue(IdOf(owner))));
        data.Add("Drive", Field(NewId(), target));
        return ComponentEntry(TypeIndex(new BoundComponent(proxy, type.Arguments)), data);
    }

    private int NodeTypeIndex(string shortType, CatalogNode definition)
    {
        var type = NodeTypeName(shortType);
        return TypeIndex(WithArguments(definition.Encoded, type.Arguments), 0);
    }

    private static DataTreeDictionary ComponentEntry(int typeIndex, DataTreeDictionary data)
    {
        var entry = new DataTreeDictionary();
        entry.Add("Type", new DataTreeValue(typeIndex));
        entry.Add("Data", data);
        return entry;
    }

    // The short type FluxGraph carries, ValueInput<colorX> or ValueAdd<float>, as a type name.
    internal static TypeName NodeTypeName(string text)
    {
        int position = 0;
        var type = ParseType(text, ref position);
        if (position != text.Length)
            throw new ObjectSaveException($"the node type {text} does not read as a type name");
        return type;
    }

    private static TypeName ParseType(string text, ref int position)
    {
        int start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '_' or '.'))
            position++;
        if (position == start)
            throw new ObjectSaveException($"the node type {text} does not read as a type name");
        string name = text[start..position];
        var arguments = new List<TypeName>();
        if (position < text.Length && text[position] == '<')
        {
            do
            {
                position++;
                while (position < text.Length && text[position] == ' ')
                    position++;
                arguments.Add(ParseType(text, ref position));
            }
            while (position < text.Length && text[position] == ',');
            if (position >= text.Length || text[position] != '>')
                throw new ObjectSaveException($"the node type {text} does not read as a type name");
            position++;
        }

        bool nullable = position < text.Length && text[position] == '?';
        if (nullable)
            position++;
        return new TypeName(name, arguments, nullable, new SourcePosition(1, 1));
    }
}
