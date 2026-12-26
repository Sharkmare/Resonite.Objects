using Resonite.Assets.DataTrees;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

public class GraphReadTests
{
    private const string Text = """
        object Probe {
          ValueField<float> as target
          graph Graph {
            drive @target.Value = ValueAdd<float>(A = 2, B = 3)
          }
        }
        """;

    private static DataTreeDictionary Saved(string text) =>
        ObjectSaver.Build(text, GraphFixtures.LoadedCatalog, SaveTestSupport.Profile).Tree!;

    private static DataTreeDictionary FirstNodeSlot(DataTreeDictionary record)
    {
        var root = (DataTreeDictionary)record["Object"];
        var graph = (DataTreeDictionary)((DataTreeList)root["Children"]).Children.Single();
        return (DataTreeDictionary)((DataTreeList)graph["Children"]).Children.First();
    }

    private static void Move(DataTreeDictionary record)
    {
        var position = (DataTreeList)((DataTreeDictionary)FirstNodeSlot(record)["Position"])["Data"];
        position.Children[0] = new DataTreeValue(7.0);
    }

    [Fact]
    public void A_saved_graph_reads_back_to_the_record_it_was_saved_from()
    {
        var readBack = RecordEquality.ReadAndSaveAgain(Saved(Text), GraphFixtures.LoadedCatalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences) + "\n" + readBack.Text);
        Assert.Equal(0, readBack.NodesLaidOutAnew);
        Assert.Contains("graph Graph {", readBack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hand_arranged_graph_is_refused_until_its_layout_is_given_up()
    {
        var record = Saved(Text);
        Move(record);

        var refused = RecordEquality.ReadAndSaveAgain(record, GraphFixtures.LoadedCatalog);
        Assert.Contains("1 graph nodes would lose their place; --discard-graph-layout", Assert.Single(refused.Differences), StringComparison.Ordinal);

        var read = RecordEquality.ReadAndSaveAgain(record, GraphFixtures.LoadedCatalog, discardGraphLayout: true);
        Assert.Empty(read.Differences);
        Assert.Equal(1, read.NodesLaidOutAnew);
    }

    private static DataTreeList Nodes(DataTreeDictionary record)
    {
        var root = (DataTreeDictionary)record["Object"];
        var graph = (DataTreeDictionary)((DataTreeList)root["Children"]).Children.Single();
        return (DataTreeList)graph["Children"];
    }

    private static bool Drives(DataTreeNode slot) => ((DataTreeList)((DataTreeDictionary)((DataTreeDictionary)slot)["Components"])["Data"]).Children.Count > 1;

    [Fact]
    public void Node_order_counts_among_drives_and_among_other_nodes_but_not_between_them()
    {
        var saved = Saved(Text);
        var regrouped = Saved(Text);
        var reordered = Saved(Text);
        var others = Nodes(regrouped).Children;
        var drive = others.Single(Drives);
        others.Remove(drive);
        others.Insert(0, drive);
        var nodes = Nodes(reordered).Children;
        var plain = nodes.Where(node => !Drives(node)).ToList();
        Assert.True(plain.Count > 1);
        int first = nodes.IndexOf(plain[0]), second = nodes.IndexOf(plain[1]);
        (nodes[first], nodes[second]) = (nodes[second], nodes[first]);

        Assert.Empty(RecordEquality.DifferencesBesideGraphLayout(saved, regrouped, GraphFixtures.LoadedCatalog).Differences);
        Assert.NotEmpty(RecordEquality.DifferencesBesideGraphLayout(saved, reordered, GraphFixtures.LoadedCatalog).Differences);
    }

    [Theory]
    [InlineData("B = 3", "B = 4")]
    [InlineData("A = 2, B = 3", "A = 2")]
    public void Another_value_or_wire_differs_with_the_layout_given_up(string from, string to)
    {
        var (differences, _) = RecordEquality.DifferencesBesideGraphLayout(Saved(Text), Saved(Text.Replace(from, to, StringComparison.Ordinal)), GraphFixtures.LoadedCatalog);
        Assert.NotEmpty(differences);
    }
}
