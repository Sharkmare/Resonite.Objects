using Resonite.Assets.DataTrees;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Layout;
using Resonite.Code.Lowering;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

public enum SaveFormat
{
    Package,
    Brson,
}

public sealed record SaveOutcome(CheckResult Check, DataTreeDictionary? Tree);

public static class ObjectSaver
{
    public const string PackageExtension = ".resonitepackage";
    public const string BrsonExtension = ".brson";

    public static SaveFormat FormatFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        PackageExtension => SaveFormat.Package,
        BrsonExtension => SaveFormat.Brson,
        var other => throw new ObjectSaveException($"an object is saved as {PackageExtension} or {BrsonExtension}, not {other}"),
    };

    // LowerGraphs replaces Resonite.Code's lowering and layout, for a test that writes a node set by hand.
    internal static SaveOutcome BuildOrRefuse(string text, Catalog catalog, SaveProfile profile, string refusal)
    {
        var outcome = Build(text, catalog, profile);
        return outcome.Check.HasErrors
            ? throw new ObjectSaveException($"{refusal} does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text)
            : outcome;
    }

    public static SaveOutcome Build(string source, Catalog catalog, SaveProfile profile, string? objectName = null,
        Func<ObjectModel, IReadOnlyDictionary<GraphDeclaration, LayoutResult>>? lowerGraphs = null)
    {
        var check = Checker.Check(Uix.UixSplice.Expand(source, catalog), catalog);
        if (check.HasErrors)
            return new SaveOutcome(check, null);
        var model = PickObject(check, objectName);
        var graphs = lowerGraphs is null ? LowerGraphs(model, check, catalog) : lowerGraphs(model);
        return new SaveOutcome(check, ObjectRecordWriter.Write(model, catalog, profile, graphs));
    }

    public static IReadOnlyDictionary<GraphDeclaration, LayoutResult> LowerGraphs(ObjectModel model, CheckResult check, Catalog catalog)
    {
        var graphs = new Dictionary<GraphDeclaration, LayoutResult>();
        void Collect(ObjectSlot slot)
        {
            foreach (var graph in slot.Graphs)
            {
                try
                {
                    graphs[graph] = GraphLayout.LayOut(GraphLowering.Lower(graph, check, catalog, model));
                }
                catch (LoweringException lowering)
                {
                    throw new ObjectSaveException($"graph {graph.Name} does not lower to nodes: {lowering.Message}");
                }
            }

            foreach (var child in slot.Children)
                Collect(child);
        }

        Collect(model.Root);
        return graphs;
    }

    public static void Write(DataTreeDictionary tree, string objectName, string path)
    {
        switch (FormatFor(path))
        {
            case SaveFormat.Brson:
                DataTreeFile.Write(path, tree, DataTreeCompression.Brotli);
                break;
            case SaveFormat.Package:
                StagedPackage.Write(path, writer => writer.WriteMainObject(tree, objectName));
                break;
        }
    }

    private static ObjectModel PickObject(CheckResult check, string? objectName)
    {
        if (objectName is not null)
            return check.Objects.FirstOrDefault(model => model.Declaration.Name == objectName)
                ?? throw new ObjectSaveException($"the file declares no object {objectName}; it has {string.Join(", ", check.Objects.Select(model => model.Declaration.Name))}");
        return check.Objects.Count switch
        {
            1 => check.Objects[0],
            0 => throw new ObjectSaveException("the file declares no object"),
            _ => throw new ObjectSaveException($"the file declares {check.Objects.Count} objects; name the one to save"),
        };
    }
}
