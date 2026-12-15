#if ENGINE
using Elements.Core;
using FrooxEngine;
using FrooxEngine.FrooxEngine.ProtoFlux.CoreNodes;
using FrooxEngine.ProtoFlux;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Actions;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Color;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.FrooxEngine.Slots;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.FrooxEngine.Variables;
using FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.Operators;
using Resonite.Code.Layout;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;
using IDrive = FrooxEngine.ProtoFlux.CoreNodes.IDrive;

namespace Resonite.Objects.EngineTests;

/// <summary>The written GraphFixtures graph saves, once loaded, as the engine saves it built with the ProtoFlux tool's calls.</summary>
// PROTOFLUX_PROBE_OUT names a file to keep the engine-built save in as JSON.
[Collection(OfflineEngineCollection.Name)]
public class GraphRecordEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 5;
    private const float GreenHue = 1f / 3f;
    private const float HueTolerance = 1e-5f;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void A_written_graph_saves_as_the_graph_the_engine_builds()
    {
        var engineBuilt = EngineBuiltSave();
        if (Environment.GetEnvironmentVariable("PROTOFLUX_PROBE_OUT") is { } dumpPath)
            File.WriteAllText(dumpPath, Resonite.Assets.DataTrees.DataTreeJson.ToJson(engineBuilt));
        var written = WrittenSave(out _);
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(engineBuilt, written));
    }

    // A graph the engine never ran leaves both fields at their defaults.
    [Fact]
    public void A_written_graph_runs()
    {
        WrittenSave(out var driven);
        Assert.Equal(GraphFixtures.Number + GreenHue, driven.Value, HueTolerance);
        Assert.True(driven.ReferenceIsRoot, "the reference drive did not put the object's slot into the reference field");
    }

    // The control: a different constant is a different graph to the engine.
    [Fact]
    public void A_written_graph_with_another_constant_is_a_different_graph()
    {
        var engineBuilt = EngineBuiltSave();
        var written = WrittenSave(out _, node => node.Id == "Number"
            ? new NodeContent(new Dictionary<string, NodeValue> { ["Value"] = new LiteralNodeValue(new Code.Syntax.LiteralExpression(Code.Syntax.LiteralKind.Number, 3.0, new(1, 1)), "float") })
            : GraphFixtures.Content(node));
        Assert.NotEmpty(RecordEquality.Differences(engineBuilt, written));
    }

    private AssetsTree EngineBuiltSave()
    {
        var layout = GraphFixtures.Layout(GraphFixtures.Graph());
        var positions = layout.Positions.ToDictionary(position => position.Key, position => (position.Value.X, position.Value.Y, position.Value.Z));
        object? root = null;
        try
        {
            _engine.Modify(() => root = ProbeGraph.Build(_engine.World, positions));
            _engine.Frames(SettleFrames);
            return Saved(root!);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => ProbeGraph.Destroy(root));
        }
    }

    private AssetsTree WrittenSave(out (float Value, bool ReferenceIsRoot) driven, Func<Code.Layout.FluxNode, NodeContent>? content = null)
    {
        var outcome = GraphFixtures.Save(content: content);
        string package = Path.Combine(Path.GetTempPath(), $"graph_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(outcome.Tree!, GraphFixtures.ObjectName, package);
        object? root = null;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Frames(SettleFrames);
            driven = ProbeGraph.Driven(root);
            return Saved(root);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => ProbeGraph.Destroy(root));
            File.Delete(package);
        }
    }

    private AssetsTree Saved(object root)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"graph_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Modify(() => ProbeGraph.Save(root, saved));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

// Engine types kept out of the test class, which xUnit reflects over before the engine's resolvers run.
internal static class ProbeGraph
{
    public static object Build(World world, IReadOnlyDictionary<string, (double X, double Y, double Z)> positions)
    {
        Slot root = world.RootSlot.AddSlot(GraphFixtures.ObjectName);
        var target = root.AttachComponent<ValueField<float>>();
        var slotTarget = root.AttachComponent<ReferenceField<Slot>>();
        Slot graph = root.AddSlot(GraphFixtures.GraphName);
        T Node<T>(string name) where T : ProtoFluxNode, new()
        {
            Slot slot = graph.AddSlot(name);
            var (x, y, z) = positions[name];
            slot.LocalPosition = new float3((float)x, (float)y, (float)z);
            return slot.AttachComponent<T>();
        }

        var number = Node<ValueInput<float>>("Number");
        number.Value.Value = GraphFixtures.Number;
        var colour = Node<ValueInput<colorX>>("Colour");
        colour.Value.Value = new colorX(0f, 1f, 0f, 1f, Renderite.Shared.ColorProfile.Linear);
        var hsv = Node<ColorXToHSV>("Hsv");
        var add = Node<ValueAdd<float>>("Add");
        var drive = Node<ValueFieldDrive<float>>("Drive");
        var condition = Node<ValueInput<bool>>("Condition");
        var fire = Node<FireOnTrue>("Fire");
        var branch = Node<If>("Branch");
        var next = Node<If>("Next");
        var source = Node<ElementSource<Slot>>("Source");
        var slotDrive = Node<ReferenceDrive<Slot>>("SlotDrive");
        var update = Node<Update>("Update");
        var self = Node<GetActiveUserSelf>("Self");
        var userDrive = Node<ReferenceDrive<User>>("UserDrive");
        var toggle = Node<DataModelBooleanToggle>("Toggle");

        Connect(hsv, hsv.C, colour);
        Connect(add, add.A, number);
        Connect(add, add.B, hsv.H);
        Connect(drive, drive.Value, add);
        ((IDrive)drive).TrySetRootTarget(target.Value);
        Connect(fire, fire.Condition, condition);
        Connect(branch, branch.Condition, condition);
        fire.TryConnectImpulse(fire.OnChanged, branch.GetOperation(0), undoable: false);
        branch.TryConnectImpulse(branch.OnTrue, next.GetOperation(0), undoable: false);
        var global = source.Slot.AttachComponent<GlobalReference<Slot>>();
        global.Reference.Target = root;
        source.Source.Target = global;
        Connect(slotDrive, slotDrive.Target, source);
        ((IDrive)slotDrive).TrySetRootTarget(slotTarget.Reference);
        var updatingUser = update.Slot.AttachComponent<GlobalReference<User>>();
        update.UpdatingUser.Target = updatingUser;
        var skipIfNull = update.Slot.AttachComponent<GlobalValue<bool>>();
        skipIfNull.Value.Value = true;
        update.SkipIfNull.Target = skipIfNull;
        Connect(userDrive, userDrive.Target, self);
        ((IDrive)userDrive).TrySetRootTarget(updatingUser.Reference);
        update.TryConnectImpulse(update.OnUpdate, toggle.Toggle, undoable: false);
        return root;
    }

    private static void Connect(ProtoFluxNode node, ISyncRef input, INodeOutput output)
    {
        if (!node.TryConnectInput(input, output, allowExplicitCast: false, undoable: false))
            throw new InvalidOperationException($"{node.GetType().Name}.{input.Name} did not connect");
    }

    public static (float Value, bool ReferenceIsRoot) Driven(object root)
    {
        var slot = (Slot)root;
        return (slot.GetComponent<ValueField<float>>().Value.Value, slot.GetComponent<ReferenceField<Slot>>().Reference.Target == slot);
    }

    public static void Save(object root, string path) =>
        DataTreeConverter.Save(((Slot)root).SaveObject(DependencyHandling.BreakAll).Root, path, DataTreeConverter.Compression.Brotli);

    public static void Destroy(object root) => ((Slot)root).Destroy();
}
#endif
