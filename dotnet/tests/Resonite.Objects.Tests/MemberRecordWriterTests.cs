using Resonite.Assets.DataTrees;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>Each member kind in the shape its engine InternalSave gives it, read from the decompile.</summary>
public class MemberRecordWriterTests
{
    private static DataTreeDictionary Record(string? text = null)
    {
        var outcome = MemberFixtures.Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        return outcome.Tree!;
    }

    private static IReadOnlyList<string> Types(DataTreeDictionary record) =>
        record["Types"].List().Children.Select(type => (string)((DataTreeValue)type).Value!).ToList();

    private static IReadOnlyList<DataTreeDictionary> Components(DataTreeDictionary record) =>
        SaveTestSupport.ComponentData(SaveTestSupport.Object(record)).ToList();

    private static DataTreeDictionary Component(DataTreeDictionary record, int index) => Components(record)[index];

    private static DataTreeNode Data(DataTreeDictionary component, string member) => component[member].Dict()["Data"];

    private static object? Value(DataTreeNode node) => ((DataTreeValue)node).Value;

    private static string Id(DataTreeNode node) => (string)Value(node.Dict()["ID"])!;

    [Fact]
    public void A_type_is_its_index_in_the_type_table()
    {
        var record = Record();
        var types = Types(record);
        // TypeManager.EncodeType gives a GlobalTypeRegistry type its system name, such as "float3"
        Assert.Equal("float3", types[Convert.ToInt32(Value(Data(Component(record, 0), "Type")))]);
        Assert.Equal("[FrooxEngine]FrooxEngine.ValueField<int>", types[Convert.ToInt32(Value(Data(Component(record, 1), "Type")))]);
        Assert.Equal(-1, Value(Data(Component(record, 2), "Type")));
    }

    [Fact]
    public void A_type_list_holds_each_type_as_a_field_of_its_own()
    {
        var record = Record();
        var types = Types(record);
        var elements = Data(Component(record, 3), "Types").List().Children;
        Assert.Equal(["int", "[FrooxEngine]FrooxEngine.Slot", "float3"], elements.Select(element => types[Convert.ToInt32(Value(element.Dict()["Data"]))]));
        Assert.All(elements, element => Assert.NotNull(Id(element)));
        // the same type twice is one entry of the table
        Assert.Equal(types.Count, types.Distinct().Count());
    }

    [Fact]
    public void An_array_holds_bare_values()
    {
        var values = Data(Component(Record(), 4), "Values").List().Children;
        Assert.Equal([[1.0, 2.0, 3.0], [4.0, 5.0, 6.0]], values.Select(SaveTestSupport.Numbers));
    }

    [Fact]
    public void Keyframes_are_saved_by_their_parts()
    {
        var record = Record();
        var linear = Data(Component(record, 5), "AlphaOverLifetime").List().Children.Select(key => key.Dict()).ToList();
        Assert.Equal(["Time", "Value"], linear[1].Children.Keys);
        Assert.Equal(0.5, Value(linear[1]["Time"]));
        Assert.Equal(0.25, Value(linear[1]["Value"]));

        var curve = Data(Component(record, 6), "Points").List().Children.Select(key => key.Dict()).ToList();
        Assert.Equal(["Time", "Value", "LeftTangent", "RightTangent"], curve[1].Children.Keys);
        Assert.Equal([0.0, 1.0, 0.0], SaveTestSupport.Numbers(curve[1]["Value"]));
        Assert.Equal([0.0, 0.0, 1.0], SaveTestSupport.Numbers(curve[1]["RightTangent"]));
    }

    [Fact]
    public void Stripe_and_tube_points_are_saved_by_their_parts()
    {
        var components = Components(Record());
        var stripe = Data(components[^2], "Points").List().Children.Select(point => point.Dict()).ToList();
        Assert.Equal(["Position", "Rotation", "Width"], stripe[1].Children.Keys);
        Assert.Equal([0.0, 0.5, 0.0, 0.75], SaveTestSupport.Numbers(stripe[1]["Rotation"]));
        Assert.Equal(0.05f, Convert.ToSingle(Value(stripe[1]["Width"])));

        var tube = Data(components[^1], "Points").List().Children.Select(point => point.Dict()).ToList();
        Assert.Equal(["Position", "Radius"], tube[1].Children.Keys);
        Assert.Equal([0.0, 1.0, 0.0], SaveTestSupport.Numbers(tube[1]["Position"]));
        Assert.Equal(0.02f, Convert.ToSingle(Value(tube[1]["Radius"])));
    }

    [Fact]
    public void A_dictionary_keys_each_entry_by_its_text_and_saves_the_value_as_a_member()
    {
        var record = Record();
        var weights = Data(Component(record, 7), "Values").Dict();
        Assert.Equal(["Hips", "Spine"], weights.Children.Keys);
        Assert.Equal(1.5, Value(weights["Hips"].Dict()["Data"]));
        Assert.NotNull(Id(weights["Hips"]));
        Assert.Equal(["one", "two"], Data(Component(record, 8), "Values").Dict().Children.Keys);
        Assert.Equal(["3", "10"], Data(Component(record, 9), "Values").Dict().Children.Keys);

        var bones = Data(Component(record, 10), "References").Dict();
        var root = SaveTestSupport.Object(record);
        var head = root["Children"].List().Children.Single().Dict();
        Assert.Equal(Value(head["ID"]), Value(bones["Head"].Dict()["Data"]));
        Assert.Equal(Value(root["ID"]), Value(bones["Hips"].Dict()["Data"]));
    }

    [Fact]
    public void A_structure_saves_as_a_worker_with_no_data_wrapper()
    {
        var tags = Component(Record(), 11)["Tags"].Dict();
        Assert.Equal(["ID", "Mode", "List"], tags.Children.Keys);
        Assert.Equal("Blacklist", Value(Data(tags, "Mode")));
        Assert.Equal(["held", "worn"], Data(tags, "List").List().Children.Select(element => (string)Value(element.Dict()["Data"])!));
    }

    [Fact]
    public void A_list_of_structures_holds_one_worker_per_element()
    {
        var colours = Data(Component(Record(), 12), "Colors").List().Children.Select(element => element.Dict()).ToList();
        Assert.Equal(["ID", "Color", "Weight"], colours[0].Children.Keys);
        Assert.Equal(["ID", "Weight"], colours[1].Children.Keys);
        Assert.Equal(0.5, Value(Data(colours[1], "Weight")));
    }

    [Fact]
    public void A_delegate_names_its_component_and_method()
    {
        var record = Record();
        var callback = Component(record, 13);
        var trigger = Component(record, 14);
        var pressed = Data(trigger, "OnPressed").Dict();
        Assert.Equal(["Target", "Method"], pressed.Children.Keys);
        Assert.Equal(Value(callback["ID"]), Value(pressed["Target"]));
        Assert.Equal("Call", Value(pressed["Method"]));

        var released = Data(trigger, "OnReleased").Dict();
        Assert.Equal(["Target"], released.Children.Keys);
        Assert.Null(Value(released["Target"]));
    }

    [Fact]
    public void A_delegate_list_holds_each_delegate_as_a_field_of_its_own()
    {
        var record = Record();
        var spawner = Component(record, 15);
        var entered = Data(Component(record, 16), "TriggerEntered").List().Children;
        Assert.Equal(2, entered.Count);
        Assert.All(entered, element =>
        {
            Assert.Equal(Value(spawner["ID"]), Value(element.Dict()["Data"].Dict()["Target"]));
            Assert.Equal("SpawnAtPoint", Value(element.Dict()["Data"].Dict()["Method"]));
        });
        Assert.NotEqual(Id(entered[0]), Id(entered[1]));
    }

    [Fact]
    public void A_dictionary_keyed_by_several_flags_is_refused()
    {
        var text = MemberFixtures.Text.Replace("{ Hips: 1.5, Spine: 2 }", "{ Hips | Spine: 1.5 }");
        var outcome = MemberFixtures.Save(text);
        Assert.True(outcome.Check.HasErrors || outcome.Tree is null);
    }
}
