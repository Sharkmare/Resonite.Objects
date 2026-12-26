using System.Globalization;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;

namespace Resonite.Objects.Reading;

// Node placement and interleaving of drives with other nodes are what a text save cannot keep.
internal static class GraphLayoutRemoved
{
    private const string Discarded = "discarded";
    private static readonly string[] PlaceFields = ["Position", "Rotation", "Scale"];

    public static (DataTreeDictionary Record, List<string> Places) From(DataTreeDictionary record, Catalog catalog)
    {
        var types = record.TryGet("Types", out var list) && list is DataTreeList typeList
            ? typeList.Children.Select(entry => entry is DataTreeValue { Value: string encoded } ? encoded : "").ToList()
            : [];
        var nodeTypes = catalog.Nodes.Values.Select(node => node.Encoded).ToHashSet(StringComparer.Ordinal);
        var proxies = catalog.Components.Values.Where(component => RecordReader.ProxyFamilies.Contains(Catalog.KeyBaseName(component.Name))).Select(component => component.Encoded).ToHashSet(StringComparer.Ordinal);
        var places = new List<string>();

        string TypeOf(DataTreeDictionary component) => types[Convert.ToInt32(((DataTreeValue)component["Type"]).Value, CultureInfo.InvariantCulture)];
        string Bare(string encoded) => RecordReader.SplitGeneric(encoded, out string name, out _) ? name : encoded;
        IEnumerable<DataTreeDictionary> Components(DataTreeDictionary slot) => ((DataTreeList)((DataTreeDictionary)slot["Components"])["Data"]).Children.Cast<DataTreeDictionary>();
        bool IsNodeSlot(DataTreeDictionary slot) => Components(slot).Any(component => nodeTypes.Contains(Bare(TypeOf(component))));
        bool Drives(DataTreeDictionary slot) => Components(slot).Any(component => proxies.Contains(Bare(TypeOf(component))));

        DataTreeNode Rewrite(DataTreeNode node)
        {
            switch (node)
            {
                case DataTreeDictionary dictionary when dictionary.TryGet("Type", out var index) && index is DataTreeValue && dictionary.TryGet("Data", out var data):
                    var component = new DataTreeDictionary();
                    component.Add("Type", new DataTreeValue(TypeOf(dictionary)));
                    component.Add("Data", Rewrite(data));
                    return component;
                case DataTreeDictionary dictionary:
                    bool placed = dictionary.TryGet("Components", out _) && IsNodeSlot(dictionary);
                    var copy = new DataTreeDictionary();
                    foreach (var (key, child) in dictionary.Children)
                    {
                        if (key == "Types")
                            continue;
                        if (placed && PlaceFields.Contains(key))
                        {
                            var field = new DataTreeDictionary();
                            field.Add("ID", ((DataTreeDictionary)child)["ID"]);
                            field.Add("Data", new DataTreeValue(Discarded));
                            copy.Add(key, field);
                        }
                        else
                        {
                            copy.Add(key, Rewrite(child));
                        }
                    }

                    if (placed)
                        places.Add(string.Join("|", PlaceFields.Select(name => dictionary.TryGet(name, out var field) ? Written(((DataTreeDictionary)field)["Data"]) : "")));
                    return copy;
                case DataTreeList list:
                    var slots = list.Children.OfType<DataTreeDictionary>().Where(child => child.TryGet("Components", out _)).ToList();
                    // The engine sorts drives apart from other nodes, so only the order inside each group counts.
                    IEnumerable<DataTreeNode> ordered = slots.Count > 0 && slots.Count == list.Children.Count && slots.All(IsNodeSlot)
                        ? slots.OrderBy(slot => Drives(slot) ? 0 : 1)
                        : list.Children;
                    var items = new DataTreeList();
                    foreach (var child in ordered)
                        items.Add(Rewrite(child));
                    return items;
                default:
                    return node;
            }
        }

        return ((DataTreeDictionary)Rewrite(record), places);
    }

    private static string Written(DataTreeNode node) => node switch
    {
        DataTreeList list => string.Join(",", list.Children.Select(Written)),
        DataTreeValue value => Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "",
        _ => "",
    };
}
