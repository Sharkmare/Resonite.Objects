using Resonite.Assets.Animations;
using Resonite.Assets.Values;

namespace Resonite.Objects.AnimationLayers;

/// <summary>One bone member some stage writes.</summary>
internal readonly record struct Channel(int Bone, ChannelMember Member);

/// <summary>What one clip contributes to one channel: the base clip (Layer -1) or a layer, through track Track of its clip.</summary>
internal readonly record struct Stage(int Layer, int Track, float MaskWeight, LayerBlend Blend)
{
    public bool IsBase => Layer < 0;
}

/// <summary>A checked layer stack: every problem found at once, then each channel with the stages that write it,
/// in the order they compose (the base clip first, then the layers in their order).</summary>
internal sealed class LayerPlan
{
    public const int BaseLayer = -1;

    private LayerPlan(LayerStack stack, Dictionary<string, int> boneIndex, List<(Channel Channel, List<Stage> Stages)> channels)
    {
        Stack = stack;
        BoneIndex = boneIndex;
        Channels = channels;
    }

    public LayerStack Stack { get; }
    public Dictionary<string, int> BoneIndex { get; }
    public List<(Channel Channel, List<Stage> Stages)> Channels { get; }

    public static LayerPlan Resolve(LayerStack stack)
    {
        var problems = new List<string>();
        if (!DynamicVariableNames.IsValidName(stack.Space))
            problems.Add($"space {stack.Space}: a dynamic variable space name is letters, digits, spaces, '-', '.' and '_'");
        var boneIndex = BoneTable(stack.Bones, problems);

        var stages = new Dictionary<Channel, List<Stage>>();
        if (stack.BaseClip is { } baseClip)
            foreach (var (channel, track) in ClipChannels("the base clip", baseClip, boneIndex, problems))
                stages[channel] = [new Stage(BaseLayer, track, 1f, LayerBlend.Override)];

        var layerNames = new HashSet<string>(StringComparer.Ordinal);
        var variableNames = new HashSet<string>(StringComparer.Ordinal);
        for (int layer = 0; layer < stack.Layers.Count; layer++)
        {
            var description = stack.Layers[layer];
            string label = $"layer {description.Name}";
            if (!layerNames.Add(description.Name))
                problems.Add($"{label}: two layers have this name");
            string variable = WeightVariable(description);
            if (!DynamicVariableNames.IsValidName(variable) || variable == "Weight")
                problems.Add($"{label}: its name gives no valid weight variable name ({variable})");
            else if (!variableNames.Add(variable))
                problems.Add($"{label}: its weight variable {variable} is another layer's too");
            if (!(description.Weight is >= 0f and <= 1f))
                problems.Add($"{label}: weight {description.Weight} is outside 0 to 1");

            var clipChannels = ClipChannels(label, description.Clip, boneIndex, problems);
            var weights = MaskWeights(label, description, clipChannels.Select(found => found.Channel).ToList(), stack.Bones, boneIndex, problems);
            int kept = 0;
            foreach (var (channel, track) in clipChannels)
            {
                float maskWeight = weights(channel);
                if (maskWeight <= 0f)
                    continue;
                kept++;
                if (!stages.TryGetValue(channel, out var list))
                    stages[channel] = list = [];
                list.Add(new Stage(layer, track, maskWeight, description.Blend));
            }
            if (kept == 0 && clipChannels.Count > 0)
                problems.Add($"{label}: its mask leaves none of its clip's channels");
            if (clipChannels.Count == 0)
                problems.Add($"{label}: its clip animates no bone member");
        }

        if (problems.Count > 0)
            throw new LayerStackException(problems);
        var ordered = stages.OrderBy(entry => entry.Key.Bone).ThenBy(entry => entry.Key.Member).Select(entry => (entry.Key, entry.Value)).ToList();
        return new LayerPlan(stack, boneIndex, ordered);
    }

    /// <summary>"Space/&lt;Layer&gt;Weight": the layer name in PascalCase, every character that is not a letter or digit
    /// taken as a word break.</summary>
    public static string WeightVariable(AnimationLayer layer)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (char character in layer.Name + " ")
        {
            if (char.IsLetterOrDigit(character))
            {
                word.Append(word.Length == 0 ? char.ToUpperInvariant(character) : character);
                continue;
            }
            if (word.Length > 0)
                words.Add(word.ToString());
            word.Clear();
        }
        return string.Concat(words) + "Weight";
    }

    public static bool TryMember(string property, out ChannelMember member) => Enum.TryParse(property, ignoreCase: false, out member) && Enum.IsDefined(member);

    private static Dictionary<string, int> BoneTable(IReadOnlyList<RigBone> bones, List<string> problems)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        if (bones.Count == 0)
            problems.Add("the rig has no bones");
        for (int bone = 0; bone < bones.Count; bone++)
        {
            if (string.IsNullOrEmpty(bones[bone].Name))
                problems.Add($"bone {bone} has no name");
            else if (!index.TryAdd(bones[bone].Name, bone))
                problems.Add($"bone {bones[bone].Name}: two bones have this name, and a track finds its bone by name");
            if (!Finite(bones[bone]))
                problems.Add($"bone {bones[bone].Name}: its rest transform is not finite");
        }
        foreach (var bone in bones)
        {
            if (bone.Parent is not null && !index.ContainsKey(bone.Parent))
                problems.Add($"bone {bone.Name}: its parent {bone.Parent} is not a bone of the rig");
            var seen = new HashSet<string>(StringComparer.Ordinal) { bone.Name };
            for (string? parent = bone.Parent; parent is not null && index.TryGetValue(parent, out int next); parent = bones[next].Parent)
                if (!seen.Add(parent))
                {
                    problems.Add($"bone {bone.Name}: its parents loop back to {parent}");
                    break;
                }
        }
        return index;
    }

    private static List<(Channel Channel, int Track)> ClipChannels(string label, Animation clip, Dictionary<string, int> boneIndex, List<string> problems)
    {
        var channels = new List<(Channel, int)>();
        var seen = new HashSet<Channel>();
        for (int track = 0; track < clip.Tracks.Count; track++)
        {
            var description = clip.Tracks[track];
            string where = $"{label}, track {track} ({description.Node}.{description.Property})";
            if (!boneIndex.TryGetValue(description.Node, out int bone))
            {
                problems.Add($"{where}: no bone has this name");
                continue;
            }
            if (!TryMember(description.Property, out var member))
            {
                problems.Add($"{where}: a track here writes Position, Rotation or Scale");
                continue;
            }
            ElementType expected = member == ChannelMember.Rotation ? ElementTypes.Of<FloatQ>() : ElementTypes.Of<Float3>();
            if (description.ElementType != expected)
            {
                problems.Add($"{where}: holds {description.ElementType}, and {member} takes {expected}");
                continue;
            }
            var channel = new Channel(bone, member);
            if (!seen.Add(channel))
                problems.Add($"{where}: an earlier track of this clip writes the same member");
            else
                channels.Add((channel, track));
        }
        return channels;
    }

    // A mask key is a bone name, or a bone name and member joined by '.'; the more specific key wins. A bone name
    // containing '.' is matched as a bone first.
    private static Func<Channel, float> MaskWeights(string label, AnimationLayer layer, List<Channel> clipChannels, IReadOnlyList<RigBone> bones,
        Dictionary<string, int> boneIndex, List<string> problems)
    {
        if (layer.Mask is null)
            return _ => 1f;
        var byBone = new Dictionary<int, float>();
        var byChannel = new Dictionary<Channel, float>();
        foreach (var (key, weight) in layer.Mask)
        {
            if (!(weight is >= 0f and <= 1f))
                problems.Add($"{label}: mask weight {weight} for {key} is outside 0 to 1");
            if (boneIndex.TryGetValue(key, out int bone))
            {
                if (!clipChannels.Any(channel => channel.Bone == bone))
                    problems.Add($"{label}: the mask names {key}, which its clip does not animate");
                byBone[bone] = weight;
                continue;
            }
            int dot = key.LastIndexOf('.');
            if (dot > 0 && boneIndex.TryGetValue(key[..dot], out bone) && TryMember(key[(dot + 1)..], out var member))
            {
                var channel = new Channel(bone, member);
                if (!clipChannels.Contains(channel))
                    problems.Add($"{label}: the mask names {key}, which its clip does not animate");
                byChannel[channel] = weight;
                continue;
            }
            problems.Add($"{label}: the mask names {key}, which is no bone, nor a bone and Position, Rotation or Scale");
        }
        return channel => byChannel.TryGetValue(channel, out float exact) ? exact : byBone.TryGetValue(channel.Bone, out float whole) ? whole : 0f;
    }

    private static bool Finite(RigBone bone) =>
        new[] { bone.Position.X, bone.Position.Y, bone.Position.Z, bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W, bone.Scale.X, bone.Scale.Y, bone.Scale.Z }.All(float.IsFinite);
}

/// <summary>A name DynamicVariableHelper.IsValidName accepts, held to the narrower set this writer uses: letters,
/// digits, spaces, '-', '.' and '_' (the engine refuses symbols, punctuation and other white space).</summary>
internal static class DynamicVariableNames
{
    public static bool IsValidName(string name) =>
        name.Length > 0 && name.All(character => char.IsLetterOrDigit(character) || character is ' ' or '-' or '.' or '_');
}
