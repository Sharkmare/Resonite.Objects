using Resonite.Code.Catalogs;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>An object text with two nested uis, a graph and a press, and the catalog it builds against.</summary>
internal static class UixSpliceFixtures
{
    public static string Source => File.ReadAllText(Path.Combine(UixFixtures.Directory, "mixer_with_uis.rcode"));

    public static Catalog Catalog { get; } = Catalog.Load(Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "uix-object-catalog.json"));

    public static SaveOutcome Save(string source) => ObjectSaver.Build(source, Catalog, SaveTestSupport.Profile);
}
