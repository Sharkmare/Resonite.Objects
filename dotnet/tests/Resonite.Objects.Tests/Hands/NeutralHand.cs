using Resonite.Assets.Values;
using Resonite.Objects.Hands;

namespace Resonite.Objects.Tests.Hands;

/// <summary>A made-up hand of closed boxes, each skinned to one bone, so contacts have exact answers.</summary>
public sealed record NeutralHandOptions
{
    public double ProximalLength { get; init; } = 0.04;
    public double IntermediateLength { get; init; } = 0.025;
    public double DistalLength { get; init; } = 0.02;
    public double FingerHalfWidth { get; init; } = 0.0075;
    public HandSide[] Sides { get; init; } = [HandSide.Right];
    /// <summary>Turns every bone's rest frame differently, keeping joints and skin in place as real rigs do.</summary>
    public bool TwistRest { get; init; }
}

public sealed class NeutralHand
{
    public const double PalmHalfWidth = 0.04;
    public const double PalmHalfThickness = 0.0125;
    public const double PalmLength = 0.08;
    // Every box stops short of its joints by this much, so no two boxes share a face.
    public const double Gap = 0.001;
    private const double ForearmLength = 0.15;
    private const double UpperArmLength = 0.15;
    private const double ArmHalfWidth = 0.03;
    private const double TipLength = 0.02;
    private static readonly (Finger Finger, double X)[] Fingers = [(Finger.Index, -0.03), (Finger.Middle, -0.01), (Finger.Ring, 0.01), (Finger.Pinky, 0.03)];
    private const double ThumbX = -0.05;
    private const double ThumbY = -0.005;
    private const double ThumbZ = 0.015;

    private readonly List<SkeletonBone> bones = [];
    private readonly List<Double3> positions = [];
    private readonly List<int> triangles = [];
    private readonly List<BoneInfluence> influences = [];

    public NeutralHand(NeutralHandOptions? options = null)
    {
        Options = options ?? new NeutralHandOptions();
        int root = Bone("Root", -1, new Double3(0, 0, -(ForearmLength + UpperArmLength)));
        int upperArm = Bone("Upper Arm", root, Double3.Zero);
        Box(upperArm, -ArmHalfWidth, ArmHalfWidth, -PalmHalfThickness, PalmHalfThickness, Gap, UpperArmLength - Gap);
        var rigs = new List<HandRig>();
        foreach (HandSide side in Options.Sides)
            rigs.Add(BuildArm(side, upperArm));
        if (Options.TwistRest)
            TwistRestFrames();
        Skeleton = new Skeleton(bones);
        Double4x4[] world = Skeleton.WorldMatrices();
        Mesh = new SkinnedMesh([.. positions], [.. triangles], [.. influences],
            [.. Enumerable.Range(0, bones.Count)], [.. world.Select(matrix => matrix.AffineInverse())]);
        Rigs = rigs;
    }

    public NeutralHandOptions Options { get; }
    public Skeleton Skeleton { get; }
    public SkinnedMesh Mesh { get; }
    public IReadOnlyList<HandRig> Rigs { get; }

    public HandRig Rig(HandSide side) => Rigs.Single(rig => rig.Side == side);

    private void TwistRestFrames()
    {
        var worldPosition = new Double3[bones.Count];
        var worldRotation = new DoubleQ[bones.Count];
        for (int bone = 0; bone < bones.Count; bone++)
        {
            int parent = bones[bone].Parent;
            worldPosition[bone] = (parent < 0 ? Double3.Zero : worldPosition[parent]) + bones[bone].Position;
            // A fixed, uneven turn per bone, so no two neighbours share a frame.
            DoubleQ twist = DoubleQ.AxisAngleRadians(new Double3(1 + bone % 3, 2 - bone % 2, 0.5 + bone % 5).Normalized(), 0.3 + 0.37 * bone);
            worldRotation[bone] = parent < 0 ? twist : worldRotation[parent] * twist;
            Double3 local = parent < 0 ? worldPosition[bone] : worldRotation[parent].Inverted() * (worldPosition[bone] - worldPosition[parent]);
            bones[bone] = bones[bone] with { Position = local, Rotation = twist };
        }
    }

    private HandRig BuildArm(HandSide side, int upperArm)
    {
        double mirror = side == HandSide.Right ? 1 : -1;
        string prefix = side + " ";
        // Each side's arm and hand sit beside the shared upper arm, far enough apart that hands never meet.
        int forearm = Bone(prefix + "Forearm", upperArm, new Double3(mirror * 0.2, 0, UpperArmLength));
        Box(forearm, -ArmHalfWidth, ArmHalfWidth, -PalmHalfThickness, PalmHalfThickness, Gap, ForearmLength - Gap);
        int hand = Bone(prefix + "Hand", forearm, new Double3(0, 0, ForearmLength));
        Box(hand, -PalmHalfWidth, PalmHalfWidth, -PalmHalfThickness, PalmHalfThickness, Gap, PalmLength);

        var chains = new Dictionary<Finger, FingerChain>();
        foreach ((Finger finger, double x) in Fingers)
        {
            int proximal = Segment(prefix + finger + " Proximal", hand, new Double3(mirror * x, 0, PalmLength), Options.ProximalLength);
            int intermediate = Segment(prefix + finger + " Intermediate", proximal, new Double3(0, 0, Options.ProximalLength), Options.IntermediateLength);
            int distal = Segment(prefix + finger + " Distal", intermediate, new Double3(0, 0, Options.IntermediateLength), Options.DistalLength);
            Bone(prefix + finger + " End", distal, new Double3(0, 0, Options.DistalLength));
            chains[finger] = new FingerChain(null, proximal, intermediate, distal);
        }
        int thumbMetacarpal = Segment(prefix + "Thumb Metacarpal", hand, new Double3(mirror * ThumbX, ThumbY, ThumbZ), 0.03);
        int thumbProximal = Segment(prefix + "Thumb Proximal", thumbMetacarpal, new Double3(0, 0, 0.03), 0.03);
        int thumbDistal = Segment(prefix + "Thumb Distal", thumbProximal, new Double3(0, 0, 0.03), TipLength + 0.005);
        Bone(prefix + "Thumb End", thumbDistal, new Double3(0, 0, TipLength + 0.005));
        chains[Finger.Thumb] = new FingerChain(thumbMetacarpal, thumbProximal, null, thumbDistal);
        return new HandRig(side, hand, chains);
    }

    private int Segment(string name, int parent, Double3 position, double length)
    {
        int bone = Bone(name, parent, position);
        double half = Options.FingerHalfWidth;
        Box(bone, -half, half, -half, half, Gap, length - Gap);
        return bone;
    }

    private int Bone(string name, int parent, Double3 position)
    {
        bones.Add(new SkeletonBone(name, parent, position, DoubleQ.Identity, new Double3(1, 1, 1)));
        return bones.Count - 1;
    }

    // Built before TwistRestFrames, while every frame is on the world axes.
    private void Box(int bone, double x0, double x1, double y0, double y1, double z0, double z1)
    {
        Double3 origin = Double3.Zero;
        for (int current = bone; current >= 0; current = bones[current].Parent)
            origin += bones[current].Position;
        int start = positions.Count;
        for (int corner = 0; corner < 8; corner++)
        {
            positions.Add(origin + new Double3((corner & 1) == 0 ? x0 : x1, (corner & 2) == 0 ? y0 : y1, (corner & 4) == 0 ? z0 : z1));
            influences.Add(new BoneInfluence(bone, 1));
            for (int unused = 1; unused < SkinnedMesh.InfluencesPerVertex; unused++)
                influences.Add(new BoneInfluence(0, 0));
        }
        int[][] faces = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        foreach (int[] face in faces)
        {
            triangles.AddRange([start + face[0], start + face[1], start + face[2]]);
            triangles.AddRange([start + face[0], start + face[2], start + face[3]]);
        }
    }
}
