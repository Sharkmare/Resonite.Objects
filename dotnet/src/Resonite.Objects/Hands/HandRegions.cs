namespace Resonite.Objects.Hands;

/// <summary>The parts of one hand's skin by each vertex's dominant bone, fixed by the skin and reused for every pose.</summary>
public sealed class HandRegions
{
    /// <summary>Levels above the hand bone the depth surface reaches, so the skin stays closed past the wrist.</summary>
    public const int ArmLevels = 2;

    public HandRegions(Skeleton skeleton, SkinnedMesh mesh, HandRig rig)
    {
        Rig = rig;
        int[] dominant = mesh.DominantBone;
        int[] triangles = mesh.Triangles;

        PalmVertices = [.. Enumerable.Range(0, mesh.VertexCount).Where(v => dominant[v] == rig.Hand)];
        PalmTriangles = TrianglesWithin(triangles, v => dominant[v] == rig.Hand);

        int armRoot = rig.Hand;
        for (int level = 0; level < ArmLevels && skeleton.Bones[armRoot].Parent >= 0; level++)
            armRoot = skeleton.Bones[armRoot].Parent;
        var armBones = skeleton.Subtree(armRoot).ToHashSet();
        bool InArm(int vertex) => dominant[vertex] >= 0 && armBones.Contains(dominant[vertex]);
        ArmVertices = [.. Enumerable.Range(0, mesh.VertexCount).Where(InArm)];

        var fingerOfBone = new Dictionary<int, Finger>();
        foreach ((Finger finger, FingerChain chain) in rig.Fingers)
        {
            if (!chain.IsValid)
                continue;
            var movingBones = new HashSet<int>();
            var measuredBones = new HashSet<int>();
            foreach ((Segment segment, int bone) in chain.Driven())
            {
                if (segment == Segment.Metacarpal)
                    continue;
                foreach (int inSubtree in skeleton.Subtree(bone))
                {
                    movingBones.Add(inSubtree);
                    if (segment != Segment.Proximal)
                        measuredBones.Add(inSubtree);
                }
            }
            foreach (int bone in movingBones)
                fingerOfBone.TryAdd(bone, finger);

            // The tip is the last driven segment that owns skin.
            int[] tipVertices = [];
            int tipBone = -1;
            foreach ((_, int bone) in chain.Driven().Reverse())
            {
                tipVertices = [.. Enumerable.Range(0, mesh.VertexCount).Where(v => dominant[v] == bone)];
                tipBone = bone;
                if (tipVertices.Length > 0)
                    break;
            }
            int[] fingerVertices = [.. Enumerable.Range(0, mesh.VertexCount).Where(v => dominant[v] >= 0 && movingBones.Contains(dominant[v]))];
            var fingerVertexSet = fingerVertices.ToHashSet();
            Fingers[finger] = new FingerRegion(
                finger,
                tipBone,
                tipVertices,
                TrianglesWithin(triangles, v => dominant[v] == tipBone),
                fingerVertices,
                [.. Enumerable.Range(0, mesh.VertexCount).Where(v => dominant[v] >= 0 && measuredBones.Contains(dominant[v]))],
                TrianglesWithin(triangles, v => InArm(v) && !fingerVertexSet.Contains(v)));
        }

        TriangleOwner = new Finger?[mesh.TriangleCount];
        for (int triangle = 0; triangle < mesh.TriangleCount; triangle++)
        {
            // A triangle belongs to a finger when most of its corners do.
            var owners = Enumerable.Range(0, 3)
                .Select(corner => fingerOfBone.TryGetValue(dominant[triangles[triangle * 3 + corner]], out Finger f) ? f : (Finger?)null)
                .Where(owner => owner is not null)
                .GroupBy(owner => owner)
                .FirstOrDefault(group => group.Count() >= 2);
            TriangleOwner[triangle] = owners?.Key;
        }
    }

    public HandRig Rig { get; }
    public int[] PalmVertices { get; }
    public int[] PalmTriangles { get; }
    /// <summary>The hand and arm skin every finger's depth surface is drawn from.</summary>
    public int[] ArmVertices { get; }
    public Dictionary<Finger, FingerRegion> Fingers { get; } = [];

    /// <summary>The finger each triangle mostly belongs to, or null.</summary>
    public Finger?[] TriangleOwner { get; }

    private static int[] TrianglesWithin(int[] triangles, Func<int, bool> contains)
    {
        var selected = new List<int>();
        for (int triangle = 0; triangle < triangles.Length / 3; triangle++)
        {
            if (contains(triangles[triangle * 3]) && contains(triangles[triangle * 3 + 1]) && contains(triangles[triangle * 3 + 2]))
                selected.Add(triangle);
        }
        return [.. selected];
    }
}

/// <summary>One finger's skin: the tip crossed with the palm, the moving part left out of its depth surface, and the part past the proximal that is measured.</summary>
public sealed record FingerRegion(
    Finger Finger,
    int TipBone,
    int[] TipVertices,
    int[] TipTriangles,
    int[] FingerVertices,
    int[] MeasuredVertices,
    int[] Surface);
