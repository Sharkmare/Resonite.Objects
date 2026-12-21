#if ENGINE
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using Resonite.Assets.Fbx;
using Resonite.Objects.Import.Fbx;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>An FBX file saved as a package gives each model a slot and drives it with the track that names it.</summary>
[Collection(OfflineEngineCollection.Name)]
public class FbxPackageEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 4;
    private const float Tolerance = 1e-5f;
    private static readonly float[] ClipFractions = [0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f];
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Resonite.Code.Catalogs.Catalog Catalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static string FixturePath(string name) => Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "fixtures", "fbx", name + ".fbx");

    [Fact]
    public void Each_model_slot_holds_the_engine_transform_the_library_gives_it()
    {
        string package = Save("scene_transforms");
        var scene = FbxSceneFile.Read(FixturePath("scene_transforms"));
        WithImported(package, root =>
        {
            foreach (FbxModel model in scene.Models)
            {
                Slot slot = root.FindChild(model.Name, matchSubstring: false, ignoreCase: false, maxDepth: -1);
                Assert.NotNull(slot);
                FbxEngineTransform expected = model.EngineTransform;
                Assert.True(MathX.Distance(new float3(expected.Position.X, expected.Position.Y, expected.Position.Z), slot.LocalPosition) <= Tolerance, $"{model.Name} position");
                Assert.True(MathX.Abs(MathX.Dot(new floatQ(expected.Rotation.X, expected.Rotation.Y, expected.Rotation.Z, expected.Rotation.W), slot.LocalRotation)) >= 1f - Tolerance, $"{model.Name} rotation");
                Assert.True(MathX.Distance(new float3(expected.Scale.X, expected.Scale.Y, expected.Scale.Z), slot.LocalScale) <= Tolerance, $"{model.Name} scale");
            }
        });
    }

    [Fact]
    public void Each_track_drives_the_slot_member_it_names_across_the_clip()
    {
        string package = Save("scene_animation");
        var conversion = FbxSceneFile.Read(FixturePath("scene_animation")).ConvertAnimation(new FbxAnimationOptions { AllowedLosses = [FbxSceneFile.BetweenKeyMotion] });
        WithImported(package, root =>
        {
            var animator = root.GetComponentInChildren<Animator>();
            AnimX clip = animator.Clip.Asset.Data;
            var seen = conversion.Targets.ToDictionary(target => target, _ => new List<object>());
            foreach (float fraction in ClipFractions)
            {
                float seconds = fraction * (float)animator.ClipLength;
                _engine.Modify(() =>
                {
                    animator.Loop = false;
                    animator.Position = seconds;
                });
                _engine.Frames(SettleFrames);
                foreach (FbxAnimationTarget target in conversion.Targets)
                {
                    Slot slot = root.FindChild(target.Model.Name, matchSubstring: false, ignoreCase: false, maxDepth: -1);
                    AnimationTrack track = clip[target.TrackIndex];
                    if (target.Property == FbxAnimationProperty.Rotation)
                    {
                        floatQ expected = ((IAnimationTrack<floatQ>)track).Sample(seconds);
                        Assert.True(MathX.Abs(MathX.Dot(expected, slot.LocalRotation)) >= 1f - Tolerance, $"at {seconds} s {target.Model.Name} rotation");
                        seen[target].Add(expected);
                    }
                    else
                    {
                        float3 expected = ((IAnimationTrack<float3>)track).Sample(seconds);
                        float3 actual = target.Property == FbxAnimationProperty.Scale ? slot.LocalScale : slot.LocalPosition;
                        Assert.True(MathX.Distance(expected, actual) <= Tolerance, $"at {seconds} s {target.Model.Name} {target.Property}");
                        seen[target].Add(expected);
                    }
                }
            }
            foreach (var (target, values) in seen)
                Assert.True(values.Distinct().Count() > 1, $"{target.Model.Name} {target.Property} never changes, so the check could not tell it from its resting value");
        });
    }

    [Fact]
    public void A_blendshape_track_drives_the_weight_of_its_channel()
    {
        string package = Save(FbxFixtures.AnimatedShapePath);
        var conversion = FbxSceneFile.Read(FbxFixtures.AnimatedShapePath).ConvertAnimation(new FbxAnimationOptions { AllowedLosses = [FbxSceneFile.BetweenKeyMotion] });
        var targets = conversion.Targets.Where(target => target.Property == FbxAnimationProperty.BlendShape).ToList();
        Assert.NotEmpty(targets);
        WithImported(package, root =>
        {
            var animator = root.GetComponentInChildren<Animator>();
            AnimX clip = animator.Clip.Asset.Data;
            var seen = targets.ToDictionary(target => target, _ => new HashSet<float>());
            foreach (float fraction in ClipFractions)
            {
                float seconds = fraction * (float)animator.ClipLength;
                _engine.Modify(() =>
                {
                    animator.Loop = false;
                    animator.Position = seconds;
                });
                _engine.Frames(SettleFrames);
                foreach (FbxAnimationTarget target in targets)
                {
                    var renderer = root.FindChild(target.Model.Name, matchSubstring: false, ignoreCase: false, maxDepth: -1).GetComponent<SkinnedMeshRenderer>();
                    float expected = ((IAnimationTrack<float>)clip[target.TrackIndex]).Sample(seconds);
                    float actual = renderer.BlendShapeWeights[target.BlendShapeIndex!.Value];
                    Assert.True(Math.Abs(expected - actual) <= Tolerance, $"at {seconds} s {target.Model.Name} blendshape {target.BlendShapeIndex} should be {expected} and is {actual}");
                    seen[target].Add(expected);
                }
            }
            foreach (var (target, values) in seen)
                Assert.True(values.Count > 1, $"blendshape {target.BlendShapeIndex} never changes, so the check could not tell it from its resting value");
        });
    }

    private static string Save(string fixtureOrPath)
    {
        string package = Path.Combine(Path.GetTempPath(), $"fbx_package_{Guid.NewGuid():N}.resonitepackage");
        FbxPackageWriter.Write(File.Exists(fixtureOrPath) ? fixtureOrPath : FixturePath(fixtureOrPath), package, Catalog, Profile,
            new FbxPackageOptions { LeaveOut = new HashSet<string> { FbxLeaveOut.Materials }, AnimationLosses = [FbxSceneFile.BetweenKeyMotion] });
        return package;
    }

    private void WithImported(string package, Action<Slot> check)
    {
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.ImportPackage(package);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            if (animator is not null)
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
