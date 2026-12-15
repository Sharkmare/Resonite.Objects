#if ENGINE
using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.PhotonDust;
using Renderite.Shared;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;

namespace Resonite.Objects.EngineTests;

/// <summary>The written MemberFixtures object, once loaded, saves as the same object built by engine calls.</summary>
[Collection(OfflineEngineCollection.Name)]
public class MemberRecordEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 5;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void Every_member_kind_saves_as_the_member_the_engine_builds()
    {
        var engineBuilt = EngineSave(() => MemberProbe.Build(_engine.World));
        var written = WrittenSave(MemberFixtures.Text, out var problems);
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(engineBuilt, written));
        Assert.Equal(Array.Empty<string>(), problems);
    }

    // Each control changes one kind's value in the text, which the engine must see as a different object.
    [Theory]
    [InlineData("typeof(ValueField<int>)", "typeof(ValueField<float>)")]
    [InlineData("typeof(int), typeof(Slot)", "typeof(Slot), typeof(int)")]
    [InlineData("key(0.5, 0.25)", "key(0.5, 0.75)")]
    [InlineData("float3(0, 1, 0), float3(0, 0, -1)", "float3(0, 1, 0), float3(0, 0, -2)")]
    [InlineData("floatQ(0, 0.5, 0, 0.75), 0.05", "floatQ(0, 0.5, 0, 0.75), 0.06")]
    [InlineData("TubePoint(float3(0, 1, 0), 0.02)", "TubePoint(float3(0, 1, 0), 0.03)")]
    [InlineData("{ Hips: 1.5, Spine: 2 }", "{ Hips: 1.5, Chest: 2 }")]
    [InlineData("{ 3: \"three\", 10: \"ten\" }", "{ 3: \"three\", 11: \"ten\" }")]
    [InlineData("References = { Head: @head, Hips: @members }", "References = { Head: @members, Hips: @head }")]
    [InlineData("Mode = Blacklist", "Mode = Whitelist")]
    [InlineData("{ Weight = 0.5 }", "{ Weight = 0.75 }")]
    [InlineData("OnPressed = @callback.Call", "OnPressed = @callback.CallAndDestroy")]
    [InlineData("[@spawner.SpawnAtPoint, @spawner.SpawnAtPoint]", "[@spawner.SpawnAtPoint]")]
    public void A_changed_member_is_a_different_object(string original, string changed)
    {
        Assert.Contains(original, MemberFixtures.Text, StringComparison.Ordinal);
        var engineBuilt = EngineSave(() => MemberProbe.Build(_engine.World));
        var written = WrittenSave(MemberFixtures.Text.Replace(original, changed, StringComparison.Ordinal), out _);
        Assert.NotEmpty(RecordEquality.Differences(engineBuilt, written));
    }

    private AssetsTree EngineSave(Func<object> build)
    {
        object? root = null;
        try
        {
            _engine.Modify(() => root = build());
            _engine.Frames(SettleFrames);
            return Saved(root!);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => MemberProbe.Destroy(root));
        }
    }

    private AssetsTree WrittenSave(string text, out IReadOnlyList<string> problems)
    {
        var outcome = MemberFixtures.Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        string package = Path.Combine(Path.GetTempPath(), $"members_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(outcome.Tree!, MemberFixtures.ObjectName, package);
        object? root = null;
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Frames(SettleFrames);
            problems = [.. MemberProbe.Problems(root), .. _engine.SwallowedExceptions.Skip(swallowedBefore)];
            return Saved(root);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => MemberProbe.Destroy(root));
            File.Delete(package);
        }
    }

    private AssetsTree Saved(object root)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"members_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Modify(() => MemberProbe.Save(root, saved));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

// Engine types stay out of the test class, which xUnit reflects over before the resolvers run.
internal static class MemberProbe
{
    public static object Build(World world)
    {
        Slot root = world.RootSlot.AddSlot(MemberFixtures.ObjectName);
        root.AttachComponent<TypeField>().Type.Value = typeof(float3);
        root.AttachComponent<TypeField>().Type.Value = typeof(ValueField<int>);
        root.AttachComponent<TypeField>().Type.Value = null!;
        var types = root.AttachComponent<TypeList>();
        types.Types.Add(typeof(int));
        types.Types.Add(typeof(Slot));
        types.Types.Add(typeof(float3));
        var points = root.AttachComponent<ValueArray<float3>>();
        points.Values.Append(new float3(1, 2, 3));
        points.Values.Append(new float3(4, 5, 6));
        var fade = root.AttachComponent<AlphaOverLifetimeLinearGradient>();
        fade.AlphaOverLifetime.InsertKey(0f, 1f);
        fade.AlphaOverLifetime.InsertKey(0.5f, 0.25f);
        fade.AlphaOverLifetime.InsertKey(1f, 0f);
        var tube = root.AttachComponent<BezierTubeMesh>();
        tube.Points.InsertKey(0f, new float3(0, 0, 0), new float3(0, 0, -1), new float3(0, 0, 1));
        tube.Points.InsertKey(1f, new float3(0, 1, 0), new float3(0, 0, -1), new float3(0, 0, 1));
        var weights = root.AttachComponent<ValueDictionary<BodyNode, float>>();
        weights.Values.Add(BodyNode.Hips, 1.5f);
        weights.Values.Add(BodyNode.Spine, 2f);
        var counts = root.AttachComponent<ValueDictionary<string, int>>();
        counts.Values.Add("one", 1);
        counts.Values.Add("two", 2);
        var names = root.AttachComponent<ValueDictionary<int, string>>();
        names.Values.Add(3, "three");
        names.Values.Add(10, "ten");
        var bones = root.AttachComponent<ReferenceDictionary<BodyNode, Slot>>();
        var permissions = root.AttachComponent<AvatarObjectPermissions>();
        permissions.Tags.Mode.Value = ListFilterMode.Blacklist;
        permissions.Tags.List.Add("held");
        permissions.Tags.List.Add("worn");
        var colours = root.AttachComponent<ColorListInitializer>();
        var red = colours.Colors.Add();
        red.Color.Value = new colorX(1, 0, 0, 1, ColorProfile.sRGB);
        red.Weight.Value = 2f;
        colours.Colors.Add().Weight.Value = 0.5f;
        var callback = root.AttachComponent<CallbackValueArgument<int>>();
        callback.Value.Value = MemberFixtures.CallbackValue;
        var trigger = root.AttachComponent<ButtonActionTrigger>();
        trigger.OnPressed.Target = callback.Call;
        trigger.OnReleased.Target = null!;
        var spawner = root.AttachComponent<RandomObjectSpawner>();
        var character = root.AttachComponent<CharacterEventTrigger>();
        character.TriggerEntered.Add(spawner.SpawnAtPoint);
        character.TriggerEntered.Add(spawner.SpawnAtPoint);
        var stripe = root.AttachComponent<StripeMesh>();
        stripe.Points.Append(new StripePoint(new float3(0, 0, 0), new floatQ(0, 0, 0, 1), 0.1f));
        stripe.Points.Append(new StripePoint(new float3(0, 1, 0), new floatQ(0, 0.5f, 0, 0.75f), 0.05f));
        var tubePoints = root.AttachComponent<TubeMesh>();
        tubePoints.Points.Append(new TubePoint(new float3(0, 0, 0), 0.1f));
        tubePoints.Points.Append(new TubePoint(new float3(0, 1, 0), 0.02f));
        Slot head = root.AddSlot(MemberFixtures.ChildName);
        bones.References.Add(BodyNode.Head, head);
        bones.References.Add(BodyNode.Hips, root);
        return root;
    }

    // A save does not show whether each delegate resolved to the method it names, so this checks it.
    public static IReadOnlyList<string> Problems(object loaded)
    {
        var root = (Slot)loaded;
        var problems = new List<string>();
        var callback = root.GetComponent<CallbackValueArgument<int>>();
        var pressed = root.GetComponent<ButtonActionTrigger>().OnPressed.Target;
        if (pressed?.Target != callback || pressed.Method.Name != nameof(CallbackValueArgument<int>.Call))
            problems.Add($"OnPressed resolved to {pressed?.Method.Name ?? "nothing"} on {pressed?.Target}");
        var spawner = root.GetComponent<RandomObjectSpawner>();
        var entered = root.GetComponent<CharacterEventTrigger>().TriggerEntered;
        if (entered.Count != 2 || entered.Any(handler => handler?.Target != spawner || handler.Method.Name != nameof(RandomObjectSpawner.SpawnAtPoint)))
            problems.Add($"TriggerEntered holds {entered.Count} handlers, not two to the spawner's SpawnAtPoint");
        if (root.GetComponent<TypeField>().Type.Value != typeof(float3))
            problems.Add($"the first TypeField holds {root.GetComponent<TypeField>().Type.Value}");
        var bones = root.GetComponent<ReferenceDictionary<BodyNode, Slot>>().References;
        if (!bones.TryGetElement(BodyNode.Head, out var head) || head.Target != root.FindChild(MemberFixtures.ChildName))
            problems.Add("the Head bone does not point at the Head slot");
        return problems;
    }

    public static void Save(object root, string path) =>
        DataTreeConverter.Save(((Slot)root).SaveObject(DependencyHandling.BreakAll).Root, path, DataTreeConverter.Compression.Brotli);

    public static void Destroy(object root) => ((Slot)root).Destroy();
}
#endif
