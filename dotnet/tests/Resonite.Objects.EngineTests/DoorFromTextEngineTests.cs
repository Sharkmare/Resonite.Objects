#if ENGINE
using System.Reflection;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.FrooxEngine.ProtoFlux.CoreNodes;
using FrooxEngine.ProtoFlux;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.FrooxEngine.Interaction;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.FrooxEngine.Variables;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Math;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Operators;
using Resonite.Code.Layout;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;
using IDrive = FrooxEngine.ProtoFlux.CoreNodes.IDrive;

namespace Resonite.Objects.EngineTests;

/// <summary>The sliding door saved from its text holds the graph the engine builds, and the graph runs once loaded.</summary>
[Collection(OfflineEngineCollection.Name)]
public class DoorFromTextEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 5;
    private const int TravelFrames = 60;
    private const float AtRest = 0.01f;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void The_door_saved_from_text_saves_as_the_door_the_engine_builds()
    {
        var engineBuilt = Loaded(DoorFixtures.Save(DoorFixtures.TextWithoutGraph()), root => DoorGraph.Build(root, DoorFixtures.Layout()), root => Saved(root));
        var written = Loaded(DoorFixtures.Save(), _ => { }, root => Saved(root));
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(engineBuilt, written));
    }

    [Fact]
    public void A_door_with_another_speed_is_a_different_graph()
    {
        var engineBuilt = Loaded(DoorFixtures.Save(DoorFixtures.TextWithoutGraph()), root => DoorGraph.Build(root, DoorFixtures.Layout()), root => Saved(root));
        var text = File.ReadAllText(DoorFixtures.Path).Replace("Speed = 6", "Speed = 7");
        var written = Loaded(DoorFixtures.Save(text), _ => { }, root => Saved(root));
        Assert.NotEmpty(RecordEquality.Differences(engineBuilt, written));
    }

    // Closed, the drive pulls the panel up to its closed place; a press flips IsOpen and the panel slides to its open place.
    [Fact]
    public void The_door_saved_from_text_opens_when_its_button_is_pressed()
    {
        var (closed, isOpen, open) = Loaded(DoorFixtures.Save(), _ => { }, Travel);
        Assert.True(closed.Distance < AtRest, $"the closed panel sits at {closed.Position}");
        Assert.True(isOpen, "the press did not write IsOpen");
        Assert.True(open.Distance < AtRest, $"the opened panel sits at {open.Position}");
    }

    // The control: the same object without its graph neither moves nor opens.
    [Fact]
    public void The_door_without_its_graph_stays_where_it_is()
    {
        var (closed, isOpen, open) = Loaded(DoorFixtures.Save(DoorFixtures.TextWithoutGraph()), _ => { }, Travel);
        Assert.False(closed.Distance < AtRest);
        Assert.False(isOpen);
        Assert.False(open.Distance < AtRest);
    }

    private ((float Distance, string Position) Closed, bool IsOpen, (float Distance, string Position) Open) Travel(object root)
    {
        _engine.Frames(TravelFrames);
        var closed = DoorGraph.PanelFrom(root, open: false);
        _engine.Modify(() => DoorGraph.Press(root));
        _engine.Frames(TravelFrames);
        return (closed, DoorGraph.IsOpen(root), DoorGraph.PanelFrom(root, open: true));
    }

    private T Loaded<T>(SaveOutcome outcome, Action<object> change, Func<object, T> observe)
    {
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        string package = Path.Combine(Path.GetTempPath(), $"door_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(outcome.Tree!, DoorFixtures.ObjectName, package);
        object? root = null;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Modify(() => change(root));
            _engine.Frames(SettleFrames);
            return observe(root);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => DoorGraph.Destroy(root));
            File.Delete(package);
        }
    }

    private AssetsTree Saved(object root)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"door_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Modify(() => DoorGraph.Save(root, saved));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

// Engine types kept out of the test class, which xUnit reflects over before the engine's resolvers run.
internal static class DoorGraph
{
    private const string VariablePath = "Door/IsOpen";

    // The node set GraphLowering gives the door, in its order; Build refuses a layout that has moved on from it.
    private static readonly string[] Types =
    [
        "ButtonEvents", "WriteDynamicValueVariable<bool>", "ValueObjectInput<string>", "NOT_Bool", "DynamicVariableValueInput<bool>",
        "ValueFieldDrive<float3>", "ValueSmoothLerp<float3>", "ValueConditional<float3>", "DynamicVariableValueInput<bool>",
        "ValueInput<float3>", "ValueInput<float3>", "ValueInput<float>",
    ];

    public static void Build(object rootObject, LayoutResult layout)
    {
        var root = (Slot)rootObject;
        var nodes = layout.Graph.Nodes;
        if (!nodes.Select(node => node.Type).SequenceEqual(Types))
            throw new InvalidOperationException($"the door now lowers to {string.Join(", ", nodes.Select(node => node.Type))}");
        Slot graph = root.FindChild("Logic").AddSlot(DoorFixtures.GraphName);
        int next = 0;
        T Node<T>() where T : ProtoFluxNode, new()
        {
            var node = nodes[next++];
            Slot slot = graph.AddSlot(node.Name ?? FluxGraph.Family(node.Type));
            var position = layout.Positions[node.Id];
            slot.LocalPosition = new float3((float)position.X, (float)position.Y, (float)position.Z);
            return slot.AttachComponent<T>();
        }

        var events = Node<ButtonEvents>();
        var write = Node<WriteDynamicValueVariable<bool>>();
        var path = Node<ValueObjectInput<string>>();
        var not = Node<NOT_Bool>();
        var writeRead = Node<DynamicVariableValueInput<bool>>();
        var drive = Node<ValueFieldDrive<float3>>();
        var lerp = Node<ValueSmoothLerp<float3>>();
        var conditional = Node<ValueConditional<float3>>();
        var driveRead = Node<DynamicVariableValueInput<bool>>();
        var open = Node<ValueInput<float3>>();
        var closed = Node<ValueInput<float3>>();
        var speed = Node<ValueInput<float>>();

        var button = events.Slot.AttachComponent<GlobalReference<IButton>>();
        button.Reference.Target = root.FindChild("Toggle Button").GetComponent<TouchButton>();
        events.Button.Target = button;
        events.TryConnectImpulse(events.Pressed, write.GetOperation(0), undoable: false);
        path.Value.Value = VariablePath;
        Connect(write, write.Path, path);
        Connect(write, write.Value, not);
        Connect(not, not.A, writeRead.Value);
        Name(writeRead);
        Connect(drive, drive.Value, lerp);
        ((IDrive)drive).TrySetRootTarget(root.FindChild("Panel").Position_Field);
        Connect(lerp, lerp.Input, conditional);
        Connect(lerp, lerp.Speed, speed);
        Connect(conditional, conditional.Condition, driveRead.Value);
        Name(driveRead);
        Connect(conditional, conditional.OnTrue, open);
        Connect(conditional, conditional.OnFalse, closed);
        open.Value.Value = OpenPlace;
        closed.Value.Value = ClosedPlace;
        speed.Value.Value = 6f;
    }

    private static void Name(DynamicVariableValueInput<bool> read)
    {
        var name = read.Slot.AttachComponent<GlobalValue<string>>();
        name.Value.Value = VariablePath;
        read.VariableName.Target = name;
    }

    private static void Connect(ProtoFluxNode node, ISyncRef input, INodeOutput output)
    {
        if (!node.TryConnectInput(input, output, allowExplicitCast: false, undoable: false))
            throw new InvalidOperationException($"{node.GetType().Name}.{input.Name} did not connect");
    }

    // TouchButton.RunPress is what a touch runs once it is accepted; OnTouch would need a safe touch source held by a user.
    public static void Press(object root)
    {
        var button = ((Slot)root).FindChild("Toggle Button").GetComponent<TouchButton>();
        var press = typeof(TouchButton).GetMethod("RunPress", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TouchButton has no RunPress");
        float3 point = button.Slot.GlobalPosition;
        press.Invoke(button, [new ButtonEventData(button, in point, float2.Zero, float2.Zero)]);
    }

    private static readonly float3 ClosedPlace = new(0f, 1f, 0f);
    private static readonly float3 OpenPlace = new(-1.05f, 1f, 0f);

    // How far the panel is from where the door's text puts it when closed or open.
    public static (float Distance, string Position) PanelFrom(object root, bool open)
    {
        float3 position = ((Slot)root).FindChild("Panel").LocalPosition;
        return (MathX.Distance(position, open ? OpenPlace : ClosedPlace), position.ToString());
    }

    public static bool IsOpen(object root) => ((Slot)root).GetComponent<DynamicValueVariable<bool>>().Value.Value;

    public static void Save(object root, string path) =>
        DataTreeConverter.Save(((Slot)root).SaveObject(DependencyHandling.BreakAll).Root, path, DataTreeConverter.Compression.Brotli);

    public static void Destroy(object root) => ((Slot)root).Destroy();
}
#endif
