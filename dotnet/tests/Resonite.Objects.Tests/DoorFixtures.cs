using Resonite.Code.Layout;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>Resonite.Code's sliding door example, an object whose graph is saved from its text.</summary>
public static class DoorFixtures
{
    public static string Path => System.IO.Path.Combine(RepositoryPaths.Root, "external", "Resonite.Code", "examples", "sliding_door.rcode");

    public const string ObjectName = "Sliding Door";
    public const string GraphName = "Door Logic";

    public static SaveOutcome Save(string? text = null) => ObjectSaver.Build(text ?? File.ReadAllText(Path), SaveTestSupport.Catalog, SaveTestSupport.Profile, ObjectName);

    // The door with its graph block taken out, for the engine to build the graph on itself.
    public static string TextWithoutGraph()
    {
        string text = File.ReadAllText(Path);
        int start = text.IndexOf($"    graph \"{GraphName}\" {{", StringComparison.Ordinal);
        int end = text.IndexOf("\n    }\n", start, StringComparison.Ordinal) + "\n    }\n".Length;
        if (start < 0 || end < start)
            throw new InvalidOperationException($"{Path} no longer holds the graph block {GraphName}");
        return text.Remove(start, end - start);
    }

    // The node set the save wrote, as Resonite.Code lowers and lays it out.
    public static LayoutResult Layout()
    {
        var check = Code.Checking.Checker.Check(File.ReadAllText(Path), SaveTestSupport.Catalog);
        var model = check.Objects.Single();
        return ObjectSaver.LowerGraphs(model, check, SaveTestSupport.Catalog).Values.Single();
    }
}
