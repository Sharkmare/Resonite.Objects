using Resonite.Assets.Values;
using System.Text.Json;

namespace Resonite.Objects.Hands;

/// <summary>The 24 finger joints of one hand in Renderite.Shared.BodyNode order, as a HandPoser receives them.</summary>
public static class FingerJoints
{
    public const int Count = 24;

    public static IReadOnlyList<(Finger Finger, Segment Segment)> Order { get; } = Build();

    public static int IndexOf(Finger finger, Segment segment)
    {
        for (int index = 0; index < Count; index++)
        {
            if (Order[index] == (finger, segment))
                return index;
        }
        throw new ArgumentException($"{finger} has no {segment} joint.");
    }

    /// <summary>The BodyNode name without its side, as FingerPosePresets names it.</summary>
    public static string NodeName(Finger finger, Segment segment) =>
        (finger == Finger.Thumb || finger == Finger.Pinky ? finger.ToString() : finger + "Finger") + "_" + segment;

    private static List<(Finger, Segment)> Build()
    {
        var order = new List<(Finger, Segment)>();
        foreach (Finger finger in Enum.GetValues<Finger>())
        {
            foreach (Segment segment in Enum.GetValues<Segment>())
            {
                if (finger != Finger.Thumb || segment != Segment.Intermediate)
                    order.Add((finger, segment));
            }
        }
        return order;
    }
}

/// <summary>A hand pose as IFingerPoseSource.GetFingerData returns it, each joint relative to the hand.</summary>
public sealed class FingerPose
{
    public FingerPose(Double3[] positions, DoubleQ[] rotations)
    {
        if (positions.Length != FingerJoints.Count || rotations.Length != FingerJoints.Count)
            throw new ArgumentException($"A hand pose has {FingerJoints.Count} joints.");
        Positions = positions;
        Rotations = rotations;
    }

    public Double3[] Positions { get; }
    public DoubleQ[] Rotations { get; }

    public DoubleQ Rotation(Finger finger, Segment segment) => Rotations[FingerJoints.IndexOf(finger, segment)];

    /// <summary>FingerPoseLerp (0 is a), exact per finger because the parent hierarchy never crosses fingers.</summary>
    public static FingerPose Lerp(FingerPose a, FingerPose b, Func<Finger, double> lerp)
    {
        (Double3[] aPositions, DoubleQ[] aRotations) = ToHierarchy(a);
        (Double3[] bPositions, DoubleQ[] bRotations) = ToHierarchy(b);
        var positions = new Double3[FingerJoints.Count];
        var rotations = new DoubleQ[FingerJoints.Count];
        for (int joint = 0; joint < FingerJoints.Count; joint++)
        {
            double t = lerp(FingerJoints.Order[joint].Finger);
            positions[joint] = aPositions[joint] + (bPositions[joint] - aPositions[joint]) * t;
            rotations[joint] = DoubleQ.Slerp(aRotations[joint], bRotations[joint], t);
        }
        return ToFlat(positions, rotations);
    }

    public static FingerPose Lerp(FingerPose a, FingerPose b, double lerp) => Lerp(a, b, _ => lerp);

    private static (Double3[], DoubleQ[]) ToHierarchy(FingerPose pose)
    {
        Double3[] positions = [.. pose.Positions];
        DoubleQ[] rotations = [.. pose.Rotations];
        foreach (Finger finger in Enum.GetValues<Finger>())
        {
            int[] chain = Chain(finger);
            for (int at = 0; at < chain.Length; at++)
            {
                DoubleQ inverse = rotations[chain[at]].Inverted();
                for (int inner = at + 1; inner < chain.Length; inner++)
                {
                    positions[chain[inner]] = inverse * (positions[chain[inner]] - positions[chain[at]]);
                    rotations[chain[inner]] = inverse * rotations[chain[inner]];
                }
            }
        }
        return (positions, rotations);
    }

    private static FingerPose ToFlat(Double3[] positions, DoubleQ[] rotations)
    {
        foreach (Finger finger in Enum.GetValues<Finger>())
        {
            int[] chain = Chain(finger);
            // TransformPosesToFlat walks from the distal down to the metacarpal, the tip never being a parent.
            for (int at = chain.Length - 2; at >= 0; at--)
            {
                DoubleQ rotation = rotations[chain[at]];
                for (int inner = at + 1; inner < chain.Length; inner++)
                {
                    positions[chain[inner]] = rotation * positions[chain[inner]] + positions[chain[at]];
                    rotations[chain[inner]] = rotation * rotations[chain[inner]];
                }
            }
        }
        return new FingerPose(positions, rotations);
    }

    private static int[] Chain(Finger finger) =>
        [.. Enumerable.Range(0, FingerJoints.Count).Where(joint => FingerJoints.Order[joint].Finger == finger)];
}

public enum FingerPresetName { Idle, Fist, Point }

/// <summary>FrooxEngine.FingerPosePresets as checks/extract_finger_pose_presets.py transcribed them.</summary>
public static class FingerPosePresets
{
    private static readonly Lazy<Dictionary<(FingerPresetName, HandSide), FingerPose>> Presets = new(Load);

    public static FingerPose Get(FingerPresetName preset, HandSide side) => Presets.Value[(preset, side)];

    /// <summary>The open hand: the Point preset with middle, ring and pinky turned as the index, the thumb tucked.</summary>
    public static FingerPose FlatHand(HandSide side)
    {
        FingerPose point = Get(FingerPresetName.Point, side);
        DoubleQ[] rotations = [.. point.Rotations];
        foreach (Finger finger in new[] { Finger.Middle, Finger.Ring, Finger.Pinky })
        {
            foreach (Segment segment in new[] { Segment.Proximal, Segment.Intermediate, Segment.Distal, Segment.Tip })
                rotations[FingerJoints.IndexOf(finger, segment)] = point.Rotation(Finger.Index, segment);
        }
        return new FingerPose([.. point.Positions], rotations);
    }

    private static Dictionary<(FingerPresetName, HandSide), FingerPose> Load()
    {
        using Stream stream = typeof(FingerPosePresets).Assembly.GetManifestResourceStream("Resonite.Objects.Hands.finger-pose-presets.json")
            ?? throw new InvalidOperationException("The finger pose presets are not embedded in the assembly.");
        using JsonDocument document = JsonDocument.Parse(stream);
        var presets = new Dictionary<(FingerPresetName, HandSide), FingerPose>();
        foreach (JsonProperty preset in document.RootElement.GetProperty("presets").EnumerateObject())
        {
            foreach (JsonProperty side in preset.Value.EnumerateObject())
            {
                var byNode = side.Value.EnumerateArray().ToDictionary(joint => joint.GetProperty("node").GetString()!);
                var positions = new Double3[FingerJoints.Count];
                var rotations = new DoubleQ[FingerJoints.Count];
                for (int joint = 0; joint < FingerJoints.Count; joint++)
                {
                    (Finger finger, Segment segment) = FingerJoints.Order[joint];
                    JsonElement entry = byNode[FingerJoints.NodeName(finger, segment)];
                    double[] p = [.. entry.GetProperty("position").EnumerateArray().Select(v => v.GetDouble())];
                    double[] q = [.. entry.GetProperty("rotation").EnumerateArray().Select(v => v.GetDouble())];
                    positions[joint] = new Double3(p[0], p[1], p[2]);
                    rotations[joint] = new DoubleQ(q[0], q[1], q[2], q[3]);
                }
                presets[(Enum.Parse<FingerPresetName>(preset.Name), Enum.Parse<HandSide>(side.Name))] = new FingerPose(positions, rotations);
            }
        }
        return presets;
    }
}
