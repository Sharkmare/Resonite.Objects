using System.Text.Json.Nodes;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

internal static class RepositoryPaths
{
    public static string Root { get; } = FindRoot();

    public static string TestCatalog => Path.Combine(Root, "external", "Resonite.Code", "fixtures", "catalog", "test-catalog.json");
    public static string Profile => Path.Combine(Root, "fixtures", "profiles", "2026.12.15.39.json");
    public static string SavedLayout => Path.Combine(Root, "fixtures", "engine", "saved-layout.json");
    public static string Example(string name) => Path.Combine(Root, "examples", name);

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "fixtures", "engine", "saved-layout.json")))
                return directory.FullName;
        throw new InvalidOperationException("the Resonite.Objects repository root was not found above the test output");
    }
}

internal static class SaveTestSupport
{
    public static Catalog Catalog { get; } = Catalog.Load(RepositoryPaths.TestCatalog);
    public static SaveProfile Profile { get; } = SaveProfile.Load(RepositoryPaths.Profile);
    public static JsonObject SavedLayout { get; } = (JsonObject)JsonNode.Parse(File.ReadAllText(RepositoryPaths.SavedLayout))!;

    public static DataTreeDictionary Save(string source, string? objectName = null)
    {
        var outcome = ObjectSaver.Build(source, Catalog, Profile, objectName);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        return outcome.Tree!;
    }

    public static DataTreeDictionary Object(DataTreeDictionary record) => (DataTreeDictionary)record["Object"];

    public static DataTreeNode FieldData(DataTreeDictionary owner, string member) => ((DataTreeDictionary)owner[member])["Data"];

    public static IEnumerable<DataTreeDictionary> ComponentData(DataTreeDictionary slot) =>
        ((DataTreeList)FieldData(slot, "Components")).Children.Cast<DataTreeDictionary>().Select(entry => (DataTreeDictionary)entry["Data"]);

    public static DataTreeDictionary ComponentOfType(DataTreeDictionary record, DataTreeDictionary slot, string encodedType)
    {
        var types = ((DataTreeList)record["Types"]).Children.Select(type => (string)((DataTreeValue)type).Value!).ToList();
        var entry = ((DataTreeList)FieldData(slot, "Components")).Children.Cast<DataTreeDictionary>()
            .Single(component => types[Convert.ToInt32(((DataTreeValue)component["Type"]).Value)] == encodedType);
        return (DataTreeDictionary)entry["Data"];
    }

    public static IEnumerable<DataTreeDictionary> Slots(DataTreeDictionary slot)
    {
        yield return slot;
        foreach (var child in ((DataTreeList)slot["Children"]).Children.Cast<DataTreeDictionary>())
            foreach (var descendant in Slots(child))
                yield return descendant;
    }

    public static double[] Numbers(DataTreeNode node) =>
        ((DataTreeList)node).Children.Select(item => Convert.ToDouble(((DataTreeValue)item).Value)).ToArray();

    public static string TempPath(string extension) => Path.Combine(Path.GetTempPath(), $"resonite-objects-{Guid.NewGuid():N}{extension}");
}
