using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>Which evidence the mapper may use; the single kinds exist to measure what each contributes.</summary>
[Flags]
public enum BoneEvidence
{
    Names = 1,
    Structure = 2,
    Both = Names | Structure,
}

/// <summary>One mapped bone with a confidence for ranking and review (not a calibrated probability) and its evidence in words.</summary>
public sealed record MappedBone(BipedBone Bone, int Node, string NodeName, double Confidence, IReadOnlyList<string> Evidence);

/// <summary>The body's axes as unit vectors in the skeleton's left-handed frame.</summary>
public sealed record BodyFrame(Vector3 Up, Vector3 Forward, Vector3 Right, float Height, IReadOnlyList<string> Evidence);

public sealed class BipedMapping
{
    public BipedMapping(string skeletonName, IReadOnlyDictionary<BipedBone, MappedBone> bones, BodyFrame? frame, IReadOnlyList<string> notes)
    {
        SkeletonName = skeletonName;
        Bones = bones;
        Frame = frame;
        Notes = notes;
    }

    public string SkeletonName { get; }
    public IReadOnlyDictionary<BipedBone, MappedBone> Bones { get; }
    public BodyFrame? Frame { get; }

    /// <summary>Why something was not mapped or was mapped against a name, in words.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>True when every bone the engine requires of a biped is mapped.</summary>
    public bool IsBiped => BipedBones.Required.All(Bones.ContainsKey);

    public int? NodeOf(BipedBone bone) => Bones.TryGetValue(bone, out MappedBone? mapped) ? mapped.Node : null;
}
