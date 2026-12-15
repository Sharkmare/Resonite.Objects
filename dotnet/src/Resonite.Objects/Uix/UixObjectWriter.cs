using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Uix;

/// <summary>What was written: the UI as Resonite Code, the checker's result and the saved record.</summary>
public sealed record UixResult(string Text, CheckResult Check, DataTreeDictionary Tree);

/// <summary>Saves a UI spec as an object: written as Resonite Code, then saved through the checker and the record writer.</summary>
public static class UixObjectWriter
{
    public static UixResult Build(UixDocument document, Catalog catalog, SaveProfile profile)
    {
        string text = UixWriter.Write(document);
        var outcome = ObjectSaver.Build(text, catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the object written from the UI spec does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
        return new UixResult(text, outcome.Check, outcome.Tree!);
    }

    public static UixResult Write(UixDocument document, string path, Catalog catalog, SaveProfile profile)
    {
        var result = Build(document, catalog, profile);
        ObjectSaver.Write(result.Tree, document.Name, path);
        return result;
    }
}
