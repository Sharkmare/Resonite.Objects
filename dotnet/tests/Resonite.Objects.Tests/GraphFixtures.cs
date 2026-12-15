using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Layout;
using Resonite.Code.Syntax;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

// A graph laid out by Resonite.Code and written by Objects, standing in for the node set Code will lower from a graph
// block. GraphRecordEngineTests builds the same graph in the engine with the engine's own calls. It holds one wire of each
// shape: a node read whole, a named output of a node with several, impulses into a node's operation, an unbound
// runner, a value drive, a global port and a reference drive.
public static class GraphFixtures
{
    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "graph-catalog.json");

    public static Catalog LoadedCatalog { get; } = Code.Catalogs.Catalog.Load(Catalog);

    public const string ObjectName = "Probe";
    public const string GraphName = "Graph";
    public const float Number = 2f;

    public const string Text = """
        object Probe as probe {
          ValueField<float> as target
          ReferenceField<Slot> as slotTarget
          graph Graph {
          }
        }
        """;

    private static readonly SourcePosition Here = new(1, 1);

    public static FluxGraph Graph()
    {
        var graph = new FluxGraph();
        void Node(string id, string type, int left, int right) => graph.Nodes.Add(new FluxNode(id, type, NodePanel.Size(left, right), id));
        Node("Number", "ValueInput<float>", 0, 1);
        Node("Colour", "ValueInput<colorX>", 0, 1);
        Node("Hsv", "ColorXToHSV", 1, 3);
        Node("Add", "ValueAdd<float>", 2, 1);
        Node("Drive", "ValueFieldDrive<float>", 1, 0);
        Node("Condition", "ValueInput<bool>", 0, 1);
        Node("Fire", "FireOnTrue", 2, 1);
        Node("Branch", "If", 2, 2);
        Node("Next", "If", 2, 2);
        Node("Source", "ElementSource<Slot>", 0, 1);
        Node("SlotDrive", "ReferenceDrive<Slot>", 1, 0);
        graph.Reads.Add(new DataWire("Colour", null, "Hsv", "C", InputKind.Value, "colorX"));
        graph.Reads.Add(new DataWire("Number", null, "Add", "A", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Hsv", "H", "Add", "B", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Add", null, "Drive", "Value", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Condition", null, "Fire", "Condition", InputKind.Value, "bool"));
        graph.Reads.Add(new DataWire("Condition", null, "Branch", "Condition", InputKind.Value, "bool"));
        graph.Reads.Add(new DataWire("Source", null, "SlotDrive", "Target", InputKind.Object, "Slot"));
        graph.Impulses.Add(new ImpulseWire("Fire", "OnChanged", "Branch", ImpulseKind.Call, TargetIsSynchronous: true));
        graph.Impulses.Add(new ImpulseWire("Branch", "OnTrue", "Next", ImpulseKind.Continuation, TargetIsSynchronous: true));
        return graph;
    }

    // Shared inputs and no relays keep the node set as it is, so the engine-built twin holds the same nodes.
    public static LayoutResult Layout(FluxGraph graph) => GraphLayout.LayOut(graph, new LayoutOptions { Inputs = InputSources.Shared, Relays = false });

    public static NodeContent Content(FluxNode node) => node.Id switch
    {
        "Number" => Members(("Value", new LiteralNodeValue(new LiteralExpression(LiteralKind.Number, (double)Number, Here), "float"))),
        "Colour" => Members(("Value", new LiteralNodeValue(Green, "colorX"))),
        "Drive" => NodeContent.Empty with { DriveTarget = Reference("target", "Value") },
        "Source" => Members(("Source", new GlobalNodeValue(Reference("probe"), "Slot"))),
        "SlotDrive" => NodeContent.Empty with { DriveTarget = Reference("slotTarget", "Reference") },
        _ => NodeContent.Empty,
    };

    // Pure green: hue a third of the way round, so the drive writes Number + 1/3.
    private static CallExpression Green { get; } = new(new TypeName("colorX", [], false, Here),
    [
        new Argument(null, new LiteralExpression(LiteralKind.Integer, 0m, Here), Here),
        new Argument(null, new LiteralExpression(LiteralKind.Integer, 1m, Here), Here),
        new Argument(null, new LiteralExpression(LiteralKind.Integer, 0m, Here), Here),
        new Argument(null, new LiteralExpression(LiteralKind.Integer, 1m, Here), Here),
        new Argument(null, new NameExpression("Linear", Here), Here),
    ], Here);

    public static ReferenceExpression Reference(string id, params string[] members) => new(id, members, Here);

    private static NodeContent Members(params (string Name, NodeValue Value)[] members) =>
        new(members.ToDictionary(member => member.Name, member => member.Value));

    // The record of the probe object with the graph written from Graph(), or the graph given.
    public static SaveOutcome Save(FluxGraph? graph = null, Func<FluxNode, NodeContent>? content = null, LayoutResult? layout = null)
    {
        graph ??= Graph();
        // A given layout carries the given graph, so a test can change the graph after laying out the original.
        var laidOut = new LaidOutGraph(layout is null ? Layout(graph) : layout with { Graph = graph }, content ?? Content);
        return ObjectSaver.Build(Text, LoadedCatalog, SaveTestSupport.Profile, ObjectName,
            model => new Dictionary<GraphDeclaration, LaidOutGraph> { [model.Root.Graphs.Single()] = laidOut });
    }
}
