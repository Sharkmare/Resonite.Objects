namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>The body bones a BipedRig maps, with the names and numbers of the engine's BodyNode (Renderite.Shared).</summary>
public enum BipedBone
{
    Hips = 5, Spine = 6, Chest = 7, UpperChest = 8, Neck = 9, Head = 10, Jaw = 11, LeftEye = 12, RightEye = 13,
    LeftShoulder = 14, LeftUpperArm = 15, LeftLowerArm = 16, LeftHand = 17,
    LeftThumb_Metacarpal = 19, LeftThumb_Proximal = 20, LeftThumb_Distal = 21, LeftThumb_Tip = 22,
    LeftIndexFinger_Metacarpal = 23, LeftIndexFinger_Proximal = 24, LeftIndexFinger_Intermediate = 25, LeftIndexFinger_Distal = 26, LeftIndexFinger_Tip = 27,
    LeftMiddleFinger_Metacarpal = 28, LeftMiddleFinger_Proximal = 29, LeftMiddleFinger_Intermediate = 30, LeftMiddleFinger_Distal = 31, LeftMiddleFinger_Tip = 32,
    LeftRingFinger_Metacarpal = 33, LeftRingFinger_Proximal = 34, LeftRingFinger_Intermediate = 35, LeftRingFinger_Distal = 36, LeftRingFinger_Tip = 37,
    LeftPinky_Metacarpal = 38, LeftPinky_Proximal = 39, LeftPinky_Intermediate = 40, LeftPinky_Distal = 41, LeftPinky_Tip = 42,
    RightShoulder = 43, RightUpperArm = 44, RightLowerArm = 45, RightHand = 46,
    RightThumb_Metacarpal = 48, RightThumb_Proximal = 49, RightThumb_Distal = 50, RightThumb_Tip = 51,
    RightIndexFinger_Metacarpal = 52, RightIndexFinger_Proximal = 53, RightIndexFinger_Intermediate = 54, RightIndexFinger_Distal = 55, RightIndexFinger_Tip = 56,
    RightMiddleFinger_Metacarpal = 57, RightMiddleFinger_Proximal = 58, RightMiddleFinger_Intermediate = 59, RightMiddleFinger_Distal = 60, RightMiddleFinger_Tip = 61,
    RightRingFinger_Metacarpal = 62, RightRingFinger_Proximal = 63, RightRingFinger_Intermediate = 64, RightRingFinger_Distal = 65, RightRingFinger_Tip = 66,
    RightPinky_Metacarpal = 67, RightPinky_Proximal = 68, RightPinky_Intermediate = 69, RightPinky_Distal = 70, RightPinky_Tip = 71,
    LeftUpperLeg = 72, LeftLowerLeg = 73, LeftFoot = 74, LeftToes = 75,
    RightUpperLeg = 76, RightLowerLeg = 77, RightFoot = 78, RightToes = 79,
}

/// <summary>A bone's kind without its side: what the name and structure evidence speak about.</summary>
public enum BoneKind
{
    None, Hips, Spine, Chest, UpperChest, Neck, Head, Jaw, Eye, Shoulder, UpperArm, LowerArm, Hand,
    UpperLeg, LowerLeg, Foot, Toes, Thumb, Index, Middle, Ring, Pinky,
}

public enum Side
{
    Left,
    Right,
}

public enum Finger
{
    Thumb, Index, Middle, Ring, Pinky,
}

public enum FingerSegment
{
    Metacarpal, Proximal, Intermediate, Distal, Tip,
}

public static class BipedBones
{
    /// <summary>The bones without which the engine does not call a rig a biped (BipedRig.MinimalBiped).</summary>
    public static IReadOnlyList<BipedBone> Required { get; } = new[]
    {
        BipedBone.Hips, BipedBone.Spine, BipedBone.Head,
        BipedBone.LeftUpperArm, BipedBone.LeftLowerArm, BipedBone.LeftHand,
        BipedBone.RightUpperArm, BipedBone.RightLowerArm, BipedBone.RightHand,
        BipedBone.LeftUpperLeg, BipedBone.LeftLowerLeg, BipedBone.LeftFoot,
        BipedBone.RightUpperLeg, BipedBone.RightLowerLeg, BipedBone.RightFoot,
    };

    public static BipedBone Limb(BoneKind kind, Side side) => (kind, side) switch
    {
        (BoneKind.Shoulder, Side.Left) => BipedBone.LeftShoulder,
        (BoneKind.UpperArm, Side.Left) => BipedBone.LeftUpperArm,
        (BoneKind.LowerArm, Side.Left) => BipedBone.LeftLowerArm,
        (BoneKind.Hand, Side.Left) => BipedBone.LeftHand,
        (BoneKind.UpperLeg, Side.Left) => BipedBone.LeftUpperLeg,
        (BoneKind.LowerLeg, Side.Left) => BipedBone.LeftLowerLeg,
        (BoneKind.Foot, Side.Left) => BipedBone.LeftFoot,
        (BoneKind.Toes, Side.Left) => BipedBone.LeftToes,
        (BoneKind.Eye, Side.Left) => BipedBone.LeftEye,
        (BoneKind.Shoulder, Side.Right) => BipedBone.RightShoulder,
        (BoneKind.UpperArm, Side.Right) => BipedBone.RightUpperArm,
        (BoneKind.LowerArm, Side.Right) => BipedBone.RightLowerArm,
        (BoneKind.Hand, Side.Right) => BipedBone.RightHand,
        (BoneKind.UpperLeg, Side.Right) => BipedBone.RightUpperLeg,
        (BoneKind.LowerLeg, Side.Right) => BipedBone.RightLowerLeg,
        (BoneKind.Foot, Side.Right) => BipedBone.RightFoot,
        (BoneKind.Toes, Side.Right) => BipedBone.RightToes,
        (BoneKind.Eye, Side.Right) => BipedBone.RightEye,
        _ => throw new ArgumentException($"{kind} has no sided bone"),
    };

    /// <summary>The BodyNode of a finger joint; the thumb has no Intermediate.</summary>
    public static BipedBone FingerBone(Finger finger, FingerSegment segment, Side side)
    {
        if (finger == Finger.Thumb && segment == FingerSegment.Intermediate)
            throw new ArgumentException("the thumb has no intermediate segment in a BipedRig");
        int start = side == Side.Left ? (int)BipedBone.LeftThumb_Metacarpal : (int)BipedBone.RightThumb_Metacarpal;
        int offset = finger == Finger.Thumb
            ? segment switch { FingerSegment.Metacarpal => 0, FingerSegment.Proximal => 1, FingerSegment.Distal => 2, _ => 3 }
            : 4 + ((int)finger - 1) * 5 + (int)segment;
        return (BipedBone)(start + offset);
    }

    public static Finger FingerOf(BoneKind kind) => kind switch
    {
        BoneKind.Thumb => Finger.Thumb,
        BoneKind.Index => Finger.Index,
        BoneKind.Middle => Finger.Middle,
        BoneKind.Ring => Finger.Ring,
        BoneKind.Pinky => Finger.Pinky,
        _ => throw new ArgumentException($"{kind} is not a finger"),
    };

    public static BoneKind KindOf(Finger finger) => finger switch
    {
        Finger.Thumb => BoneKind.Thumb,
        Finger.Index => BoneKind.Index,
        Finger.Middle => BoneKind.Middle,
        Finger.Ring => BoneKind.Ring,
        _ => BoneKind.Pinky,
    };

    public static bool IsFinger(BoneKind kind) => kind is BoneKind.Thumb or BoneKind.Index or BoneKind.Middle or BoneKind.Ring or BoneKind.Pinky;

    public static Side Opposite(Side side) => side == Side.Left ? Side.Right : Side.Left;

    /// <summary>The kind and side of a bone, for comparing it with what a node's name says.</summary>
    public static (BoneKind Kind, Side? Side) Describe(BipedBone bone)
    {
        int value = (int)bone;
        if (value <= (int)BipedBone.Jaw)
            return (bone switch
            {
                BipedBone.Hips => BoneKind.Hips,
                BipedBone.Spine => BoneKind.Spine,
                BipedBone.Chest => BoneKind.Chest,
                BipedBone.UpperChest => BoneKind.UpperChest,
                BipedBone.Neck => BoneKind.Neck,
                BipedBone.Head => BoneKind.Head,
                _ => BoneKind.Jaw,
            }, null);
        if (bone == BipedBone.LeftEye) return (BoneKind.Eye, Side.Left);
        if (bone == BipedBone.RightEye) return (BoneKind.Eye, Side.Right);
        if (value >= (int)BipedBone.LeftUpperLeg)
        {
            Side legSide = value >= (int)BipedBone.RightUpperLeg ? Side.Right : Side.Left;
            int legOffset = value - (legSide == Side.Left ? (int)BipedBone.LeftUpperLeg : (int)BipedBone.RightUpperLeg);
            return (new[] { BoneKind.UpperLeg, BoneKind.LowerLeg, BoneKind.Foot, BoneKind.Toes }[legOffset], legSide);
        }
        Side side = value >= (int)BipedBone.RightShoulder ? Side.Right : Side.Left;
        int offset = value - (side == Side.Left ? (int)BipedBone.LeftShoulder : (int)BipedBone.RightShoulder);
        if (offset <= 3)
            return (new[] { BoneKind.Shoulder, BoneKind.UpperArm, BoneKind.LowerArm, BoneKind.Hand }[offset], side);
        int fingerOffset = offset - 5;
        if (fingerOffset < 4)
            return (BoneKind.Thumb, side);
        return (KindOf((Finger)(1 + (fingerOffset - 4) / 5)), side);
    }
}
