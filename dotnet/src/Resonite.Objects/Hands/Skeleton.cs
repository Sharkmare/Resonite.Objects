using Resonite.Assets.Values;

namespace Resonite.Objects.Hands;

/// <summary>A bone as a slot holds it: a parent and a local position, rotation and scale.</summary>
public sealed record SkeletonBone(string Name, int Parent, Double3 Position, DoubleQ Rotation, Double3 Scale);

/// <summary>A bone hierarchy at rest, composing world transforms parent first as Slot.LocalToGlobal does.</summary>
public sealed class Skeleton
{
    private readonly List<int>[] children;
    private readonly Dictionary<string, int> indexByName = new(StringComparer.Ordinal);

    public Skeleton(IReadOnlyList<SkeletonBone> bones)
    {
        Bones = bones;
        children = [.. bones.Select(_ => new List<int>())];
        for (int bone = 0; bone < bones.Count; bone++)
        {
            int parent = bones[bone].Parent;
            if (parent >= bones.Count || parent < -1)
                throw new ArgumentException($"Bone '{bones[bone].Name}' names parent {parent}; the skeleton has {bones.Count} bones.");
            if (parent >= 0)
                children[parent].Add(bone);
            indexByName.TryAdd(bones[bone].Name, bone);
        }
        foreach (int bone in Enumerable.Range(0, bones.Count))
        {
            if (IsDescendant(bones[bone].Parent, bone))
                throw new ArgumentException($"Bone '{bones[bone].Name}' is its own ancestor.");
        }
    }

    public IReadOnlyList<SkeletonBone> Bones { get; }

    public IReadOnlyList<int> Children(int bone) => children[bone];

    public int IndexOf(string name) =>
        indexByName.TryGetValue(name, out int index) ? index : throw new KeyNotFoundException($"The skeleton has no bone '{name}'.");

    public bool TryIndexOf(string name, out int index) => indexByName.TryGetValue(name, out index);

    public bool IsDescendant(int bone, int ancestor)
    {
        for (int current = bone; current >= 0; current = Bones[current].Parent)
        {
            if (current == ancestor)
                return true;
        }
        return false;
    }

    public IEnumerable<int> Subtree(int root)
    {
        var pending = new Stack<int>([root]);
        while (pending.Count > 0)
        {
            int bone = pending.Pop();
            yield return bone;
            foreach (int child in children[bone])
                pending.Push(child);
        }
    }

    public DoubleQ LocalRotation(int bone, IReadOnlyDictionary<int, DoubleQ>? pose) =>
        pose is not null && pose.TryGetValue(bone, out DoubleQ rotation) ? rotation : Bones[bone].Rotation;

    public Double4x4[] WorldMatrices(IReadOnlyDictionary<int, DoubleQ>? pose = null)
    {
        var world = new Double4x4?[Bones.Count];
        var result = new Double4x4[Bones.Count];
        for (int bone = 0; bone < Bones.Count; bone++)
            result[bone] = World(bone);
        return result;

        Double4x4 World(int bone)
        {
            if (world[bone] is Double4x4 known)
                return known;
            SkeletonBone entry = Bones[bone];
            Double4x4 local = Double4x4.Trs(entry.Position, LocalRotation(bone, pose), entry.Scale);
            Double4x4 computed = entry.Parent < 0 ? local : World(entry.Parent) * local;
            world[bone] = computed;
            return computed;
        }
    }

    /// <summary>Local rotations multiplied from the root, the engine's matrix while every scale is positive.</summary>
    public DoubleQ GlobalRotation(int bone, IReadOnlyDictionary<int, DoubleQ>? pose = null)
    {
        DoubleQ rotation = DoubleQ.Identity;
        for (int current = bone; current >= 0; current = Bones[current].Parent)
            rotation = LocalRotation(current, pose) * rotation;
        return rotation;
    }
}
