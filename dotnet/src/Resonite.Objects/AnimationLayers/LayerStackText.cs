using System.Globalization;
using System.Text;
using Resonite.Assets.Values;
using Resonite.Objects.Text;
using Clip = Resonite.Assets.Animations.Animation;

namespace Resonite.Objects.AnimationLayers;

/// <summary>
/// Writes a layer stack as Resonite Code, with components only (no ProtoFlux), every blend computed by drives on every
/// client from synced inputs:
/// - An Animator per clip writes its tracks into fields by index (Animator.Fields; a null entry is a track left out).
/// - Override, per channel: LinearRotationMapper or LinearMapper3D, TargetMin = the value below, TargetMax = the layer's
///   pose, Source = the layer weight, Target = the next stage. The mapper computes Slerp or Lerp(TargetMin, TargetMax,
///   Clamp01(InverseLerp(SourceMin, SourceMax, weight))), so SourceMax = 1 / mask weight scales the weight by the mask.
/// Each mapper's AllowReverseMapping is written false: on, a write to the driven field would write the weight back.
/// </summary>
public static class LayerStackText
{
    public const string SkeletonSlot = "Skeleton";
    public const string AnimationSlot = "Animation";

    public static string Write(LayerStack stack, Func<Clip, string> clipUrl) => new Writer(LayerPlan.Resolve(stack), clipUrl).Write();

    public static string LayerTitle(string name) => name.EndsWith(" Layer", StringComparison.Ordinal) || name == "Layer" ? name : name + " Layer";

    public static string WeightVariable(LayerStack stack, AnimationLayer layer) => $"{stack.Space}/{LayerPlan.WeightVariable(layer)}";

    private sealed class Writer(LayerPlan plan, Func<Clip, string> clipUrl)
    {
        private const int Root = -1;
        private readonly LayerStack _stack = plan.Stack;
        private readonly Dictionary<int, List<string>> _mappers = [];
        private readonly Dictionary<int, string?[]> _fields = [];

        public string Write()
        {
            if (_stack.BaseClip is { } baseClip)
                _fields[LayerPlan.BaseLayer] = new string?[baseClip.Tracks.Count];
            for (int layer = 0; layer < _stack.Layers.Count; layer++)
                _fields[layer] = new string?[_stack.Layers[layer].Clip.Tracks.Count];
            foreach (var (channel, stages) in plan.Channels)
                WriteChannel(channel, stages);

            var text = new StringBuilder();
            text.AppendLine($"object {RcodeText.Name(_stack.Name)} as layered_object {{");
            text.AppendLine($"  space {_stack.Space}");
            text.AppendLine($"  slot {SkeletonSlot} as skeleton {{");
            WriteChildren(text, Root, "    ");
            text.AppendLine("  }");
            text.AppendLine($"  slot {AnimationSlot} {{");
            if (_stack.BaseClip is { } clip)
                WriteClipSlot(text, LayerPlan.BaseLayer, "Base Layer", clip, null);
            for (int layer = 0; layer < _stack.Layers.Count; layer++)
                WriteClipSlot(text, layer, LayerTitle(_stack.Layers[layer].Name), _stack.Layers[layer].Clip, _stack.Layers[layer]);
            text.AppendLine("  }");
            text.AppendLine("}");
            return text.ToString();
        }

        // Walks a channel's stages from the last to the first: each override's input is the output of the stage before
        // it, and the last stage writes the bone.
        private void WriteChannel(Channel channel, List<Stage> stages)
        {
            string sink = $"@{BoneId(channel.Bone)}.{channel.Member}";
            for (int index = stages.Count - 1; index >= 0; index--)
            {
                var stage = stages[index];
                if (stage.IsBase)
                    _fields[LayerPlan.BaseLayer][stage.Track] = sink;
                else
                    sink = WriteOverride(channel, stage, sink);
            }
        }

        // Returns the field the value below is written into.
        private string WriteOverride(Channel channel, Stage stage, string sink)
        {
            string id = $"override_{stage.Layer}_{channel.Bone}_{channel.Member.ToString().ToLowerInvariant()}";
            string rest = Rest(channel);
            Mapper(stage.Layer, MapperType(channel.Member), id, channel, stage, rest, rest, sink);
            _fields[stage.Layer][stage.Track] = $"@{id}.TargetMax";
            return $"@{id}.TargetMin";
        }

        private void Mapper(int layer, string type, string id, Channel channel, Stage stage, string targetMin, string targetMax, string target) =>
            Add(_mappers, layer, $"{type} as {id} {{ Source = @weight_{layer}.Value; SourceMin = 0; SourceMax = {Float(1f / stage.MaskWeight)}; " +
                $"TargetMin = {targetMin}; TargetMax = {targetMax}; AllowReverseMapping = false; Clamp = true; Target = {target} }}");

        private static string MapperType(ChannelMember member) => member == ChannelMember.Rotation ? "LinearRotationMapper" : "LinearMapper3D";

        private void WriteChildren(StringBuilder text, int parent, string indent)
        {
            for (int bone = 0; bone < _stack.Bones.Count; bone++)
            {
                var description = _stack.Bones[bone];
                if ((description.Parent is null ? Root : plan.BoneIndex[description.Parent]) != parent)
                    continue;
                text.AppendLine($"{indent}slot {RcodeText.Name(description.Name)} as {BoneId(bone)} {{");
                text.AppendLine($"{indent}  Position = {Vector(description.Position)}; Rotation = {Quaternion(description.Rotation)}; Scale = {Vector(description.Scale)}");
                WriteChildren(text, bone, indent + "  ");
                text.AppendLine($"{indent}}}");
            }
        }

        private void WriteClipSlot(StringBuilder text, int layer, string title, Clip clip, AnimationLayer? description)
        {
            string suffix = layer == LayerPlan.BaseLayer ? "base" : layer.ToString(CultureInfo.InvariantCulture);
            text.AppendLine($"    slot {RcodeText.Name(title)} {{");
            if (description is not null)
                text.AppendLine($"      var {WeightVariable(_stack, description)}: float = {Float(description.Weight)} as weight_{layer}");
            text.AppendLine($"      StaticAnimationProvider as clip_{suffix} {{ URL = {RcodeText.String(clipUrl(clip))} }}");
            string fields = string.Join(", ", _fields[layer].Select(field => field ?? "null"));
            text.AppendLine($"      Animator as animator_{suffix} {{ Clip = @clip_{suffix}; Fields = [{fields}] }}");
            if (_mappers.TryGetValue(layer, out var mappers))
            {
                text.AppendLine("      slot Channels {");
                foreach (string mapper in mappers)
                    text.AppendLine("        " + mapper);
                text.AppendLine("      }");
            }
            text.AppendLine("    }");
        }

        private string Rest(Channel channel)
        {
            var bone = _stack.Bones[channel.Bone];
            return channel.Member == ChannelMember.Rotation ? Quaternion(bone.Rotation) : Vector(bone.Vector(channel.Member));
        }

        private static string BoneId(int bone) => $"bone_{bone}";

        private static void Add(Dictionary<int, List<string>> table, int key, string line)
        {
            if (!table.TryGetValue(key, out var list))
                table[key] = list = [];
            list.Add(line);
        }
    }

    private static string Float(float value) => RcodeText.Float(value) ?? throw new LayerStackException([$"{value} is not a finite number"]);

    private static string Vector(Float3 value) => $"float3({Float(value.X)}, {Float(value.Y)}, {Float(value.Z)})";

    private static string Quaternion(FloatQ value) => $"floatQ({Float(value.X)}, {Float(value.Y)}, {Float(value.Z)}, {Float(value.W)})";
}
