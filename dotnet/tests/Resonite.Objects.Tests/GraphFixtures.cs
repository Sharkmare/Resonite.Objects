using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Layout;
using Resonite.Code.Syntax;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>A graph laid out by Resonite.Code with one wire, port and drive of each shape the writer saves.</summary>
public static class GraphFixtures
{
    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "graph-catalog.json");

    public static Catalog LoadedCatalog { get; } = Code.Catalogs.Catalog.Load(Catalog);

    public const string ObjectName = "Probe";
    public const string GraphName = "Graph";
    public const float Number = 2f;
    public const string ToggleOperation = "Toggle";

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
        Node("Update", "Update", 2, 1);
        Node("Self", "GetActiveUserSelf", 0, 1);
        Node("UserDrive", "ReferenceDrive<User>", 1, 0);
        Node("Toggle", "DataModelBooleanToggle", 3, 4);
        graph.Reads.Add(new DataWire("Colour", null, "Hsv", "C", InputKind.Value, "colorX"));
        graph.Reads.Add(new DataWire("Number", null, "Add", "A", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Hsv", "H", "Add", "B", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Add", null, "Drive", "Value", InputKind.Value, "float"));
        graph.Reads.Add(new DataWire("Condition", null, "Fire", "Condition", InputKind.Value, "bool"));
        graph.Reads.Add(new DataWire("Condition", null, "Branch", "Condition", InputKind.Value, "bool"));
        graph.Reads.Add(new DataWire("Source", null, "SlotDrive", "Target", InputKind.Object, "Slot"));
        graph.Reads.Add(new DataWire("Self", null, "UserDrive", "Target", InputKind.Object, "User"));
        graph.Impulses.Add(new ImpulseWire("Fire", "OnChanged", "Branch", ImpulseKind.Call, TargetIsSynchronous: true));
        graph.Impulses.Add(new ImpulseWire("Branch", "OnTrue", "Next", ImpulseKind.Continuation, TargetIsSynchronous: true));
        graph.Impulses.Add(new ImpulseWire("Update", "OnUpdate", "Toggle", ImpulseKind.Call, TargetIsSynchronous: true, TargetOperation: ToggleOperation));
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
        // as GraphLowering writes a runner: an empty UpdatingUser companion a drive fills, and SkipIfNull holding true
        "Update" => Members(("UpdatingUser", new GlobalNodeValue(null, "User")),
            ("SkipIfNull", new GlobalNodeValue(null, "bool", new LiteralExpression(LiteralKind.Boolean, true, Here)))),
        "UserDrive" => NodeContent.Empty with { DrivesCompanion = new CompanionTarget("Update", "UpdatingUser") },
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

    internal static NodeContent Members(params (string Name, NodeValue Value)[] members) =>
        new(members.ToDictionary(member => member.Name, member => member.Value));

    // A given layout carries the given graph, so a test can change the graph after laying out the original.
    public static SaveOutcome Save(FluxGraph? graph = null, Func<FluxNode, NodeContent>? content = null, LayoutResult? layout = null)
    {
        var withContent = WithContent(graph ?? Graph(), content ?? Content);
        var laidOut = layout is null ? Layout(withContent) : layout with { Graph = withContent };
        return ObjectSaver.Build(Text, LoadedCatalog, SaveTestSupport.Profile, ObjectName,
            model => new Dictionary<GraphDeclaration, LayoutResult> { [model.Root.Graphs.Single()] = laidOut });
    }

    private static FluxGraph WithContent(FluxGraph graph, Func<FluxNode, NodeContent> content)
    {
        var copy = new FluxGraph();
        copy.Nodes.AddRange(graph.Nodes.Select(node => node with { Content = content(node) }));
        copy.Reads.AddRange(graph.Reads);
        copy.Impulses.AddRange(graph.Impulses);
        copy.Driven.UnionWith(graph.Driven);
        return copy;
    }
}
