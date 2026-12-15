using Resonite.Assets.Values;
using Clip = Resonite.Assets.Animations.Animation;

namespace Resonite.Objects.AnimationLayers;

public enum LayerBlend
{
    // bone = lerp(below, layer pose, weight): Unity's Override layer
    Override,
}

// The slot members an animation track can write. The track's Property names one of them.
public enum ChannelMember
{
    Position,
    Rotation,
    Scale,
}

/// <summary>One bone of the rig: a slot under its parent (null for a root, under the object's Skeleton slot) with
/// its rest transform. A bone that no stage drives keeps this transform.</summary>
public sealed record RigBone(string Name, string? Parent, Float3 Position, FloatQ Rotation, Float3 Scale)
{
    public static readonly Float3 Zero = new(0, 0, 0);
    public static readonly Float3 One = new(1, 1, 1);
    public static readonly FloatQ Identity = new(0, 0, 0, 1);

    public Float3 Vector(ChannelMember member) => member == ChannelMember.Scale ? Scale : Position;
}

/// <summary>A layer over the ones before it. The clip's tracks name bones (Node) and slot members (Property). The mask
/// maps a bone name, or a bone and member as "Bone.Rotation", to a weight from 0 to 1; a channel the mask does not
/// name is left to the layers below. A null mask takes every channel of the clip at weight 1.</summary>
public sealed record AnimationLayer(string Name, LayerBlend Blend, Clip Clip, float Weight = 1f, IReadOnlyDictionary<string, float>? Mask = null);

/// <summary>A rig, the clip that poses it (optional), and the layers over that clip, first to last. Space is the
/// dynamic variable space that holds each layer's weight as "Space/&lt;Layer&gt;Weight": what plays the clips and
/// moves the weights at run time writes those variables by name.</summary>
public sealed record LayerStack(string Name, string Space, IReadOnlyList<RigBone> Bones, Clip? BaseClip, IReadOnlyList<AnimationLayer> Layers);

public sealed class LayerStackException(IReadOnlyList<string> problems)
    : Exception("the layer stack cannot be written:\n" + string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}
