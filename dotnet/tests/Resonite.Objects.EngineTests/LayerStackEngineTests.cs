#if ENGINE
using Elements.Core;
using FrooxEngine;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using Xunit.Abstractions;
using static Resonite.Objects.Tests.SaveTestSupport;
using LayerCatalog = Resonite.Code.Catalogs.Catalog;
using NumericQuaternion = System.Numerics.Quaternion;
using NumericVector = System.Numerics.Vector3;

namespace Resonite.Objects.EngineTests;

// The layer stack written as a package, imported into the offline engine with its AnimX clips, and posed: every bone's
// local transform is read after frames run and held to the pose LayerFixtures computes from the clips. What plays the
// clips and moves the weights is behaviour; here the test does it, as Resonite.Code will, by setting each Animator's
// position and writing the weight variables.
[Collection(OfflineEngineCollection.Name)]
public class LayerStackEngineTests(OfflineEngineFixture fixture, ITestOutputHelper log)
{
    private const int SettleFrames = 6;
    private const float AngleToleranceDegrees = 0.01f;
    private const float LengthTolerance = 1e-5f;
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly LayerCatalog Catalog = LayerCatalog.Load(LayerFixtures.Catalog);
    private readonly OfflineEngine _engine = fixture.Engine;

    // clip time, then the weights of Reach and of Brace (over Reach on the shoulder)
    public static TheoryData<float, float, float> Scenarios() => new()
    {
        { 0f, 1f, 0f },
        { 1f, 1f, 0f },
        { 1f, 0.35f, 0f },
        { 0f, 0f, 0f },
        { 1f, 1f, 1f },
        { 1f, 0.5f, 0.7f },
    };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Every_bone_holds_the_blend_of_its_layers(float time, float reach, float brace)
    {
        var stack = LayerFixtures.Stack();
        WithImported(Write(stack), root =>
        {
            Pose(root, time, reach, brace);
            var differences = Differences(root, LayerFixtures.ExpectedPose(stack, time, [reach, brace]));
            Assert.True(differences.Count == 0, string.Join("\n", differences));
        });
    }

    [Fact]
    public void A_bone_left_to_the_rig_keeps_its_rest_transform_and_no_driver()
    {
        WithImported(Write(LayerFixtures.Stack()), root =>
        {
            Pose(root, 1f, 1f, 1f);
            Slot wrist = Bone(root, "Wrist");
            Assert.False(wrist.Position_Field.IsDriven);   // no clip animates the wrist's position
            Assert.Equal(new float3(0, 0.25f, 0), wrist.LocalPosition);
        });
    }

    [Fact]
    public void The_pose_settles_within_the_frames_the_tests_wait()
    {
        var stack = LayerFixtures.Stack();
        WithImported(Write(stack), root =>
        {
            Pose(root, 0f, 0f, 0f);
            var expected = LayerFixtures.ExpectedPose(stack, 1f, [1f, 1f]);
            SetInputs(root, 1f, 1f, 1f);
            int frames = 0;
            while (Differences(root, expected).Count > 0 && frames < SettleFrames)
            {
                _engine.Frame();
                frames++;
            }
            log.WriteLine($"frames from a change of clip time and every weight to the settled pose: {frames}");
            Assert.Empty(Differences(root, expected));
        });
    }

    [Fact]
    public void A_write_to_a_driven_bone_leaves_the_layer_weight_alone()
    {
        WithImported(Write(LayerFixtures.Stack()), root =>
        {
            Pose(root, 1f, 1f, 0.5f);
            _engine.Modify(() => Bone(root, "Wrist").LocalRotation = floatQ.Identity);
            _engine.Frames(SettleFrames);
            Assert.Equal(0.5f, Weight(root, "BraceWeight").Value.Value);
        });
    }

    // Mutations: each writes a stack or text with one known fault and must be caught by the same comparison.

    [Fact]
    public void Mutation_a_mask_that_leaks_is_caught()
    {
        var stack = LayerFixtures.Stack();
        var leaking = LayerFixtures.Stack(reachMask: new Dictionary<string, float>(LayerFixtures.ReachMask) { ["Wrist"] = 1f });
        WithImported(Write(leaking), root =>
        {
            Pose(root, 1f, 1f, 0f);
            Assert.Contains(Differences(root, LayerFixtures.ExpectedPose(stack, 1f, [1f, 0f])), difference => difference.StartsWith("Wrist.Rotation", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Mutation_layers_composed_in_the_wrong_order_are_caught()
    {
        var stack = LayerFixtures.Stack();
        WithImported(Write(stack with { Layers = stack.Layers.Reverse().ToList() }), root =>
        {
            Pose(root, 1f, 0.6f, 0.6f);   // the reversed stack's weights in its own order: Brace, then Reach
            Assert.Contains(Differences(root, LayerFixtures.ExpectedPose(stack, 1f, [0.6f, 0.6f])), difference => difference.StartsWith("Shoulder.Rotation", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Mutation_a_mask_weight_left_out_is_caught()
    {
        var stack = LayerFixtures.Stack();
        WithImported(Write(stack, text => ReplaceOnce(text, "override_0_1_rotation { Source = @weight_0.Value; SourceMin = 0; SourceMax = 2;", "override_0_1_rotation { Source = @weight_0.Value; SourceMin = 0; SourceMax = 1;")), root =>
        {
            Pose(root, 1f, 0.8f, 0f);
            Assert.Contains(Differences(root, LayerFixtures.ExpectedPose(stack, 1f, [0.8f, 0f])), difference => difference.StartsWith("Elbow.Rotation", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Mutation_reverse_mapping_left_on_is_caught()
    {
        WithImported(Write(LayerFixtures.Stack(), text => ReplaceInLine(text, "override_1_2_rotation", "AllowReverseMapping = false", "AllowReverseMapping = true")), root =>
        {
            Pose(root, 1f, 1f, 0.5f);
            _engine.Modify(() => Bone(root, "Wrist").LocalRotation = floatQ.Identity);
            _engine.Frames(SettleFrames);
            Assert.NotEqual(0.5f, Weight(root, "BraceWeight").Value.Value);
        });
    }

    private void Pose(Slot root, float time, float reach, float brace)
    {
        SetInputs(root, time, reach, brace);
        _engine.Frames(SettleFrames);
    }

    private void SetInputs(Slot root, float time, float reach, float brace) => _engine.Modify(() =>
    {
        foreach (var animator in root.GetComponentsInChildren<Animator>())
        {
            animator.Loop = false;   // looping, the end of a clip is its start again (SyncPlayback.ProcessRawPosition)
            animator.Position = time;
        }
        Weight(root, "ReachWeight").Value.Value = reach;
        Weight(root, "BraceWeight").Value.Value = brace;
    });

    private static DynamicValueVariable<float> Weight(Slot root, string name) =>
        root.GetComponentsInChildren<DynamicValueVariable<float>>().Single(variable => variable.VariableName.Value == $"{LayerFixtures.Space}/{name}");

    private static Slot Bone(Slot root, string name) => root.FindChild(LayerStackText.SkeletonSlot).FindChild(name, matchSubstring: false, ignoreCase: false, maxDepth: -1);

    private static List<string> Differences(Slot root, Dictionary<string, (NumericVector Position, NumericQuaternion Rotation, NumericVector Scale)> expected)
    {
        var differences = new List<string>();
        foreach (var (name, pose) in expected)
        {
            Slot bone = Bone(root, name);
            var rotation = new NumericQuaternion(bone.LocalRotation.x, bone.LocalRotation.y, bone.LocalRotation.z, bone.LocalRotation.w);
            float angle = 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(NumericQuaternion.Dot(NumericQuaternion.Normalize(rotation), NumericQuaternion.Normalize(pose.Rotation))))) * 180f / MathF.PI;
            if (angle > AngleToleranceDegrees)
                differences.Add($"{name}.Rotation: off by {angle:0.####} degrees, engine {bone.LocalRotation}, expected {pose.Rotation}");
            Check(differences, $"{name}.Position", bone.LocalPosition, pose.Position);
            Check(differences, $"{name}.Scale", bone.LocalScale, pose.Scale);
        }
        return differences;
    }

    private static void Check(List<string> differences, string channel, float3 actual, NumericVector expected)
    {
        float distance = NumericVector.Distance(new NumericVector(actual.x, actual.y, actual.z), expected);
        if (distance > LengthTolerance)
            differences.Add($"{channel}: off by {distance:0.######}, engine {actual}, expected {expected}");
    }

    private static string Write(LayerStack stack, Func<string, string>? edit = null)
    {
        string path = TempPath(ObjectSaver.PackageExtension);
        if (edit is null)
        {
            LayerStackPackageWriter.Write(stack, path, Catalog, Profile);
            return path;
        }
        // the writer's own steps, with the text edited between writing it and saving it
        using var package = Resonite.Assets.Packages.ResonitePackageWriter.Create(path);
        var urls = new Dictionary<Resonite.Assets.Animations.Animation, string>(ReferenceEqualityComparer.Instance);
        string text = edit(LayerStackText.Write(stack, clip => urls.TryGetValue(clip, out string? url) ? url
            : urls[clip] = Resonite.Assets.Packages.PackageLayout.AssetUrl(package.WriteAsset(Resonite.Assets.Animations.AnimXFormat.ToArray(clip)))));
        var outcome = ObjectSaver.Build(text, Catalog, Profile);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        package.WriteMainObject(outcome.Tree!, stack.Name);
        return path;
    }

    private static string ReplaceOnce(string text, string anchor, string replacement)
    {
        int first = text.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(first >= 0 && text.IndexOf(anchor, first + 1, StringComparison.Ordinal) < 0, $"the mutation's anchor must occur once: {anchor}");
        return text[..first] + replacement + text[(first + anchor.Length)..];
    }

    // Replaces `from` with `to` inside the one line that holds `line`.
    private static string ReplaceInLine(string text, string line, string from, string to)
    {
        var lines = text.Split('\n');
        int index = Array.FindIndex(lines, candidate => candidate.Contains(line + " {", StringComparison.Ordinal));
        Assert.True(index >= 0, $"no line declares {line}");
        lines[index] = ReplaceOnce(lines[index], from, to);
        return string.Join('\n', lines);
    }

    private void WithImported(string package, Action<Slot> check)
    {
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.ImportPackage(package);
        try
        {
            var animators = root.GetComponentsInChildren<Animator>();
            Assert.NotEmpty(animators);
            // an Animator takes its clip's length on its next update after the asset arrives, and a position set before
            // that is clamped to 0 (SyncPlayback.Position)
            Assert.True(_engine.FramesUntil(() => animators.All(animator => animator.Clip.IsAssetAvailable && animator.ClipLength == LayerFixtures.ClipSeconds), ClipLoadTimeout),
                "the Animators' clips did not load from the package");
            check(root);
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
#endif
