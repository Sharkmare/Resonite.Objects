using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>Which way a skeleton's axes turn: Resonite and Unity are left handed, glTF and Blender right.</summary>
public enum Handedness
{
    Left,
    Right,
}

/// <summary>One transform of a skeleton: name, parent index (-1 for a root) and local rest transform.</summary>
public sealed record SkeletonNode(string Name, int Parent, Vector3 Position, Quaternion Rotation, Vector3 Scale);

/// <summary>A tree of rest transforms in any order, holding the body and whatever else the model carries.</summary>
public sealed class Skeleton
{
    public Skeleton(string name, IReadOnlyList<SkeletonNode> nodes, Handedness handedness = Handedness.Left)
    {
        Name = name;
        Nodes = nodes;
        Handedness = handedness;
        Children = new List<int>[nodes.Count];
        for (int index = 0; index < nodes.Count; index++)
            Children[index] = new List<int>();
        for (int index = 0; index < nodes.Count; index++)
        {
            int parent = nodes[index].Parent;
            if (parent >= nodes.Count || parent == index)
                throw new ArgumentException($"node {index} ({nodes[index].Name}) names parent {parent}, which is not a node");
            SkeletonNode node = nodes[index];
            Require(float.IsFinite(node.Position.LengthSquared()), index, "position", node.Position);
            Require(float.IsFinite(node.Rotation.LengthSquared()), index, "rotation", node.Rotation);
            Require(float.IsFinite(node.Scale.LengthSquared()), index, "scale", node.Scale);
            if (parent >= 0)
                Children[parent].Add(index);
        }
        Depth = new int[nodes.Count];
        WorldPositions = ComputeWorldPositions();
        for (int index = 0; index < nodes.Count; index++)
            Require(float.IsFinite(WorldPositions[index].LengthSquared()), index, "world position", WorldPositions[index]);
    }

    private void Require(bool measurable, int index, string member, object value)
    {
        if (!measurable)
            throw new ArgumentException(FormattableString.Invariant($"node {index} ({Nodes[index].Name}): its {member} {value} is too large or not a number"));
    }

    public string Name { get; }
    public IReadOnlyList<SkeletonNode> Nodes { get; }
    public Handedness Handedness { get; }
    public List<int>[] Children { get; }
    public int[] Depth { get; }

    /// <summary>Rest positions in a left-handed frame: a right-handed skeleton has its Z negated.</summary>
    public Vector3[] WorldPositions { get; }

    public int Count => Nodes.Count;

    public int Parent(int node) => Nodes[node].Parent;

    public bool IsAncestor(int ancestor, int node)
    {
        for (int current = Parent(node); current >= 0; current = Parent(current))
            if (current == ancestor)
                return true;
        return false;
    }

    /// <summary>The nodes below <paramref name="ancestor"/> down to <paramref name="node"/>, or null when it is not an ancestor.</summary>
    public List<int>? PathBelow(int ancestor, int node)
    {
        var path = new List<int>();
        for (int current = node; current != ancestor; current = Parent(current))
        {
            if (current < 0)
                return null;
            path.Add(current);
        }
        path.Reverse();
        return path;
    }

    public int LowestCommonAncestor(IEnumerable<int> nodes)
    {
        int? common = null;
        foreach (int node in nodes)
        {
            if (common is null)
            {
                common = node;
                continue;
            }
            var ancestors = new HashSet<int>();
            for (int current = common.Value; current >= 0; current = Parent(current))
                ancestors.Add(current);
            int meeting = node;
            while (meeting >= 0 && !ancestors.Contains(meeting))
                meeting = Parent(meeting);
            if (meeting < 0)
                return -1;
            common = meeting;
        }
        return common ?? -1;
    }

    public IEnumerable<int> Descendants(int node)
    {
        var stack = new Stack<int>(Children[node]);
        while (stack.Count > 0)
        {
            int current = stack.Pop();
            yield return current;
            foreach (int child in Children[current])
                stack.Push(child);
        }
    }

    private Vector3[] ComputeWorldPositions()
    {
        var world = new Matrix4x4?[Nodes.Count];
        var positions = new Vector3[Nodes.Count];
        for (int index = 0; index < Nodes.Count; index++)
            positions[index] = Resolve(index, world, 0).Translation;
        if (Handedness == Handedness.Right)
            for (int index = 0; index < positions.Length; index++)
                positions[index].Z = -positions[index].Z;
        return positions;
    }

    private Matrix4x4 Resolve(int index, Matrix4x4?[] world, int guard)
    {
        if (world[index] is { } known)
            return known;
        if (guard > Nodes.Count)
            throw new ArgumentException($"the parent links of {Nodes[index].Name} form a cycle");
        SkeletonNode node = Nodes[index];
        Quaternion rotation = node.Rotation.LengthSquared() > 0 ? Quaternion.Normalize(node.Rotation) : Quaternion.Identity;
        // row-vector convention: a point is scaled, then rotated, then moved, then carried by the parent
        Matrix4x4 local = Matrix4x4.CreateScale(node.Scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(node.Position);
        Matrix4x4 result = local;
        if (node.Parent >= 0)
        {
            result = local * Resolve(node.Parent, world, guard + 1);
            Depth[index] = Depth[node.Parent] + 1;
        }
        world[index] = result;
        return result;
    }
}
