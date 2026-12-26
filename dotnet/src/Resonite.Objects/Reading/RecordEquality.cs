using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Reading;

public sealed record ReadBack(string Text, IReadOnlyList<string> Differences, int NodesLaidOutAnew = 0);

public static class RecordEquality
{
    private const string IdKey = "ID";
    private const string IdOnlySuffix = "-ID";
    private const string ParentField = "ParentReference";
    private const int ReportedDifferences = 20;

    public const string DiscardGraphLayout = "--discard-graph-layout";

    public static ReadBack ReadAndSaveAgain(DataTreeDictionary record, Catalog catalog, bool discardGraphLayout = false)
    {
        string text = RecordReader.Read(record, catalog);
        var outcome = ObjectSaver.Build(text, catalog, SaveProfile.FromRecord(record));
        if (outcome.Tree is null)
            return new ReadBack(text, [.. outcome.Check.Findings.Select(finding => $"the text does not check: {finding}")]);
        var differences = Differences(record, outcome.Tree);
        if (differences.Count == 0)
            return new ReadBack(text, differences);
        var (beyondLayout, moved) = DifferencesBesideGraphLayout(record, outcome.Tree, catalog);
        if (beyondLayout.Count > 0)
            return new ReadBack(text, beyondLayout);
        return discardGraphLayout
            ? new ReadBack(text, [], moved)
            : new ReadBack(text, [$"{moved} graph nodes would lose their place; {DiscardGraphLayout} reads the object and lays them out anew"], moved);
    }

    public static (IReadOnlyList<string> Differences, int NodesMoved) DifferencesBesideGraphLayout(DataTreeDictionary expected, DataTreeDictionary actual, Catalog catalog)
    {
        var (left, leftPlaces) = GraphLayoutRemoved.From(expected, catalog);
        var (right, rightPlaces) = GraphLayoutRemoved.From(actual, catalog);
        return (Differences(left, right), leftPlaces.Zip(rightPlaces).Count(pair => pair.First != pair.Second));
    }

    public static IReadOnlyList<string> Differences(DataTreeDictionary expected, DataTreeDictionary actual)
    {
        var differences = new List<string>();
        Compare(Canonical(expected), Canonical(actual), "", differences);
        return differences;
    }

    public static DataTreeNode Canonical(DataTreeDictionary record)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        CollectIds(record, null, declared);
        var numbers = new Dictionary<string, string>(StringComparer.Ordinal);

        DataTreeNode Rewrite(DataTreeNode node)
        {
            switch (node)
            {
                case DataTreeDictionary dictionary:
                    var copy = new DataTreeDictionary();
                    foreach (var (key, child) in dictionary.Children)
                        copy.Add(key, Rewrite(child));
                    return copy;
                case DataTreeList list:
                    var items = new DataTreeList();
                    foreach (var child in list.Children)
                        items.Add(Rewrite(child));
                    return items;
                case DataTreeValue { Value: string text } when declared.Contains(text):
                    if (!numbers.TryGetValue(text, out var number))
                        numbers[text] = number = $"#{numbers.Count}";
                    return new DataTreeValue(number);
                default:
                    return node;
            }
        }

        return Rewrite(record);
    }

    private static void CollectIds(DataTreeNode node, string? key, HashSet<string> declared)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                foreach (var (childKey, child) in dictionary.Children)
                {
                    if ((childKey == IdKey || childKey == ParentField || childKey.EndsWith(IdOnlySuffix, StringComparison.Ordinal)) && child is DataTreeValue { Value: string id })
                        declared.Add(id);
                    CollectIds(child, childKey, declared);
                }

                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    CollectIds(child, key, declared);
                break;
        }
    }

    private static void Compare(DataTreeNode expected, DataTreeNode actual, string path, List<string> differences)
    {
        if (differences.Count >= ReportedDifferences)
            return;
        switch (expected, actual)
        {
            case (DataTreeDictionary left, DataTreeDictionary right):
                var leftKeys = left.Children.Keys.ToList();
                var rightKeys = right.Children.Keys.ToList();
                if (!leftKeys.SequenceEqual(rightKeys))
                {
                    differences.Add($"{Path(path)}: keys [{string.Join(", ", leftKeys)}] became [{string.Join(", ", rightKeys)}]");
                    return;
                }

                foreach (var key in leftKeys)
                    Compare(left[key], right[key], $"{path}/{key}", differences);
                break;
            case (DataTreeList left, DataTreeList right):
                if (left.Children.Count != right.Children.Count)
                {
                    differences.Add($"{Path(path)}: {left.Children.Count} items became {right.Children.Count}");
                    return;
                }

                for (int index = 0; index < left.Children.Count; index++)
                    Compare(left.Children[index], right.Children[index], $"{path}/{index}", differences);
                break;
            case (DataTreeValue left, DataTreeValue right):
                // A boxed value equals only a value of its own type, so an int saved where a long was is a difference.
                if (!Equals(left.Value, right.Value))
                    differences.Add($"{Path(path)}: {Show(left.Value)} became {Show(right.Value)}");
                break;
            default:
                differences.Add($"{Path(path)}: a {expected.GetType().Name} became a {actual.GetType().Name}");
                break;
        }
    }

    private static string Path(string path) => path.Length == 0 ? "/" : path;

    private static string Show(object? value) => value is null ? "null" : $"{value} ({value.GetType().Name})";
}
