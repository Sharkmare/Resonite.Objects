using Resonite.Assets.DataTrees;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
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

    // Checks the text and, when it has no error, builds the record of the object named (or the only object).
    // LowerGraphs gives each graph of the checked object its node set as Resonite.Code lowered and laid it out.
    public static SaveOutcome Build(string source, Catalog catalog, SaveProfile profile, string? objectName = null,
        Func<ObjectModel, IReadOnlyDictionary<GraphDeclaration, LaidOutGraph>>? lowerGraphs = null)
    {
        var check = Checker.Check(source, catalog);
        if (check.HasErrors)
            return new SaveOutcome(check, null);
        var model = PickObject(check, objectName);
        return new SaveOutcome(check, ObjectRecordWriter.Write(model, catalog, profile, lowerGraphs?.Invoke(model)));
    }

    public static void Write(DataTreeDictionary tree, string objectName, string path)
    {
        switch (FormatFor(path))
        {
            case SaveFormat.Brson:
                DataTreeFile.Write(path, tree, DataTreeCompression.Brotli);
                break;
            case SaveFormat.Package:
                using (var writer = ResonitePackageWriter.Create(path))
                    writer.WriteMainObject(tree, objectName);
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
