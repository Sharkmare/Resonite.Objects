using System.Text.Json;

namespace Resonite.Objects.Hands;

/// <summary>The 24 finger joints of one hand in Renderite.Shared.BodyNode order, as a pose source hands them to a HandPoser.</summary>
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

/// <summary>A hand pose as IFingerPoseSource.GetFingerData returns it: each joint relative to the hand, not to its parent.</summary>
public sealed class FingerPose
{
    public FingerPose(Vec3[] positions, Quat[] rotations)
    {
        if (positions.Length != FingerJoints.Count || rotations.Length != FingerJoints.Count)
            throw new ArgumentException($"A hand pose has {FingerJoints.Count} joints.");
        Positions = positions;
        Rotations = rotations;
    }

    public Vec3[] Positions { get; }
    public Quat[] Rotations { get; }

    public Quat Rotation(Finger finger, Segment segment) => Rotations[FingerJoints.IndexOf(finger, segment)];

    /// <summary>FingerPoseLerp (0 is a, 1 is b) through the parent-relative hierarchy, exact per finger because that hierarchy never crosses fingers.</summary>
    public static FingerPose Lerp(FingerPose a, FingerPose b, Func<Finger, double> lerp)
    {
        (Vec3[] aPositions, Quat[] aRotations) = ToHierarchy(a);
        (Vec3[] bPositions, Quat[] bRotations) = ToHierarchy(b);
        var positions = new Vec3[FingerJoints.Count];
        var rotations = new Quat[FingerJoints.Count];
        for (int joint = 0; joint < FingerJoints.Count; joint++)
        {
            double t = lerp(FingerJoints.Order[joint].Finger);
            positions[joint] = aPositions[joint] + (bPositions[joint] - aPositions[joint]) * t;
            rotations[joint] = Quat.Slerp(aRotations[joint], bRotations[joint], t);
        }
        return ToFlat(positions, rotations);
    }

    public static FingerPose Lerp(FingerPose a, FingerPose b, double lerp) => Lerp(a, b, _ => lerp);

    private static (Vec3[], Quat[]) ToHierarchy(FingerPose pose)
    {
        Vec3[] positions = [.. pose.Positions];
        Quat[] rotations = [.. pose.Rotations];
        foreach (Finger finger in Enum.GetValues<Finger>())
        {
            int[] chain = Chain(finger);
            for (int at = 0; at < chain.Length; at++)
            {
                Quat inverse = rotations[chain[at]].Inverted;
                for (int inner = at + 1; inner < chain.Length; inner++)
                {
                    positions[chain[inner]] = inverse * (positions[chain[inner]] - positions[chain[at]]);
                    rotations[chain[inner]] = inverse * rotations[chain[inner]];
                }
            }
        }
        return (positions, rotations);
    }

    private static FingerPose ToFlat(Vec3[] positions, Quat[] rotations)
    {
        foreach (Finger finger in Enum.GetValues<Finger>())
        {
            int[] chain = Chain(finger);
            // TransformPosesToFlat walks from the distal down to the metacarpal; the tip is never a parent.
            for (int at = chain.Length - 2; at >= 0; at--)
            {
                Quat rotation = rotations[chain[at]];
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

    /// <summary>The open hand: the Point preset with middle, ring and pinky turned as the index past the metacarpal, the thumb left tucked.</summary>
    public static FingerPose FlatHand(HandSide side)
    {
        FingerPose point = Get(FingerPresetName.Point, side);
        Quat[] rotations = [.. point.Rotations];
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
                var positions = new Vec3[FingerJoints.Count];
                var rotations = new Quat[FingerJoints.Count];
                for (int joint = 0; joint < FingerJoints.Count; joint++)
                {
                    (Finger finger, Segment segment) = FingerJoints.Order[joint];
                    JsonElement entry = byNode[FingerJoints.NodeName(finger, segment)];
                    double[] p = [.. entry.GetProperty("position").EnumerateArray().Select(v => v.GetDouble())];
                    double[] q = [.. entry.GetProperty("rotation").EnumerateArray().Select(v => v.GetDouble())];
                    positions[joint] = new Vec3(p[0], p[1], p[2]);
                    rotations[joint] = new Quat(q[0], q[1], q[2], q[3]);
                }
                presets[(Enum.Parse<FingerPresetName>(preset.Name), Enum.Parse<HandSide>(side.Name))] = new FingerPose(positions, rotations);
            }
        }
        return presets;
    }
}
