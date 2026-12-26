using Resonite.Assets.Values;

namespace Resonite.Objects.Hands;

/// <summary>FrooxEngine.HandPoser on a skeleton at rest: its coordinate compensation and per-bone rotation.</summary>
public sealed class HandPoserModel
{
    // FingerSegment.IsValidSegment: a slot at its parent's origin is not a segment.
    private const double MinimumSegmentOffsetSquared = 1e-5;

    private readonly Skeleton skeleton;
    private readonly Dictionary<int, DoubleQ> compensation = [];
    private readonly Dictionary<int, DoubleQ> originalRotation = [];

    public HandPoserModel(Skeleton skeleton, HandRig rig)
    {
        this.skeleton = skeleton;
        Rig = rig;
        RequirePositiveScales(rig);
        Double4x4[] world = skeleton.WorldMatrices();
        foreach ((Finger finger, FingerChain chain) in rig.Fingers)
        {
            foreach ((Segment segment, int bone) in chain.Driven())
            {
                if (finger == Finger.Thumb && segment == Segment.Intermediate)
                    throw new ArgumentException("A thumb has no intermediate segment.");
                originalRotation[bone] = skeleton.Bones[bone].Rotation;
            }
        }
        ComputeCoordinateCompensation(world);
    }

    public HandRig Rig { get; }
    public Double3 HandForward { get; private set; }
    public Double3 HandUp { get; private set; }
    public Double3 HandRight { get; private set; }
    public bool PoseMetacarpals { get; private set; }

    public DoubleQ CoordinateCompensation(int bone) => compensation[bone];

    /// <summary>The local rotation OnCommonUpdate writes per bone, metacarpals only under PoseMetacarpals.</summary>
    public Dictionary<int, DoubleQ> Drive(FingerPose pose, bool sourceTracksMetacarpals = true)
    {
        var local = new Dictionary<int, DoubleQ>();
        int root = Rig.Hand;
        DoubleQ handCompensation = DoubleQ.LookRotation(HandForward, HandUp);
        for (int joint = 0; joint < FingerJoints.Count; joint++)
        {
            (Finger finger, Segment segment) = FingerJoints.Order[joint];
            if (Rig.Chain(finger)?[segment] is not int bone)
                continue;
            if ((!PoseMetacarpals || !sourceTracksMetacarpals) && segment == Segment.Metacarpal && finger != Finger.Thumb)
            {
                local[bone] = originalRotation[bone];
                continue;
            }
            DoubleQ handSpace = handCompensation * pose.Rotations[joint];
            int parent = skeleton.Bones[bone].Parent;
            // segmentRoot.SpaceRotationToLocal(rotation, root): the parent's rotation, already posed for a finger.
            DoubleQ parentGlobal = parent >= 0 ? skeleton.GlobalRotation(parent, local) : DoubleQ.Identity;
            DoubleQ rootGlobal = skeleton.GlobalRotation(root, local);
            local[bone] = parentGlobal.Inverted() * (rootGlobal * handSpace) * compensation[bone];
        }
        return local;
    }

    private void ComputeCoordinateCompensation(Double4x4[] world)
    {
        HandSide side = Rig.Side;
        FingerChain? leftmost = Outermost(side == HandSide.Right ? Ascending : Descending);
        FingerChain? rightmost = Outermost(side == HandSide.Right ? Descending : Ascending);
        if (leftmost is null)
            throw new ArgumentException("The hand has no fingers: each needs a proximal and a farther segment.");
        if (leftmost == rightmost)
            throw new ArgumentException("The hand has only one finger besides the thumb.");
        int root = Rig.Hand;
        Double3 rootPosition = world[root].Translation();
        Double3 forward = Double3.Zero;
        foreach (Finger finger in Ascending)
        {
            if (Rig.Chain(finger) is { IsValid: true } chain)
                forward += world[chain.Proximal!.Value].Translation() - rootPosition;
        }
        forward = forward.Normalized();
        Double3 right = (world[rightmost!.Proximal!.Value].Translation() - world[leftmost.Proximal!.Value].Translation()).Normalized();
        Double3 up = Double3.Cross(forward, right);
        Double4x4 rootInverse = world[root].AffineInverse();
        HandForward = rootInverse.TransformDirection(forward);
        HandUp = rootInverse.TransformDirection(up);
        HandRight = rootInverse.TransformDirection(right);

        foreach ((Finger finger, FingerChain chain) in Rig.Fingers)
        {
            foreach ((_, int bone) in chain.Driven())
                compensation[bone] = SegmentCompensation(bone, world, finger == Finger.Thumb, side == HandSide.Left);
        }

        int metacarpals = 0;
        double metacarpalDistance = 0;
        foreach (Finger finger in Ascending)
        {
            if (Rig.Chain(finger)?.Metacarpal is int metacarpal)
            {
                metacarpalDistance += (world[root].Translation() - world[metacarpal].Translation()).Magnitude();
                metacarpals++;
            }
        }
        // HandPoser.OnAwake sets PoseMetacarpals, which compensation changes only for a hand with metacarpals.
        PoseMetacarpals = true;
        if (metacarpals == 0)
            return;
        metacarpalDistance /= metacarpals;
        FingerChain reference = side == HandSide.Left ? rightmost : leftmost;
        int[] segments = [.. new[] { Segment.Proximal, Segment.Intermediate, Segment.Distal }.Select(s => reference[s]).OfType<int>().Take(2)];
        double segmentLength = (world[segments[0]].Translation() - world[segments[1]].Translation()).Magnitude();
        PoseMetacarpals = metacarpalDistance >= segmentLength;
    }

    /// <summary>FingerSegment.ComputeCoordinateCompensation.</summary>
    private DoubleQ SegmentCompensation(int bone, Double4x4[] world, bool isThumb, bool isLeft)
    {
        Double3 position = world[bone].Translation();
        Double3 selfForward = Double3.Zero;
        bool tryAlternate = false;
        int? next = Neighbour(bone, upwards: false);
        if (next is int nextBone)
        {
            string lower = skeleton.Bones[nextBone].Name.ToLowerInvariant();
            tryAlternate = lower.Contains("end") || lower.Contains("tip");
            selfForward = world[nextBone].Translation() - position;
        }
        int previous = Neighbour(bone, upwards: true) ?? throw new ArgumentException($"Bone '{skeleton.Bones[bone].Name}' has no parent segment.");
        Double3 alternateForward = position - world[previous].Translation();
        if (selfForward == Double3.Zero || (tryAlternate && Double3.Dot(alternateForward, selfForward) < 0.5))
            selfForward = alternateForward;
        Double4x4 boneInverse = world[bone].AffineInverse();
        selfForward = boneInverse.TransformDirection(selfForward).Normalized();
        Double4x4 rootWorld = world[Rig.Hand];
        Double3 localForward = boneInverse.TransformDirection(rootWorld.TransformDirection(HandForward));
        Double3 localUp = boneInverse.TransformDirection(rootWorld.TransformDirection(HandUp));
        Double3 localRight = boneInverse.TransformDirection(rootWorld.TransformDirection(HandRight));
        DoubleQ forwardCompensation = DoubleQ.FromToRotation(localForward, selfForward);
        localForward = forwardCompensation * localForward;
        localUp = forwardCompensation * localUp;
        localRight = forwardCompensation * localRight;
        return isThumb
            ? DoubleQ.LookRotation(localForward, isLeft ? localRight : -localRight).Inverted()
            : DoubleQ.LookRotation(localForward, localUp).Inverted();
    }

    // FingerSegment.GetNeighborSegment: parents up, the only child down, skipping zero-offset slots.
    private int? Neighbour(int bone, bool upwards)
    {
        int? current = bone;
        do
        {
            if (current is not int at)
                return null;
            current = upwards ? Parent(at) : NextChainSegment(at);
        }
        while (!IsValidSegment(current));
        return current;
    }

    private int? Parent(int bone) => skeleton.Bones[bone].Parent is var parent && parent >= 0 ? parent : null;

    private int? NextChainSegment(int bone) => skeleton.Children(bone) is { Count: 1 } children ? children[0] : null;

    private bool IsValidSegment(int? bone) => bone is int at && skeleton.Bones[at].Position.SqrMagnitude() > MinimumSegmentOffsetSquared;

    private FingerChain? Outermost(IEnumerable<Finger> order) =>
        order.Select(Rig.Chain).FirstOrDefault(chain => chain is { IsValid: true });

    private void RequirePositiveScales(HandRig rig)
    {
        IEnumerable<int> bones = rig.Fingers.Values.SelectMany(chain => chain.Driven().Select(d => d.Bone)).Append(rig.Hand);
        foreach (int bone in bones)
        {
            for (int current = bone; current >= 0; current = skeleton.Bones[current].Parent)
            {
                Double3 scale = skeleton.Bones[current].Scale;
                if (scale.X <= 0 || scale.Y <= 0 || scale.Z <= 0)
                    throw new ArgumentException($"Bone '{skeleton.Bones[current].Name}' has scale {scale}; a reflected hand is not modelled.");
            }
        }
    }

    private static readonly Finger[] Ascending = [Finger.Index, Finger.Middle, Finger.Ring, Finger.Pinky];
    private static readonly Finger[] Descending = [Finger.Pinky, Finger.Ring, Finger.Middle, Finger.Index];
}
