#if ENGINE
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>A glTF animation saved as a package drives each node's slot with the track that names it.</summary>
[Collection(OfflineEngineCollection.Name)]
public class GltfAnimationEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 4;
    private const float Tolerance = 1e-5f;
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly float[] ClipFractions = [0f, 0.3f, 0.7f, 1f];
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void Each_track_of_the_clip_drives_the_slot_and_member_it_names()
    {
        var (_, package) = GltfFixtures.Write("gltf/animation_step_and_cubic", GltfCatalog, Profile);
        WithImported(package, root =>
        {
            var animator = root.GetComponentInChildren<Animator>();
            AnimX clip = animator.Clip.Asset.Data;
            Assert.Equal(3, clip.TrackCount);
            Assert.Equal(clip.TrackCount, animator.Fields.Count);
            foreach (float fraction in ClipFractions)
            {
                float seconds = fraction * (float)animator.ClipLength;
                _engine.Modify(() =>
                {
                    animator.Loop = false;
                    animator.Position = seconds;
                });
                _engine.Frames(SettleFrames);
                for (int track = 0; track < clip.TrackCount; track++)
                    Assert.Equal(Expected(clip[track], seconds), Actual(root, clip[track]), Comparer);
            }
        });
    }

    [Fact]
    public void A_stepped_track_holds_where_the_engine_would_interpolate_it()
    {
        var (_, package) = GltfFixtures.Write("gltf/animation_step_and_cubic", GltfCatalog, Profile);
        WithImported(package, root =>
        {
            var animator = root.GetComponentInChildren<Animator>();
            var stepped = (CurveFloat3AnimationTrack)Enumerable.Range(0, animator.Clip.Asset.Data.TrackCount).Select(index => animator.Clip.Asset.Data[index]).Single(track => track.Node == "Stepper" && track.Property == "Position");
            Assert.All(Enumerable.Range(0, stepped.FrameCount), index => Assert.Equal(KeyframeInterpolation.Hold, stepped.GetKeyframe(index).interpolation));
            float firstGap = stepped.GetKeyframe(1).time - stepped.GetKeyframe(0).time;
            float seconds = stepped.GetKeyframe(0).time + firstGap * 0.5f;
            _engine.Modify(() =>
            {
                animator.Loop = false;
                animator.Position = seconds;
            });
            _engine.Frames(SettleFrames);
            Assert.Equal(stepped.GetKeyframe(0).value, root.FindChild("Stepper", matchSubstring: false, ignoreCase: false, maxDepth: -1).LocalPosition, Comparer);
            Assert.NotEqual(MathX.Lerp(stepped.GetKeyframe(0).value, stepped.GetKeyframe(1).value, 0.5f), stepped.GetKeyframe(0).value, Comparer);
        });
    }

    [Fact]
    public void Each_morph_weight_track_drives_the_blendshape_weight_it_names()
    {
        string path = GltfFixtures.PathOf("gltf/animation_morph_weights");
        var (_, package) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, new GltfPackageOptions());
        var targets = Resonite.Assets.Gltf.GltfToAnimation.Convert(path, new Resonite.Assets.Gltf.GltfAnimationOptions { AnimationIndex = 0 }).Targets
            .Where(target => target.Path == Resonite.Assets.Gltf.GltfAnimationPath.Weights).ToList();
        Assert.NotEmpty(targets);
        WithImported(package, root =>
        {
            var animator = root.GetComponentInChildren<Animator>();
            AnimX clip = animator.Clip.Asset.Data;
            var moved = new HashSet<(string, int)>();
            foreach (float fraction in ClipFractions)
            {
                float seconds = fraction * (float)animator.ClipLength;
                _engine.Modify(() =>
                {
                    animator.Loop = false;
                    animator.Position = seconds;
                });
                _engine.Frames(SettleFrames);
                foreach (var target in targets)
                {
                    float expected = ((IAnimationTrack<float>)clip[target.TrackIndex]).Sample(seconds);
                    var renderer = root.FindChild(target.NodeName, matchSubstring: false, ignoreCase: false, maxDepth: -1).GetComponent<SkinnedMeshRenderer>();
                    float actual = renderer.BlendShapeWeights[target.MorphTargetIndex!.Value];
                    Assert.True(Math.Abs(expected - actual) <= Tolerance, $"at {seconds} s {target.NodeName} morph target {target.MorphTargetIndex} should be {expected} and is {actual}");
                    if (MathX.Abs(actual) > Tolerance)
                        moved.Add((target.NodeName, target.MorphTargetIndex!.Value));
                }
            }
            Assert.Equal(targets.Count, moved.Count);
        });
    }

    private static readonly IEqualityComparer<object> Comparer = new ValueComparer();

    private static object Expected(AnimationTrack track, float seconds) => track switch
    {
        IAnimationTrack<float3> vector => vector.Sample(seconds),
        IAnimationTrack<floatQ> rotation => rotation.Sample(seconds),
        _ => throw new NotSupportedException($"{track.GetType().Name} is not a Position, Rotation or Scale track"),
    };

    private static object Actual(Slot root, AnimationTrack track)
    {
        Slot slot = root.FindChild(track.Node, matchSubstring: false, ignoreCase: false, maxDepth: -1);
        return track.Property switch
        {
            "Position" => slot.LocalPosition,
            "Rotation" => slot.LocalRotation,
            "Scale" => slot.LocalScale,
            _ => throw new NotSupportedException(track.Property),
        };
    }

    private sealed class ValueComparer : IEqualityComparer<object>
    {
        public new bool Equals(object? first, object? second) => (first, second) switch
        {
            (float3 a, float3 b) => MathX.Distance(a, b) <= Tolerance,
            (floatQ a, floatQ b) => MathX.Abs(MathX.Dot(a, b)) >= 1f - Tolerance,
            _ => false,
        };

        public int GetHashCode(object value) => 0;
    }

    private void WithImported(string package, Action<Slot> check)
    {
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.ImportPackage(package);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            Assert.True(_engine.FramesUntil(() => animator.Clip.IsAssetAvailable && animator.ClipLength > 0, ClipLoadTimeout), "the Animator's clip did not load from the package");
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
