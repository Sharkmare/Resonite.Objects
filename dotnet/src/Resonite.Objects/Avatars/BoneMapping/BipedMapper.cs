using System.Globalization;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>Maps a humanoid skeleton onto BipedRig bones by structure (ARCHITECTURE.md, "Bone mapping").</summary>
public static class BipedMapper
{
    /// <summary>Receives a line per frame the structure solver tried and why it was dropped or what it cost.</summary>
    public static Action<string>? Trace { get; set; }

    public static BipedMapping Map(Skeleton skeleton, BoneEvidence evidence = BoneEvidence.Both, BodyProportions? proportions = null)
    {
        if (skeleton.Count == 0)
            return new BipedMapping(skeleton.Name, new Dictionary<BipedBone, MappedBone>(), null, new[] { "the skeleton has no nodes" });
        BoneName[] names = skeleton.Nodes.Select(node => BoneName.Read(node.Name)).ToArray();
        if (!evidence.HasFlag(BoneEvidence.Structure))
            return NameMapper.Map(skeleton, names);
        proportions?.Validate();
        var solver = new StructureSolver(skeleton, names, evidence.HasFlag(BoneEvidence.Names), proportions ?? BodyProportions.Default);
        BipedMapping? mapped = solver.Solve();
        if (mapped is not null)
            return mapped;
        if (evidence.HasFlag(BoneEvidence.Names))
        {
            BipedMapping byName = NameMapper.Map(skeleton, names);
            return new BipedMapping(byName.SkeletonName, byName.Bones, null,
                byName.Notes.Prepend("structure found no body (no mirrored legs and arms); the mapping is from names alone").ToList());
        }
        return new BipedMapping(skeleton.Name, new Dictionary<BipedBone, MappedBone>(), null,
            new[] { "structure found no body (no mirrored legs and arms) and names were not allowed" });
    }

    internal static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
