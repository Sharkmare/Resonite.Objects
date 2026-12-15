using System.Numerics;
using Resonite.Objects.Avatars.BoneMapping;

namespace Resonite.Objects.Tests;

/// <summary>How a generated skeleton's bones are named.</summary>
public enum NamingStyle
{
    /// <summary>The engine's own words: "LeftUpperArm", "LeftIndexFinger_Proximal".</summary>
    BodyNode,
    /// <summary>A modelling-tool rig: "upper_arm.L", "thigh.R", "f_index.01.L".</summary>
    Suffixed,
    /// <summary>"Bone.000" onward in an order that says nothing about the body.</summary>
    Unnamed,
}

/// <summary>What to vary in a generated skeleton.</summary>
public sealed record NeutralSkeletonOptions
{
    public NamingStyle Naming { get; init; } = NamingStyle.BodyNode;
    /// <summary>Turn of the whole body about its up axis, in degrees (180 faces the body down -Z).</summary>
    public float YawDegrees { get; init; }
    /// <summary>Arms lowered from the T-pose by this many degrees (about 40 is an A-pose).</summary>
    public float ArmDropDegrees { get; init; }
    /// <summary>Stand the body along +Z, as a Z-up source holds it.</summary>
    public bool ZUp { get; init; }
    /// <summary>Give the root a quarter turn and store the children in the turned frame, leaving world positions unchanged.</summary>
    public bool TurnedRoot { get; init; }
    /// <summary>Write the positions right-handed (Z mirrored), as an OpenGL or glTF source holds them.</summary>
    public bool RightHanded { get; init; }
    /// <summary>Twist bones, hair, ears, a tail and breast bones: mirrored and unmirrored chains that are not limbs.</summary>
    public bool Extras { get; init; }
    public int Seed { get; init; } = 1;
}

/// <summary>A procedurally made adult humanoid about 1.8 units tall, taken from no model, with the answer to its mapping.</summary>
public sealed record NeutralSkeleton(Skeleton Skeleton, IReadOnlyDictionary<BipedBone, int> Truth)
{
    private sealed record Draft(string BodyName, string SuffixName, int Parent, Vector3 World, BipedBone? Bone);

    public static NeutralSkeleton Build(string name, NeutralSkeletonOptions options)
    {
        var drafts = new List<Draft>();
        int Add(string bodyName, string suffixName, int parent, Vector3 world, BipedBone? bone = null)
        {
            drafts.Add(new Draft(bodyName, suffixName, parent, world, bone));
            return drafts.Count - 1;
        }

        int root = Add("Armature", "Armature", -1, Vector3.Zero);
        int hips = Add("Hips", "hips", root, new(0, 0.95f, 0), BipedBone.Hips);
        int spine = Add("Spine", "spine", hips, new(0, 1.07f, -0.01f), BipedBone.Spine);
        int chest = Add("Chest", "chest", spine, new(0, 1.22f, -0.01f), BipedBone.Chest);
        int upperChest = Add("UpperChest", "upper_chest", chest, new(0, 1.36f, 0), BipedBone.UpperChest);
        int neck = Add("Neck", "neck", upperChest, new(0, 1.5f, 0.01f), BipedBone.Neck);
        int head = Add("Head", "head", neck, new(0, 1.6f, 0.02f), BipedBone.Head);
        Add("HeadTop", "head_end", head, new(0, 1.82f, 0.02f));
        int jaw = Add("Jaw", "jaw", head, new(0, 1.58f, 0.05f), BipedBone.Jaw);
        Add("JawEnd", "jaw_end", jaw, new(0, 1.54f, 0.12f));

        foreach (Side side in new[] { Side.Left, Side.Right })
        {
            float sign = side == Side.Left ? -1 : 1;
            string word = side.ToString();
            string suffix = side == Side.Left ? ".L" : ".R";
            Add($"{word}Eye", $"eye{suffix}", head, new(sign * 0.032f, 1.68f, 0.085f), side == Side.Left ? BipedBone.LeftEye : BipedBone.RightEye);

            var shoulderJoint = new Vector3(sign * 0.18f, 1.44f, 0);
            Vector3 Arm(float out_, float forward = 0) => shoulderJoint + ArmDirection(sign, options.ArmDropDegrees) * out_ + new Vector3(0, 0, forward);
            int shoulder = Add($"{word}Shoulder", $"shoulder{suffix}", upperChest, new(sign * 0.04f, 1.45f, 0.01f), BipedBones.Limb(BoneKind.Shoulder, side));
            int upperArm = Add($"{word}UpperArm", $"upper_arm{suffix}", shoulder, Arm(0), BipedBones.Limb(BoneKind.UpperArm, side));
            int lowerArm = Add($"{word}LowerArm", $"forearm{suffix}", upperArm, Arm(0.28f, -0.01f), BipedBones.Limb(BoneKind.LowerArm, side));
            int hand = Add($"{word}Hand", $"hand{suffix}", lowerArm, Arm(0.54f), BipedBones.Limb(BoneKind.Hand, side));
            if (options.Extras)
            {
                Add($"{word}UpperArmTwist", $"upper_arm_twist{suffix}", upperArm, Arm(0.14f));
                Add($"{word}LowerArmTwist", $"forearm_twist{suffix}", lowerArm, Arm(0.41f));
            }
            AddFingers(Add, hand, Arm(0.54f), sign, side, options.ArmDropDegrees);

            int upperLeg = Add($"{word}UpperLeg", $"thigh{suffix}", hips, new(sign * 0.1f, 0.91f, 0), BipedBones.Limb(BoneKind.UpperLeg, side));
            int lowerLeg = Add($"{word}LowerLeg", $"shin{suffix}", upperLeg, new(sign * 0.1f, 0.5f, 0.015f), BipedBones.Limb(BoneKind.LowerLeg, side));
            int foot = Add($"{word}Foot", $"foot{suffix}", lowerLeg, new(sign * 0.1f, 0.09f, -0.01f), BipedBones.Limb(BoneKind.Foot, side));
            int toes = Add($"{word}Toes", $"toe{suffix}", foot, new(sign * 0.1f, 0.025f, 0.12f), BipedBones.Limb(BoneKind.Toes, side));
            Add($"{word}ToesEnd", $"toe_end{suffix}", toes, new(sign * 0.1f, 0.02f, 0.19f));

            if (options.Extras)
            {
                int ear = Add($"{word}Ear", $"ear{suffix}", head, new(sign * 0.07f, 1.74f, -0.01f));
                Add($"{word}EarTip", $"ear_tip{suffix}", ear, new(sign * 0.12f, 1.88f, -0.03f));
                int breast = Add($"{word}Breast", $"breast{suffix}", chest, new(sign * 0.09f, 1.28f, 0.06f));
                Add($"{word}BreastEnd", $"breast_end{suffix}", breast, new(sign * 0.09f, 1.27f, 0.14f));
            }
        }

        if (options.Extras)
        {
            int previous = head;
            for (int index = 0; index < 4; index++)
                previous = Add($"Hair{index}", $"hair.{index:D3}", previous, new(0, 1.74f - 0.12f * index, -0.1f - 0.02f * index));
            previous = hips;
            for (int index = 0; index < 5; index++)
                previous = Add($"Tail{index}", $"tail.{index:D3}", previous, new(0, 0.9f - 0.04f * index, -0.12f - 0.15f * index));
        }

        return Finish(name, drafts, options);
    }

    private static Vector3 ArmDirection(float sign, float dropDegrees)
    {
        float drop = dropDegrees * MathF.PI / 180;
        return new Vector3(sign * MathF.Cos(drop), -MathF.Sin(drop), 0);
    }

    private static void AddFingers(Func<string, string, int, Vector3, BipedBone?, int> add, int hand, Vector3 wrist, float sign, Side side,
        float dropDegrees)
    {
        Vector3 along = ArmDirection(sign, dropDegrees);
        var forward = new Vector3(0, 0, 1);
        string word = side.ToString();
        string suffix = side == Side.Left ? ".L" : ".R";

        // the thumb leaves the heel of the palm forward and out; its three joints are metacarpal, proximal and distal
        Vector3 thumbDirection = Vector3.Normalize(along * 0.6f + forward * 0.8f);
        int parent = hand;
        Vector3 position = wrist + along * 0.025f + forward * 0.025f;
        FingerSegment[] thumbSegments = { FingerSegment.Metacarpal, FingerSegment.Proximal, FingerSegment.Distal, FingerSegment.Tip };
        for (int index = 0; index < thumbSegments.Length; index++)
        {
            BipedBone? bone = thumbSegments[index] == FingerSegment.Tip ? null : BipedBones.FingerBone(Finger.Thumb, thumbSegments[index], side);
            parent = add($"{word}Thumb_{thumbSegments[index]}", $"thumb.{index + 1:D2}{suffix}", parent, position, bone);
            position += thumbDirection * 0.035f;
        }

        (Finger Finger, string Word, float Across)[] fingers =
        {
            (Finger.Index, "IndexFinger", 0.03f), (Finger.Middle, "MiddleFinger", 0.01f), (Finger.Ring, "RingFinger", -0.01f), (Finger.Pinky, "Pinky", -0.03f),
        };
        FingerSegment[] segments = { FingerSegment.Proximal, FingerSegment.Intermediate, FingerSegment.Distal, FingerSegment.Tip };
        foreach ((Finger finger, string fingerWord, float across) in fingers)
        {
            parent = hand;
            position = wrist + along * (finger == Finger.Middle ? 0.095f : 0.088f) + forward * across;
            for (int index = 0; index < segments.Length; index++)
            {
                BipedBone? bone = segments[index] == FingerSegment.Tip ? null : BipedBones.FingerBone(finger, segments[index], side);
                parent = add($"{word}{fingerWord}_{segments[index]}", $"f_{finger.ToString().ToLowerInvariant()}.{index + 1:D2}{suffix}", parent, position, bone);
                position += along * 0.03f;
            }
        }
    }

    private static NeutralSkeleton Finish(string name, List<Draft> drafts, NeutralSkeletonOptions options)
    {
        // the stored order is shuffled so that neither a node's index nor its place among its siblings says what it is
        var random = new Random(options.Seed);
        List<int> order = Enumerable.Range(1, drafts.Count - 1).OrderBy(_ => random.Next()).Prepend(0).ToList();
        var placed = new List<int>();
        var isPlaced = new bool[drafts.Count];
        while (placed.Count < drafts.Count)
            foreach (int draft in order)
                if (!isPlaced[draft] && (drafts[draft].Parent < 0 || isPlaced[drafts[draft].Parent]))
                {
                    placed.Add(draft);
                    isPlaced[draft] = true;
                }
        var storedIndex = new int[drafts.Count];
        for (int index = 0; index < placed.Count; index++)
            storedIndex[placed[index]] = index;

        if (options.RightHanded && options.TurnedRoot)
            throw new ArgumentException("a turned root is generated left handed only");
        Quaternion bodyTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, options.YawDegrees * MathF.PI / 180);
        if (options.ZUp)
            bodyTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2) * bodyTurn;
        Quaternion rootRotation = options.TurnedRoot ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2) : Quaternion.Identity;
        Quaternion intoRoot = Quaternion.Inverse(rootRotation);

        var nodes = new List<SkeletonNode>();
        var truth = new Dictionary<BipedBone, int>();
        foreach (int draft in placed)
        {
            Draft source = drafts[draft];
            Vector3 world = Vector3.Transform(source.World, bodyTurn);
            Vector3 parentWorld = source.Parent < 0 ? Vector3.Zero : Vector3.Transform(drafts[source.Parent].World, bodyTurn);
            Vector3 local = source.Parent < 0 ? Vector3.Zero : world - parentWorld;
            if (source.Parent == 0)
                local = Vector3.Transform(local, intoRoot);
            if (options.RightHanded)
                local = local with { Z = -local.Z };
            Quaternion rotation = source.Parent < 0 ? rootRotation : Quaternion.Identity;
            string nodeName = options.Naming switch
            {
                NamingStyle.BodyNode => source.BodyName,
                NamingStyle.Suffixed => source.SuffixName,
                _ => $"Bone.{storedIndex[draft]:D3}",
            };
            nodes.Add(new SkeletonNode(nodeName, source.Parent < 0 ? -1 : storedIndex[source.Parent], local, rotation, Vector3.One));
            if (source.Bone is { } bone)
                truth[bone] = storedIndex[draft];
        }
        var skeleton = new Skeleton(name, nodes, options.RightHanded ? Handedness.Right : Handedness.Left);
        return new NeutralSkeleton(skeleton, truth);
    }
}
