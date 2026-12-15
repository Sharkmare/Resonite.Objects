using Resonite.Assets.DataTrees;
using Resonite.Code.Layout;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

public class GraphRecordWriterTests
{
    private static DataTreeDictionary Record()
    {
        var outcome = GraphFixtures.Save();
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        return outcome.Tree!;
    }

    private static DataTreeDictionary Dictionary(DataTreeNode node, string key) => (DataTreeDictionary)node.Dict()[key];

    private static string? Text(DataTreeNode node) => ((DataTreeValue)node).Value as string;

    private static IReadOnlyList<DataTreeDictionary> Children(DataTreeDictionary slot) =>
        slot["Children"].List().Children.Cast<DataTreeDictionary>().ToList();

    private static string SlotName(DataTreeDictionary slot) => Text(Dictionary(slot, "Name")["Data"])!;

    private static DataTreeDictionary NodeSlot(DataTreeDictionary record, string name) =>
        Children(Children((DataTreeDictionary)record["Object"]).Single(slot => SlotName(slot) == GraphFixtures.GraphName)).Single(slot => SlotName(slot) == name);

    private static IReadOnlyList<(string Type, DataTreeDictionary Data)> Components(DataTreeDictionary record, DataTreeDictionary slot)
    {
        var types = record["Types"].List().Children.Select(type => Text(type)!).ToList();
        return Dictionary(slot, "Components")["Data"].List().Children
            .Select(entry => (types[Convert.ToInt32(((DataTreeValue)entry.Dict()["Type"]).Value)], (DataTreeDictionary)entry.Dict()["Data"])).ToList();
    }

    private static DataTreeDictionary Node(DataTreeDictionary record, string name) => Components(record, NodeSlot(record, name))[0].Data;

    private static string Id(DataTreeDictionary data) => Text(data["ID"])!;

    private static string? Member(DataTreeDictionary data, string member) => Text(Dictionary(data, member)["Data"]);

    private static string MemberId(DataTreeDictionary data, string member) =>
        data.TryGet(member, out var field) ? Text(field.Dict()["ID"])! : Text(data[member + "-ID"])!;

    [Fact]
    public void Every_node_is_a_component_on_its_own_slot_under_the_graph_slot()
    {
        var record = Record();
        var names = Children(Children((DataTreeDictionary)record["Object"]).Single(slot => SlotName(slot) == GraphFixtures.GraphName)).Select(SlotName);
        Assert.Equal(GraphFixtures.Graph().Nodes.Select(node => node.Id), names);
        Assert.Equal("[ProtoFluxBindings]FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Operators.ValueAdd<float>", Components(record, NodeSlot(record, "Add"))[0].Type);
    }

    [Fact]
    public void A_node_read_whole_is_its_component_and_a_named_output_its_member()
    {
        var record = Record();
        Assert.Equal(Id(Node(record, "Number")), Member(Node(record, "Add"), "A"));
        Assert.Equal(MemberId(Node(record, "Hsv"), "H"), Member(Node(record, "Add"), "B"));
        Assert.NotEqual(Id(Node(record, "Hsv")), Member(Node(record, "Add"), "B"));
    }

    [Fact]
    public void An_impulse_points_at_the_node_it_fires()
    {
        var record = Record();
        Assert.Equal(Id(Node(record, "Branch")), Member(Node(record, "Fire"), "OnChanged"));
        Assert.Equal(Id(Node(record, "Next")), Member(Node(record, "Branch"), "OnTrue"));
    }

    [Fact]
    public void A_constant_is_the_value_of_its_input_node()
    {
        var value = ((DataTreeValue)Dictionary(Node(Record(), "Number"), "Value")["Data"]).Value;
        Assert.Equal((double)GraphFixtures.Number, Convert.ToDouble(value));
    }

    [Fact]
    public void A_drive_keeps_its_target_on_a_proxy_beside_the_node()
    {
        var record = Record();
        var components = Components(record, NodeSlot(record, "Drive"));
        Assert.Equal("[FrooxEngine]FrooxEngine.ProtoFlux.CoreNodes.FieldDriveBase<float>+Proxy", components[1].Type);
        Assert.Equal(Id(components[0].Data), Member(components[1].Data, "Node"));
        var target = Components(record, (DataTreeDictionary)record["Object"]).Single(component => component.Type.Contains("ValueField", StringComparison.Ordinal)).Data;
        Assert.Equal(MemberId(target, "Value"), Member(components[1].Data, "Drive"));
        Assert.Equal("[FrooxEngine]FrooxEngine.ProtoFlux.CoreNodes.ReferenceDrive<[FrooxEngine]FrooxEngine.Slot>+Proxy", Components(record, NodeSlot(record, "SlotDrive"))[1].Type);
    }

    [Fact]
    public void A_global_port_points_at_a_global_reference_beside_the_node()
    {
        var record = Record();
        var components = Components(record, NodeSlot(record, "Source"));
        Assert.Equal("[FrooxEngine]FrooxEngine.ProtoFlux.GlobalReference<[FrooxEngine]FrooxEngine.Slot>", components[1].Type);
        Assert.Equal(Id(components[1].Data), Member(components[0].Data, "Source"));
        Assert.Equal(Id((DataTreeDictionary)record["Object"]), Member(components[1].Data, "Reference"));
    }

    [Fact]
    public void Every_node_stands_where_the_layout_put_it()
    {
        var graph = GraphFixtures.Graph();
        var layout = GraphFixtures.Layout(graph);
        var record = GraphFixtures.Save(graph, layout: layout).Tree!;
        foreach (var node in graph.Nodes)
        {
            var position = Dictionary(NodeSlot(record, node.Id), "Position")["Data"].List().Children.Select(value => Convert.ToDouble(((DataTreeValue)value).Value)).ToArray();
            var expected = layout.Positions[node.Id];
            Assert.Equal(new[] { (double)(float)expected.X, (double)(float)expected.Y, (double)(float)expected.Z }, position);
        }
    }

    [Fact]
    public void A_graph_with_no_node_set_is_refused()
    {
        var refusal = Assert.Throws<ObjectSaveException>(() => ObjectSaver.Build(GraphFixtures.Text, GraphFixtures.LoadedCatalog, SaveTestSupport.Profile,
            lowerGraphs: _ => new Dictionary<Code.Syntax.GraphDeclaration, LayoutResult>()));
        Assert.Contains("was not lowered to nodes", refusal.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> Refusals() => new()
    {
        { "unknown node", "the catalog has no node for" },
        { "unknown input", "has no input Missing" },
        { "unknown output", "has no output Missing" },
        { "unknown impulse", "has no impulse output Missing" },
        { "list port", "is a list port" },
        { "drive without target", "names no field to drive" },
        { "target on a plain node", "drives nothing" },
        { "wire to no node", "which the graph does not hold" },
        { "unknown operation", "has no operation Missing" },
        { "operation left unsaid", "does not say which it fires" },
        { "companion of no global port", "is not a global port with a companion" },
        { "field and companion", "both a field and a companion" },
        { "companion on a plain port", "is not a global port" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_node_set_the_record_cannot_hold_is_refused(string change, string reason)
    {
        var graph = GraphFixtures.Graph();
        Func<FluxNode, NodeContent> content = GraphFixtures.Content;
        switch (change)
        {
            case "unknown node": graph.Nodes[0] = graph.Nodes[0] with { Type = "NoSuchNode<float>" }; break;
            case "unknown input": graph.Reads[0] = graph.Reads[0] with { TargetPort = "Missing" }; break;
            case "unknown output": graph.Reads[2] = graph.Reads[2] with { SourceOutput = "Missing" }; break;
            case "unknown impulse": graph.Impulses[0] = graph.Impulses[0] with { SourcePort = "Missing" }; break;
            case "list port": graph.Reads[0] = graph.Reads[0] with { Shape = InputShape.ListElement }; break;
            case "drive without target": content = node => node.Id == "Drive" ? NodeContent.Empty : GraphFixtures.Content(node); break;
            case "target on a plain node": content = node => node.Id == "Add" ? NodeContent.Empty with { DriveTarget = GraphFixtures.Reference("target", "Value") } : GraphFixtures.Content(node); break;
            case "wire to no node": graph.Reads[0] = graph.Reads[0] with { Source = "Nowhere" }; break;
            case "unknown operation": graph.Impulses[2] = graph.Impulses[2] with { TargetOperation = "Missing" }; break;
            case "operation left unsaid": graph.Impulses[2] = graph.Impulses[2] with { TargetOperation = null }; break;
            case "companion of no global port": content = node => node.Id == "UserDrive" ? NodeContent.Empty with { DrivesCompanion = new CompanionTarget("Toggle", "UpdatingUser") } : GraphFixtures.Content(node); break;
            case "companion on a plain port": content = node => node.Id == "Number" ? GraphFixtures.Members(("Value", new GlobalNodeValue(null, "float"))) : GraphFixtures.Content(node); break;
            case "field and companion": content = node => node.Id == "UserDrive" ? GraphFixtures.Content(node) with { DriveTarget = GraphFixtures.Reference("slotTarget", "Reference") } : GraphFixtures.Content(node); break;
        }

        var refusal = Assert.Throws<ObjectSaveException>(() => GraphFixtures.Save(graph, content, GraphFixtures.Layout(GraphFixtures.Graph())));
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_node_the_layout_did_not_place_is_refused()
    {
        var graph = GraphFixtures.Graph();
        var layout = GraphFixtures.Layout(graph);
        var positions = layout.Positions.Where(position => position.Key != "Next").ToDictionary();
        var refusal = Assert.Throws<ObjectSaveException>(() => GraphFixtures.Save(graph, layout: layout with { Positions = positions }));
        Assert.Contains("gives node Next no position", refusal.Message, StringComparison.Ordinal);
    }
}

internal static class DataTreeCasts
{
    public static DataTreeDictionary Dict(this DataTreeNode node) => (DataTreeDictionary)node;

    public static DataTreeList List(this DataTreeNode node) => (DataTreeList)node;
}
