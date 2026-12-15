using System.Numerics;
using Resonite.Assets.Animations;
using Resonite.Assets.Values;
using Resonite.Objects.AnimationLayers;

namespace Resonite.Objects.Tests;

// A neutral three-bone arm and clips made here, and the pose a layer stack must give, computed from the clips with
// System.Numerics, apart from anything the writer or the engine computes.
internal static class LayerFixtures
{
    public const string Space = "Arm";
    public const float ClipSeconds = 1f;

    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "animation-layers-catalog.json");

    // The shoulder is turned at rest, so a blend from its rest rotation starts away from identity.
    public static readonly RigBone[] Bones =
    [
        new("Shoulder", null, new Float3(0, 1, 0), AxisAngle(0, 0, 1, 30), RigBone.One),
        new("Elbow", "Shoulder", new Float3(0, 0.3f, 0), RigBone.Identity, RigBone.One),
        new("Wrist", "Elbow", new Float3(0, 0.25f, 0), AxisAngle(1, 0, 0, 10), RigBone.One),
    ];

    public static Animation BaseClip() => Clip("Base",
        Rotation("Shoulder", AxisAngle(0, 0, 1, 30), AxisAngle(0, 0, 1, 70)),
        Rotation("Elbow", RigBone.Identity, AxisAngle(0, 0, 1, -30)),
        Rotation("Wrist", AxisAngle(1, 0, 0, 10), AxisAngle(1, 0, 0, 35)),
        Vector("Elbow", "Position", new Float3(0, 0.3f, 0), new Float3(0, 0.32f, 0)));

    // Override: the shoulder whole, the elbow's rotation at half weight. The wrist is in the clip and out of the mask.
    public static Animation ReachClip() => Clip("Reach",
        Rotation("Shoulder", AxisAngle(1, 0, 0, 60), AxisAngle(1, 0, 0, 80)),
        Rotation("Elbow", AxisAngle(0, 1, 0, 45), AxisAngle(0, 1, 0, 90)),
        Vector("Elbow", "Position", new Float3(0.1f, 0.3f, 0), new Float3(0.2f, 0.3f, 0)),
        Rotation("Wrist", AxisAngle(0, 1, 0, 50), AxisAngle(0, 1, 0, 70)));

    public static readonly Dictionary<string, float> ReachMask = new() { ["Shoulder"] = 1f, ["Elbow.Rotation"] = 0.5f };

    // Override over the base on the wrist, and over Reach on the shoulder at half weight. Its wrist track comes first:
    // the refusal tests replace track 0 with a wrongly typed wrist rotation.
    public static Animation BraceClip() => Clip("Brace",
        Rotation("Wrist", AxisAngle(0, 1, 0, -40), AxisAngle(0, 1, 0, -20)),
        Rotation("Shoulder", AxisAngle(0, 1, 0, 20), AxisAngle(0, 1, 0, 40)));

    public static readonly Dictionary<string, float> BraceMask = new() { ["Wrist"] = 1f, ["Shoulder"] = 0.5f };

    public static LayerStack Stack(IReadOnlyDictionary<string, float>? reachMask = null) => new(
        "Layered Arm", Space, Bones, BaseClip(),
        [
            new AnimationLayer("Reach", LayerBlend.Override, ReachClip(), 1f, reachMask ?? ReachMask),
            new AnimationLayer("Brace", LayerBlend.Override, BraceClip(), 0f, BraceMask),
        ]);

    /// <summary>The local transform each bone must have with every clip at time `time` and the layer weights given.</summary>
    public static Dictionary<string, (Vector3 Position, Quaternion Rotation, Vector3 Scale)> ExpectedPose(LayerStack stack, float time, IReadOnlyList<float> weights)
    {
        var pose = stack.Bones.ToDictionary(bone => bone.Name, bone => (Position: ToVector(bone.Position), Rotation: ToQuaternion(bone.Rotation), Scale: ToVector(bone.Scale)));
        if (stack.BaseClip is { } baseClip)
            foreach (var track in baseClip.Tracks)
                pose[track.Node] = Apply(pose[track.Node], track, time, 1f);
        for (int layer = 0; layer < stack.Layers.Count; layer++)
        {
            var description = stack.Layers[layer];
            foreach (var track in description.Clip.Tracks)
            {
                float mask = description.Mask is null ? 1f
                    : description.Mask.TryGetValue($"{track.Node}.{track.Property}", out float exact) ? exact
                    : description.Mask.TryGetValue(track.Node, out float whole) ? whole : 0f;
                if (mask > 0)
                    pose[track.Node] = Apply(pose[track.Node], track, time, weights[layer] * mask);
            }
        }
        return pose;
    }

    // An override: the value below blended toward the layer's pose by the weight.
    private static (Vector3, Quaternion, Vector3) Apply((Vector3 Position, Quaternion Rotation, Vector3 Scale) below, AnimationTrack track, float time, float weight) =>
        track.Property switch
        {
            "Rotation" => (below.Position, Quaternion.Slerp(below.Rotation, ToQuaternion(Sample((CurveTrack<FloatQ>)track, time)), weight), below.Scale),
            "Position" => (Vector3.Lerp(below.Position, ToVector(Sample((CurveTrack<Float3>)track, time)), weight), below.Rotation, below.Scale),
            _ => (below.Position, below.Rotation, Vector3.Lerp(below.Scale, ToVector(Sample((CurveTrack<Float3>)track, time)), weight)),
        };

    // The fixture clips are sampled at their keyframe times only, where every sampler returns the key itself.
    private static T Sample<T>(CurveTrack<T> track, float time) =>
        track.Keyframes.SingleOrDefault(key => key.Time == time) is var key && key.Time == time
            ? key.Value
            : throw new ArgumentException($"the fixtures are sampled at their keyframe times; {time} is none of them");

    public static FloatQ AxisAngle(float x, float y, float z, float degrees)
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(x, y, z)), degrees * MathF.PI / 180f);
        return new FloatQ(rotation.X, rotation.Y, rotation.Z, rotation.W);
    }

    public static Quaternion ToQuaternion(FloatQ value) => new(value.X, value.Y, value.Z, value.W);

    public static Vector3 ToVector(Float3 value) => new(value.X, value.Y, value.Z);

    private static Animation Clip(string name, params AnimationTrack[] tracks)
    {
        var clip = new Animation { Name = name, GlobalDuration = ClipSeconds };
        clip.Tracks.AddRange(tracks);
        return clip;
    }

    private static CurveTrack<FloatQ> Rotation(string bone, FloatQ start, FloatQ end) => Curve(bone, "Rotation", start, end);

    private static CurveTrack<Float3> Vector(string bone, string member, Float3 start, Float3 end) => Curve(bone, member, start, end);

    private static CurveTrack<T> Curve<T>(string bone, string member, T start, T end)
    {
        var track = new CurveTrack<T> { Node = bone, Property = member, SharedInterpolation = KeyframeInterpolation.Linear };
        track.Insert(0f, start);
        track.Insert(ClipSeconds, end);
        return track;
    }
}
