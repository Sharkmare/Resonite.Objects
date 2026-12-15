using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Objects.Particles;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>Linked into the engine tests too, so both suites read the same catalog and packages.</summary>
internal static class ParticleFixtures
{
    public static string CatalogPath => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "particle-catalog.json");

    public static Catalog Catalog { get; } = Catalog.Load(CatalogPath);

    public static TheoryData<string> PresetNames()
    {
        var names = new TheoryData<string>();
        foreach (string name in ParticlePresets.All.Keys)
            names.Add(name);
        return names;
    }

    /// <summary>Writes the effect to a temporary package, runs the check on its result and path, then deletes it.</summary>
    public static void WithPackage(ParticleEffect effect, Action<ParticleWriteResult, string> check)
    {
        string path = SaveTestSupport.TempPath(ObjectSaver.PackageExtension);
        try
        {
            check(ParticleEffectWriter.Write(effect, path, Catalog, SaveTestSupport.Profile), path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static Resonite.Assets.DataTrees.DataTreeDictionary MainTree(string packagePath)
    {
        using var package = ResonitePackage.Open(packagePath);
        return package.ReadMainTree();
    }

    /// <summary>A copy of the effect with its modules changed.</summary>
    public static ParticleEffect WithModules(this ParticleEffect effect, Func<List<ParticleComponent>, IEnumerable<ParticleComponent>> change) =>
        effect with { Modules = [.. change([.. effect.Modules])] };
}
