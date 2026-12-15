#if ENGINE
using Elements.Core;
using FrooxEngine;
using Resonite.Assets.Animations;
using Animation = Resonite.Assets.Animations.Animation;
using Resonite.Assets.Values;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using Xunit.Abstractions;
using static Resonite.Objects.Tests.SaveTestSupport;
using LayerCatalog = Resonite.Code.Catalogs.Catalog;
using NumericQuaternion = System.Numerics.Quaternion;

namespace Resonite.Objects.EngineTests;

// Lag and error of one rotation channel blended by an override mapper, held to bounds: a change of clip time and weight
// reaches the bone within one update, and the bone stays within float noise of the blend computed from the clips, both
// when the inputs are set and while the clips play. The error bound is three orders of magnitude above what the engine
// shows (about 0.00001 degrees) and far below a visible error, so a lagging or misblending writer fails it.
[Collection(OfflineEngineCollection.Name)]
public class LayerMeasurementEngineTests(OfflineEngineFixture fixture, ITestOutputHelper log)
{
    private const int MaxFrames = 8;
    private const int FramesAllowed = 1;
    private const float SettledDegrees = 0.001f;
    private const float ErrorBoundDegrees = 0.001f;
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly LayerCatalog Catalog = LayerCatalog.Load(LayerFixtures.Catalog);
    private static readonly float[] Weights = [0f, 0.1f, 0.25f, 0.5f, 0.75f, 0.9f, 1f];
    private static readonly float[] Angles = [5f, 45f, 90f, 135f, 170f];
    private static readonly (float X, float Y, float Z)[] Axes = [(1, 0, 0), (0, 1, 0), (0, 0, 1), (1, 1, 0), (1, -2, 3)];
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void An_override_settles_in_one_update_within_float_noise()
    {
        // key k of both clips sits at time k: the base gives the value below, the layer the pose
        var cases = (from axis in Axes from angle in Angles select (axis, angle)).ToList();
        var below = new CurveTrack<FloatQ> { Node = "Joint", Property = "Rotation", SharedInterpolation = KeyframeInterpolation.Linear };
        var layer = new CurveTrack<FloatQ> { Node = "Joint", Property = "Rotation", SharedInterpolation = KeyframeInterpolation.Linear };
        for (int index = 0; index < cases.Count; index++)
        {
            var (axis, angle) = cases[index];
            below.Insert(index, LayerFixtures.AxisAngle(axis.Z + 0.5f, axis.X, axis.Y + 0.25f, 30f + index * 7 % 120));
            layer.Insert(index, LayerFixtures.AxisAngle(axis.X, axis.Y, axis.Z, angle));
        }
        var stack = new LayerStack("Measured Joint", "Joint", [
                new RigBone("Parent", null, new Float3(0, 1, 0), LayerFixtures.AxisAngle(1, 1, 1, 40), new Float3(1.5f, 1.5f, 1.5f)),
                new RigBone("Joint", "Parent", new Float3(0, 0.3f, 0), RigBone.Identity, RigBone.One)],
            Clip("Below", below, cases.Count - 1), [new AnimationLayer("Layer", LayerBlend.Override, Clip("Layer", layer, cases.Count - 1), 0f)]);

        string package = TempPath(ObjectSaver.PackageExtension);
        LayerStackPackageWriter.Write(stack, package, Catalog, Profile);
        Slot root = _engine.ImportPackage(package);
        try
        {
            var animators = root.GetComponentsInChildren<Animator>();
            Assert.True(_engine.FramesUntil(() => animators.All(animator => animator.Clip.IsAssetAvailable && animator.ClipLength == cases.Count - 1), ClipLoadTimeout));
            var weight = root.GetComponentsInChildren<DynamicValueVariable<float>>().Single();
            Slot joint = root.FindChild(LayerStackText.SkeletonSlot).FindChild("Joint", matchSubstring: false, ignoreCase: false, maxDepth: -1);
            var framesNeeded = new int[MaxFrames + 2];
            float worstSettled = 0f;
            int measured = 0;
            for (int index = 0; index < cases.Count; index++)
                foreach (float w in Weights)
                {
                    var expected = NumericQuaternion.Slerp(LayerFixtures.ToQuaternion(below.Keyframes[index].Value), LayerFixtures.ToQuaternion(layer.Keyframes[index].Value), w);
                    _engine.Modify(() =>
                    {
                        foreach (var animator in animators)
                        {
                            animator.Loop = false;
                            animator.Position = index;
                        }
                        weight.Value.Value = w;
                    });
                    int frames = 0;
                    while (Degrees(joint.LocalRotation, expected) > SettledDegrees && frames <= MaxFrames)
                    {
                        _engine.Frame();
                        frames++;
                    }
                    framesNeeded[Math.Min(frames, MaxFrames + 1)]++;
                    _engine.Frames(MaxFrames);
                    worstSettled = MathF.Max(worstSettled, Degrees(joint.LocalRotation, expected));
                    measured++;
                }
            string histogram = string.Join(", ", framesNeeded.Select((count, frames) => (count, frames)).Where(entry => entry.count > 0)
                .Select(entry => entry.frames > MaxFrames ? $"never: {entry.count}" : $"{entry.frames} frames: {entry.count}"));
            log.WriteLine($"Override: {measured} cases ({cases.Count} rotations x {Weights.Length} weights, parent turned 40 degrees, scale 1.5). " +
                $"Frames from a change to within {SettledDegrees} degrees: {histogram}. Worst error after settling: {worstSettled:0.0000000} degrees.");
            Assert.Equal(cases.Count * Weights.Length, measured);
            Assert.Equal(measured, framesNeeded.Take(FramesAllowed + 1).Sum());
            Assert.True(worstSettled <= ErrorBoundDegrees, $"worst error after settling {worstSettled} degrees");
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }

    // While a clip plays: every update, the bone is held to the blend computed for that update's own clip time, and for
    // the times of the updates before it, to find how many updates the bone trails the animation. The layer's rotation
    // sweeps from 0 to 180 degrees about a slanted axis (keys every 15 degrees, then 179, 179.9 and 180), the value below
    // turns about another axis, and the inputs are sampled from the engine's own loaded clips.
    [Theory]
    [InlineData(0f)]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(0.75f)]
    [InlineData(1f)]
    public void An_override_while_playing_holds_each_updates_own_blend(float layerWeight)
    {
        const float SecondsPerKey = 0.25f;
        const int TrailingUpdatesChecked = 3;
        float[] angles = [.. Enumerable.Range(0, 12).Select(step => step * 15f), 179f, 179.9f, 180f];
        var below = new CurveTrack<FloatQ> { Node = "Joint", Property = "Rotation", SharedInterpolation = KeyframeInterpolation.Linear };
        var layer = new CurveTrack<FloatQ> { Node = "Joint", Property = "Rotation", SharedInterpolation = KeyframeInterpolation.Linear };
        for (int key = 0; key < angles.Length; key++)
        {
            below.Insert(key * SecondsPerKey, LayerFixtures.AxisAngle(0.3f, 1, 0.2f, 20f + key * 9f));
            layer.Insert(key * SecondsPerKey, LayerFixtures.AxisAngle(1, -2, 3, angles[key]));
        }
        float duration = (angles.Length - 1) * SecondsPerKey;
        var stack = new LayerStack("Measured Joint", "Joint", [
                new RigBone("Parent", null, new Float3(0, 1, 0), LayerFixtures.AxisAngle(1, 1, 1, 40), new Float3(1.5f, 1.5f, 1.5f)),
                new RigBone("Joint", "Parent", new Float3(0, 0.3f, 0), RigBone.Identity, RigBone.One)],
            Clip("Below", below, duration), [new AnimationLayer("Layer", LayerBlend.Override, Clip("Layer", layer, duration), layerWeight)]);

        string package = TempPath(ObjectSaver.PackageExtension);
        LayerStackPackageWriter.Write(stack, package, Catalog, Profile);
        Slot root = _engine.ImportPackage(package);
        try
        {
            var animators = root.GetComponentsInChildren<Animator>();
            Assert.True(_engine.FramesUntil(() => animators.All(animator => animator.Clip.IsAssetAvailable && animator.ClipLength == duration), ClipLoadTimeout));
            Animator baseAnimator = animators.Single(animator => animator.Slot.Name == "Base Layer");
            Animator layerAnimator = animators.Single(animator => animator != baseAnimator);
            var belowTrack = (Elements.Assets.IAnimationTrack<floatQ>)baseAnimator.Clip.Asset.Data[0];
            var layerTrack = (Elements.Assets.IAnimationTrack<floatQ>)layerAnimator.Clip.Asset.Data[0];
            NumericQuaternion Expected(float time) => NumericQuaternion.Slerp(ToNumeric(belowTrack.Sample(time)), ToNumeric(layerTrack.Sample(time)), layerWeight);
            Slot joint = root.FindChild(LayerStackText.SkeletonSlot).FindChild("Joint", matchSubstring: false, ignoreCase: false, maxDepth: -1);
            _engine.Modify(() =>
            {
                foreach (var animator in animators)
                {
                    animator.Loop = false;
                    animator.Position = 0f;
                    animator.Play();
                }
            });

            var times = new List<float>();
            var trailing = new int[TrailingUpdatesChecked + 1];
            float worstAtOwnTime = 0f, worstAtBestLag = 0f, worstNear180 = 0f;
            int updates = 0;
            while (baseAnimator.Position < duration)
            {
                _engine.Frame();
                times.Add(baseAnimator.Position);
                updates++;
                float now = times[^1];
                var errors = Enumerable.Range(0, Math.Min(TrailingUpdatesChecked, times.Count - 1) + 1).Select(lag => Degrees(joint.LocalRotation, Expected(times[^(lag + 1)]))).ToArray();
                int best = Array.IndexOf(errors, errors.Min());
                // a stretch where the blend does not change matches at every lag: count it as no lag
                if (errors[0] <= errors.Min() + 1e-6f)
                    best = 0;
                trailing[best]++;
                worstAtOwnTime = MathF.Max(worstAtOwnTime, errors[0]);
                worstAtBestLag = MathF.Max(worstAtBestLag, errors[best]);
                if (now >= (angles.Length - 4) * SecondsPerKey)
                    worstNear180 = MathF.Max(worstNear180, errors[best]);
            }
            string lags = string.Join(", ", trailing.Select((count, lag) => (count, lag)).Where(entry => entry.count > 0).Select(entry => $"{entry.lag} behind: {entry.count}"));
            log.WriteLine($"Override at weight {layerWeight}: {updates} updates over {duration} s. Updates the bone trails: {lags}. " +
                $"Worst error against its own update's time {worstAtOwnTime:0.000000} degrees, at the best lag {worstAtBestLag:0.000000}, " +
                $"near 180 degrees (165 to 180) {worstNear180:0.000000}.");
            Assert.True(updates > 0);
            Assert.Equal(updates, trailing[0]);
            Assert.True(worstAtOwnTime <= ErrorBoundDegrees, $"worst error against its own update's time {worstAtOwnTime} degrees");
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }

    private static NumericQuaternion ToNumeric(floatQ value) => new(value.x, value.y, value.z, value.w);

    private static Animation Clip(string name, AnimationTrack track, float duration)
    {
        var clip = new Animation { Name = name, GlobalDuration = duration };
        clip.Tracks.Add(track);
        return clip;
    }

    // The angle of the rotation between the two, in double: 2 atan2(|vector part|, |w|) of conj(expected) * actual,
    // which resolves differences far below what acos of a float dot product can.
    private static float Degrees(floatQ actual, NumericQuaternion expected)
    {
        double ax = actual.x, ay = actual.y, az = actual.z, aw = actual.w, ex = -expected.X, ey = -expected.Y, ez = -expected.Z, ew = expected.W;
        double actualLength = Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw), expectedLength = Math.Sqrt(ex * ex + ey * ey + ez * ez + ew * ew);
        double w = ew * aw - ex * ax - ey * ay - ez * az;
        double x = ew * ax + ex * aw + ey * az - ez * ay;
        double y = ew * ay - ex * az + ey * aw + ez * ax;
        double z = ew * az + ex * ay - ey * ax + ez * aw;
        double vector = Math.Sqrt(x * x + y * y + z * z) / (actualLength * expectedLength);
        return (float)(2.0 * Math.Atan2(vector, Math.Abs(w) / (actualLength * expectedLength)) * 180.0 / Math.PI);
    }
}
#endif
