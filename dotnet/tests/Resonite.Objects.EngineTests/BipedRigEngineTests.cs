#if ENGINE
using System.Text.Json;
using System.Text.Json.Nodes;
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using Resonite.Objects.Avatars.BoneMapping;
using Resonite.Objects.Tests;

namespace Resonite.Objects.EngineTests;

/// <summary>The engine's BipedRig.ClassifyBiped on a skeleton built as slots, called as ModelImporter.GenerateRigBones calls it on a raw hierarchy (a skeleton file has no skin for the other path).</summary>
[Collection(OfflineEngineCollection.Name)]
public class BipedRigEngineTests(OfflineEngineFixture fixture)
{
    /// <summary>A folder of NAME.skeleton.json files. When set, the corpus test writes engine/NAME.engine.json beside them.</summary>
    private const string CorpusVariable = "RESONITE_BONE_CORPUS";
    private const string NoInverseKinematicsMarker = "<NoIK>";
    private readonly OfflineEngine _engine = fixture.Engine;

    private sealed record EngineResult(bool IsBiped, Dictionary<BodyNode, int> Bones, List<BodyNode> Missing);

    [Fact]
    public void The_engine_classifies_a_skeleton_named_in_its_own_words()
    {
        NeutralSkeleton fixture = NeutralSkeleton.Build("named", new NeutralSkeletonOptions());
        EngineResult result = Classify(fixture.Skeleton);
        Assert.True(result.IsBiped, $"missing: {string.Join(", ", result.Missing)}");
        foreach (BipedBone bone in BipedBones.Required)
            Assert.Equal(fixture.Truth[bone], result.Bones[(BodyNode)(int)bone]);
    }

    [Fact]
    public void The_engine_does_not_classify_the_same_skeleton_unnamed()
    {
        NeutralSkeleton fixture = NeutralSkeleton.Build("unnamed", new NeutralSkeletonOptions { Naming = NamingStyle.Unnamed });
        Assert.False(Classify(fixture.Skeleton).IsBiped);
        Assert.Equal(fixture.Truth.Count, Score(fixture, BipedMapper.Map(fixture.Skeleton)));
    }

    [Fact]
    public void The_engine_baseline_is_written_for_the_corpus()
    {
        string? corpus = Environment.GetEnvironmentVariable(CorpusVariable);
        if (string.IsNullOrEmpty(corpus))
            return;   // the corpus lives outside the repository; score_mapping.py names this variable when no baseline is there
        string engineDirectory = Path.Combine(corpus, "engine");
        Directory.CreateDirectory(engineDirectory);
        string[] skeletons = Directory.GetFiles(corpus, "*.skeleton.json").Order().ToArray();
        Assert.NotEmpty(skeletons);
        foreach (string path in skeletons)
        {
            Skeleton skeleton = BoneMappingJson.ReadSkeleton(File.ReadAllText(path));
            EngineResult result = Classify(skeleton);
            string label = Path.GetFileName(path)[..^".skeleton.json".Length];
            File.WriteAllText(Path.Combine(engineDirectory, label + ".engine.json"), Write(skeleton, result));
        }
    }

    private EngineResult Classify(Skeleton skeleton)
    {
        EngineResult result = null!;
        _engine.Modify(() =>
        {
            Slot model = _engine.World.RootSlot.AddSlot("Model");
            var slots = new Slot[skeleton.Count];
            var slotIndex = new Dictionary<Slot, int>();
            void Build(int node, Slot parent)
            {
                slots[node] = parent.AddSlot(skeleton.Nodes[node].Name);
                slotIndex[slots[node]] = node;
                foreach (int child in skeleton.Children[node])
                    Build(child, slots[node]);
            }
            for (int node = 0; node < skeleton.Count; node++)
                if (skeleton.Parent(node) < 0)
                    Build(node, model);
            // top down, so a child's global position is set after its parent has moved
            foreach (int node in Enumerable.Range(0, skeleton.Count).OrderBy(node => skeleton.Depth[node]))
            {
                System.Numerics.Vector3 position = skeleton.WorldPositions[node];
                slots[node].GlobalPosition = new float3(position.X, position.Y, position.Z);
            }

            BoneNode hierarchy = model.SlotHierarchyToBoneHiearchy(slot => slot.Name != null
                && slot.Name.IndexOf(NoInverseKinematicsMarker, StringComparison.InvariantCultureIgnoreCase) < 0);
            hierarchy.CollapseBonesAtSamePosition();
            var missing = new List<BodyNode>();
            BipedRig rig = BipedRig.ClassifyBiped(model, hierarchy, keepInvalid: false, missing);
            var bones = new Dictionary<BodyNode, int>();
            if (rig != null)
                foreach (KeyValuePair<BodyNode, Slot> entry in (IEnumerable<KeyValuePair<BodyNode, Slot>>)rig.Bones)
                    if (entry.Value != null && slotIndex.TryGetValue(entry.Value, out int node))
                        bones[entry.Key] = node;
            result = new EngineResult(rig != null, bones, missing);
            model.Destroy();
        });
        return result;
    }

    private static int Score(NeutralSkeleton fixture, BipedMapping mapping) =>
        fixture.Truth.Count(entry => mapping.NodeOf(entry.Key) == entry.Value);

    private static string Write(Skeleton skeleton, EngineResult result)
    {
        var bones = new JsonObject();
        foreach ((BodyNode bone, int node) in result.Bones.OrderBy(entry => entry.Key))
            bones[bone.ToString()] = new JsonObject { ["node"] = node, ["name"] = skeleton.Nodes[node].Name };
        var root = new JsonObject
        {
            ["skeleton"] = skeleton.Name,
            ["biped"] = result.IsBiped,
            ["bones"] = bones,
            ["missing"] = new JsonArray(result.Missing.Select(bone => (JsonNode)JsonValue.Create(bone.ToString())).ToArray()),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
#endif
