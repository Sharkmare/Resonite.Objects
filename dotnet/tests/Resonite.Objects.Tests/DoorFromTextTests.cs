using Resonite.Assets.DataTrees;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

public class DoorFromTextTests
{
    private static string? Text(DataTreeNode node) => ((DataTreeValue)node).Value as string;

    private static string SlotName(DataTreeDictionary slot) => Text(slot["Name"].Dict()["Data"])!;

    private static IReadOnlyList<DataTreeDictionary> Children(DataTreeDictionary slot) =>
        slot["Children"].List().Children.Cast<DataTreeDictionary>().ToList();

    [Fact]
    public void A_graph_block_saves_as_one_slot_per_lowered_node()
    {
        var outcome = DoorFixtures.Save();
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        var logic = Children(SaveTestSupport.Object(outcome.Tree!)).Single(slot => SlotName(slot) == "Logic");
        var graph = Assert.Single(Children(logic));
        Assert.Equal(DoorFixtures.GraphName, SlotName(graph));

        var layout = DoorFixtures.Layout();
        Assert.Equal(layout.Graph.Nodes.Select(node => node.Name ?? Code.Layout.FluxGraph.Family(node.Type)), Children(graph).Select(SlotName));
    }

    [Fact]
    public void A_graph_that_does_not_lower_is_refused_by_name()
    {
        var text = File.ReadAllText(DoorFixtures.Path).Replace("float3(-1.05, 1, 0)", "float3($(Door/Width: float), 1, 0)");
        Assert.False(Code.Checking.Checker.Check(text, SaveTestSupport.Catalog).HasErrors);
        var refusal = Assert.Throws<ObjectSaveException>(() => ObjectSaver.Build(text, SaveTestSupport.Catalog, SaveTestSupport.Profile, DoorFixtures.ObjectName));
        Assert.Contains("graph Door Logic does not lower to nodes", refusal.Message, StringComparison.Ordinal);
    }
}
