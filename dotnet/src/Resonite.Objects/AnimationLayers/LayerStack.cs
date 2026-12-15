using Resonite.Assets.Values;
using Clip = Resonite.Assets.Animations.Animation;

namespace Resonite.Objects.AnimationLayers;

public enum LayerBlend
{
    // bone = lerp(below, layer pose, weight): Unity's Override layer
    Override,
}

// The slot members an animation track's Property can name.
public enum ChannelMember
{
    Position,
    Rotation,
    Scale,
}

/// <summary>One bone of the rig with the rest transform a bone that no stage drives keeps.</summary>
public sealed record RigBone(string Name, string? Parent, Float3 Position, FloatQ Rotation, Float3 Scale)
{
    public static readonly Float3 Zero = new(0, 0, 0);
    public static readonly Float3 One = new(1, 1, 1);
    public static readonly FloatQ Identity = new(0, 0, 0, 1);

    public Float3 Vector(ChannelMember member) => member == ChannelMember.Scale ? Scale : Position;
}

/// <summary>A layer over those below, whose Mask maps a bone or "Elbow.Rotation" to a weight from 0 to 1.</summary>
public sealed record AnimationLayer(string Name, LayerBlend Blend, Clip Clip, float Weight = 1f, IReadOnlyDictionary<string, float>? Mask = null);

/// <summary>A rig, its base clip and layers, with weights in Space as "Arm/ReachWeight" for behaviour to write.</summary>
public sealed record LayerStack(string Name, string Space, IReadOnlyList<RigBone> Bones, Clip? BaseClip, IReadOnlyList<AnimationLayer> Layers);

public sealed class LayerStackException(IReadOnlyList<string> problems)
    : Exception("the layer stack cannot be written:\n" + string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}
