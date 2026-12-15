#if ENGINE
using Elements.Core;
using FrooxEngine;
using Resonite.Assets.DataTrees;
using DataTreeDictionary = Resonite.Assets.DataTrees.DataTreeDictionary;
using DataTreeValue = Resonite.Assets.DataTrees.DataTreeValue;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>One offline engine for the whole run: the engine is a process-wide singleton (Engine.Current).</summary>
public sealed class OfflineEngineFixture
{
    internal OfflineEngine Engine { get; } = OfflineEngine.Start(Path.Combine(AppContext.BaseDirectory, "engine-work"));
}

[CollectionDefinition(Name)]
public sealed class OfflineEngineCollection : ICollectionFixture<OfflineEngineFixture>
{
    public const string Name = "Offline engine";
}

[Collection(OfflineEngineCollection.Name)]
public class EngineLoadTests(OfflineEngineFixture fixture)
{
    // a ValueCopy copies when its source changes and a procedural mesh builds on a worker: a few frames settle both
    private const int SettleFrames = 10;
    private readonly OfflineEngine _engine = fixture.Engine;

    public static TheoryData<string> Examples()
    {
        var examples = new TheoryData<string>();
        foreach (string path in Directory.GetFiles(Path.Combine(RepositoryPaths.Root, "examples"), "*.rcode").Order())
            examples.Add(Path.GetFileName(path));
        return examples;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Engine_builds_each_example_as_its_record_says(string example)
    {
        DataTreeDictionary record = Save(File.ReadAllText(RepositoryPaths.Example(example)));
        WithLoaded(record, root =>
        {
            var comparison = RecordComparison.Compare(record, root);
            Assert.True(comparison.Differences.Count == 0, string.Join("\n", comparison.Differences));
            Assert.True(comparison.SlotCount > 0 && comparison.ComponentCount > 0, "nothing was compared");
        });
    }

    [Fact]
    public void A_value_copy_runs_in_the_engine()
    {
        DataTreeDictionary record = Save(File.ReadAllText(RepositoryPaths.Example("value_copy.rcode")));
        WithLoaded(record, root =>
        {
            Assert.Equal(new float3(1, 2, 3), root.LocalPosition);
            Slot counter = root.FindChild("Counter");
            var fields = counter.GetComponents<ValueField<int>>().OrderBy(field => (ulong)field.ReferenceID).ToList();
            Assert.Equal(5, fields[1].Value.Value);

            _engine.Modify(() => fields[0].Value.Value = 9);
            _engine.Frames(SettleFrames);
            Assert.Equal(9, fields[1].Value.Value);
        });
    }

    [Fact]
    public void The_engine_reads_the_crate_values_as_written()
    {
        DataTreeDictionary record = Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));
        WithLoaded(record, root =>
        {
            Assert.Equal("supply crate", root.Tag);
            Assert.Equal(new float3(0, 0.5f, 0), root.LocalPosition);
            Assert.True(MathX.Approximately(root.LocalRotation.EulerAngles, new float3(0, 45, 0), 0.001f), $"rotation {root.LocalRotation.EulerAngles}");
            var paint = root.GetComponent<PBS_Metallic>();
            Assert.Equal(new colorX(0.6f, 0.4f, 0.2f, 1f, Renderite.Shared.ColorProfile.sRGB), paint.AlbedoColor.Value);
            Assert.Equal(0.1f, paint.Metallic.Value);
            Assert.Same(root.GetComponent<BoxMesh>(), root.GetComponent<MeshRenderer>().Mesh.Target);
            Assert.Equal(ColliderType.Static, root.GetComponent<BoxCollider>().Type.Value);
            Assert.Equal(new float3(1, 1, 1), root.GetComponent<BoxMesh>().Size.Value);
            Assert.False(root.FindChild("Lid").GetComponent<ValueField<bool>>().Value.Value);
        });
    }

    [Fact]
    public void The_comparison_reports_a_reference_the_engine_did_not_resolve_as_saved()
    {
        DataTreeDictionary record = Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));
        // the renderer's Mesh pointed at the material: the engine cannot hold a material in a mesh reference
        var crate = Object(record);
        string materialId = (string)((DataTreeValue)ComponentOfType(record, crate, "[FrooxEngine]FrooxEngine.PBS_Metallic")["ID"]).Value!;
        var renderer = ComponentOfType(record, crate, "[FrooxEngine]FrooxEngine.MeshRenderer");
        var mesh = (DataTreeDictionary)renderer["Mesh"];
        mesh.Children["Data"] = new DataTreeValue(materialId);
        WithLoaded(record, root =>
        {
            var comparison = RecordComparison.Compare(record, root);
            Assert.Contains(comparison.Differences, difference => difference.Contains(".Mesh:", StringComparison.Ordinal));
        }, expectCleanLog: false);
    }

    private void WithLoaded(DataTreeDictionary record, Action<Slot> check, bool expectCleanLog = true)
    {
        string package = TempPath(ObjectSaver.PackageExtension);
        ObjectSaver.Write(record, "Engine Test", package);
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.LoadPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            check(root);
            if (expectCleanLog)
                Assert.Equal(Array.Empty<string>(), _engine.SwallowedExceptions.Skip(swallowedBefore).ToArray());
            Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }
}
#else
namespace Resonite.Objects.EngineTests;

public class EngineLoadTests
{
    [Fact(Skip = "No Resonite install found; set RESONITE_DIR to its folder and rebuild.")]
    public void Engine_load() { }
}
#endif
