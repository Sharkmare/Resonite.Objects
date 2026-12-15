namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>A mapping from names alone, the fallback when structure finds no body and the measure of what names contribute.</summary>
internal static class NameMapper
{
    public static BipedMapping Map(Skeleton skeleton, BoneName[] names)
    {
        var bones = new Dictionary<BipedBone, MappedBone>();
        var notes = new List<string>();
        var order = Enumerable.Range(0, skeleton.Count)
            .Where(node => !names[node].IsHelper && !names[node].IsEnd && names[node].Kind != BoneKind.None)
            .OrderBy(node => skeleton.Depth[node]).ThenBy(node => node).ToList();

        void Add(BipedBone bone, int node, string why)
        {
            if (!bones.ContainsKey(bone))
                bones[bone] = new MappedBone(bone, node, skeleton.Nodes[node].Name, names[node].KindIsWeak ? 0.35 : 0.6,
                    new[] { $"name: '{names[node].Original}' {why}" });
        }

        var spine = order.Where(node => names[node].Kind is BoneKind.Spine or BoneKind.Chest or BoneKind.UpperChest && names[node].Side is null).ToList();
        foreach (int node in order)
            switch (names[node].Kind)
            {
                case BoneKind.Hips or BoneKind.Neck or BoneKind.Head or BoneKind.Jaw when names[node].Side is null:
                    Add(names[node].Kind switch
                    {
                        BoneKind.Hips => BipedBone.Hips,
                        BoneKind.Neck => BipedBone.Neck,
                        BoneKind.Head => BipedBone.Head,
                        _ => BipedBone.Jaw,
                    }, node, $"reads as {names[node].Kind}");
                    break;
                case BoneKind.Chest when names[node].Side is null:
                    Add(BipedBone.Chest, node, "reads as Chest");
                    break;
                case BoneKind.UpperChest when names[node].Side is null:
                    Add(BipedBone.UpperChest, node, "reads as UpperChest");
                    break;
            }
        var spineSlots = new[] { BipedBone.Spine, BipedBone.Chest, BipedBone.UpperChest };
        int slot = 0;
        foreach (int node in spine.Where(node => names[node].Kind == BoneKind.Spine))
        {
            while (slot < spineSlots.Length && bones.ContainsKey(spineSlots[slot]))
                slot++;
            if (slot >= spineSlots.Length)
                break;
            Add(spineSlots[slot], node, $"is spine name {slot + 1} in order");
        }

        foreach (int node in order.Where(node => names[node].Side is not null && !names[node].KindIsWeak))
        {
            BoneName name = names[node];
            if (name.Kind is BoneKind.Shoulder or BoneKind.UpperArm or BoneKind.LowerArm or BoneKind.Hand or BoneKind.UpperLeg
                or BoneKind.LowerLeg or BoneKind.Foot or BoneKind.Toes or BoneKind.Eye)
                Add(BipedBones.Limb(name.Kind, name.Side!.Value), node, $"reads as {name.Side} {name.Kind}");
        }
        // "Arm" and "Leg" alone: the first such name on a side is the upper bone, the next the lower one
        foreach (int node in order.Where(node => names[node].Side is not null && names[node].KindIsWeak))
        {
            BoneName name = names[node];
            (BoneKind upper, BoneKind lower) = name.Kind == BoneKind.UpperArm ? (BoneKind.UpperArm, BoneKind.LowerArm) : (BoneKind.UpperLeg, BoneKind.LowerLeg);
            if (name.Kind is not (BoneKind.UpperArm or BoneKind.UpperLeg))
                continue;
            BipedBone first = BipedBones.Limb(upper, name.Side!.Value), second = BipedBones.Limb(lower, name.Side.Value);
            Add(bones.ContainsKey(first) ? second : first, node, $"reads as {name.Side} {name.Kind}, taken in order");
        }

        foreach (Side side in new[] { Side.Left, Side.Right })
            foreach (BoneKind kind in new[] { BoneKind.Thumb, BoneKind.Index, BoneKind.Middle, BoneKind.Ring, BoneKind.Pinky })
            {
                Finger finger = BipedBones.FingerOf(kind);
                var nodes = order.Where(node => names[node].Kind == kind && names[node].Side == side).ToList();
                FingerSegment[] sequence = finger == Finger.Thumb
                    ? new[] { FingerSegment.Metacarpal, FingerSegment.Proximal, FingerSegment.Distal }
                    : new[] { FingerSegment.Proximal, FingerSegment.Intermediate, FingerSegment.Distal };
                int position = 0;
                foreach (int node in nodes)
                {
                    FingerSegment? segment = names[node].Segment;
                    if (finger == Finger.Thumb && segment == FingerSegment.Intermediate)
                        segment = FingerSegment.Proximal;
                    if (segment is null)
                    {
                        if (position >= sequence.Length)
                            break;
                        segment = sequence[position++];
                    }
                    Add(BipedBones.FingerBone(finger, segment.Value, side), node, $"reads as {side} {kind}, joint {position} in order");
                }
            }
        if (bones.Count == 0)
            notes.Add("no node name reads as a body bone");
        return new BipedMapping(skeleton.Name, bones, null, notes);
    }
}
