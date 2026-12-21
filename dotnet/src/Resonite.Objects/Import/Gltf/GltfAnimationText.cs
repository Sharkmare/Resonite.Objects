using System.Globalization;
using System.Text.Json;
using Resonite.Assets.Animations;
using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using Resonite.Assets.Packages;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>One glTF animation written into the package.</summary>
internal sealed record WrittenAnimation(string Label, string Url, GltfAnimationConversion Conversion);

/// <summary>The animations of a glTF file as AnimX assets, and the Animator that plays the first.</summary>
internal static class GltfAnimationText
{
    public static IReadOnlyList<WrittenAnimation> Write(GltfFile file, ResonitePackageWriter package, GltfPackageOptions options, List<ConversionLoss> losses, List<string> refusals)
    {
        var written = new List<WrittenAnimation>();
        for (int animation = 0; animation < file.Count("animations"); animation++)
        {
            string label = GltfPackageWriter.Label(file.Item("animations", animation), "animation", animation);
            try
            {
                var conversion = GltfToAnimation.Convert(file, new GltfAnimationOptions { AnimationIndex = animation, AllowedLosses = options.AnimationLosses, SubdivideLinearRotations = options.SubdivideLinearRotations });
                string url = PackageLayout.AssetUrl(package.WriteAsset(AnimXFormat.ToArray(conversion.Animation)));
                written.Add(new WrittenAnimation(label, url, conversion));
                losses.AddRange(conversion.Losses);
            }
            catch (LossRefusedException refused)
            {
                string keepMotion = refused.Losses.Any(loss => loss.Name == GltfToAnimation.RotationLinearNlerp) ? " SubdivideLinearRotations keeps the motion of linear rotations instead." : "";
                refusals.Add($"animation {label}: {refused.Message} Accept them with their names in AnimationLosses.{keepMotion}");
            }
            catch (InvalidDataException invalid)
            {
                refusals.Add($"animation {label}: {invalid.Message}");
            }
        }
        return written;
    }

    public static string AnimatedNodeId(int node, IReadOnlySet<int> jointNodes) => jointNodes.Contains(node) ? $"joint_{Number(node)}" : $"animated_{Number(node)}";

    public static IReadOnlySet<int> MorphAnimatedNodes(IReadOnlyList<WrittenAnimation> animations) =>
        animations.Count == 0 ? new HashSet<int>() : animations[0].Conversion.Targets.Where(target => target.Path == GltfAnimationPath.Weights).Select(target => target.NodeIndex).ToHashSet();

    public static IReadOnlySet<int> AnimatedNodes(IReadOnlyList<WrittenAnimation> animations) =>
        animations.Count == 0 ? new HashSet<int>() : animations[0].Conversion.Targets.Where(target => target.Path != GltfAnimationPath.Weights).Select(target => target.NodeIndex).ToHashSet();

    // The Animator saves with a field per track of the first clip, the way the engine's import sets it up.
    public static string AnimatorLine(IReadOnlyList<WrittenAnimation> animations, IReadOnlySet<int> jointNodes)
    {
        var fields = animations[0].Conversion.Targets.Select(target => FieldOf(target, jointNodes)).ToList();
        return $"  Animator as animator {{ Clip = @animation_0; Fields = [{string.Join(", ", fields)}] }}";
    }

    private static string FieldOf(GltfAnimationTarget target, IReadOnlySet<int> jointNodes) => target.Path switch
    {
        GltfAnimationPath.Translation => $"@{AnimatedNodeId(target.NodeIndex, jointNodes)}.Position",
        GltfAnimationPath.Rotation => $"@{AnimatedNodeId(target.NodeIndex, jointNodes)}.Rotation",
        GltfAnimationPath.Scale => $"@{AnimatedNodeId(target.NodeIndex, jointNodes)}.Scale",
        _ => $"@skinned_{Number(target.NodeIndex)}.BlendShapeWeights[{Number(target.MorphTargetIndex ?? 0)}]",
    };

    // The Animator drives BlendShapeWeights[N] of the node renderer, which must hold that blendshape.
    public static void RefuseMorphWeightsWithNoBlendShape(GltfFile file, IReadOnlyList<WrittenAnimation> animations, IReadOnlyList<int> blendShapeCounts, List<string> refusals)
    {
        if (animations.Count == 0)
            return;
        foreach (var target in animations[0].Conversion.Targets.Where(target => target.Path == GltfAnimationPath.Weights))
        {
            JsonElement node = file.Item("nodes", target.NodeIndex);
            int blendShapes = node.TryGetProperty("mesh", out JsonElement mesh) ? blendShapeCounts[mesh.GetInt32()] : 0;
            if ((target.MorphTargetIndex ?? 0) >= blendShapes)
                refusals.Add($"animation {animations[0].Label}: node {target.NodeName} has a weight track for morph target {Number(target.MorphTargetIndex ?? 0)}, and its mesh has {Number(blendShapes)} blendshapes");
        }
    }

    public static void AssetsText(System.Text.StringBuilder text, IReadOnlyList<WrittenAnimation> animations)
    {
        if (animations.Count == 0)
            return;
        text.AppendLine("    slot Animations {");
        for (int animation = 0; animation < animations.Count; animation++)
            text.AppendLine($"      slot {String(animations[animation].Label)} {{ StaticAnimationProvider as animation_{animation} {{ URL = {String(animations[animation].Url)} }} }}");
        text.AppendLine("    }");
    }

    /// <summary>Each difference from the engine's own import, as a line starting with its finding id.</summary>
    public static IEnumerable<string> Findings(GltfFile file, IReadOnlyList<WrittenAnimation> animations)
    {
        if (animations.Count == 0)
            yield break;
        yield return $"{GltfReportFindings.AnimatorSavedStopped}: the Animator is saved stopped at position 0 and not looping, since a playback state is not written; the engine's import sets it looping";
        if (animations.Count > 1)
            yield return $"{GltfReportFindings.AnimationOnlyFirstPlays}: the Animator plays the first of {Number(animations.Count)} animations and the others are assets under Animations; the engine's import does the same";
        for (int index = 0; index < animations.Count; index++)
        {
            WrittenAnimation animation = animations[index];
            string where = $"animation {animation.Label}";
            int stepChannels = ChannelsWith(file, index, "STEP"), cubicChannels = ChannelsWith(file, index, "CUBICSPLINE");
            if (stepChannels > 0)
                yield return $"{GltfReportFindings.AnimationStepKept}: {where}: {Number(stepChannels)} STEP channels hold their value until the next key; the engine's import keeps the keys and plays them Linear";
            if (cubicChannels > 0)
                yield return $"{GltfReportFindings.AnimationCubicSplineKept}: {where}: {Number(cubicChannels)} CUBICSPLINE channels are cubic Bezier curves with their tangents; the engine's import plays the keys Linear and drops the tangents";
            int morphTracks = animation.Conversion.Targets.Count(target => target.Path == GltfAnimationPath.Weights);
            if (morphTracks > 0)
                yield return $"{GltfReportFindings.AnimationMorphWeightsDriven}: {where}: {Number(morphTracks)} morph weight tracks are in the clip" + (index == 0 ? " and drive BlendShapeWeights; the engine's import makes no track for them" : " and are driven only when the clip is the Animator's");
            int padding = PaddingTracks(animation.Conversion.Targets);
            if (padding > 0)
                yield return $"{GltfReportFindings.AnimationNoPaddingTracks}: {where}: {Number(padding)} Position, Rotation or Scale tracks of animated nodes are not written; the engine's import adds a one key track for each, holding the node's rest";
            if (animation.Conversion.AddedRotationKeys > 0)
                yield return $"{GltfReportFindings.AnimationRotationsSubdivided}: {where}: {Number(animation.Conversion.AddedRotationKeys)} slerp keys are added inside linear rotation segments, so the engine's nlerp follows the file's slerp; the engine's import plays the keys as they are";
            if (animation.Conversion.Animation.GlobalDuration <= 0f)
                yield return $"{GltfReportFindings.AnimationZeroLengthKept}: {where}: the clip is {animation.Conversion.Animation.GlobalDuration.ToString(CultureInfo.InvariantCulture)} seconds long and is written; the engine's import skips it";
        }
    }

    private static int PaddingTracks(IReadOnlyList<GltfAnimationTarget> targets) =>
        targets.Where(target => target.Path != GltfAnimationPath.Weights).GroupBy(target => target.NodeIndex).Sum(node => 3 - node.Select(target => target.Path).Distinct().Count());

    private static int ChannelsWith(GltfFile file, int animationIndex, string interpolation)
    {
        JsonElement animation = file.Item("animations", animationIndex);
        JsonElement samplers = animation.GetProperty("samplers");
        int count = 0;
        foreach (JsonElement channel in animation.GetProperty("channels").EnumerateArray())
        {
            JsonElement target = channel.GetProperty("target");
            if (!target.TryGetProperty("node", out _) || target.GetProperty("path").GetString() == "pointer")
                continue;
            JsonElement sampler = samplers[channel.GetProperty("sampler").GetInt32()];
            string named = sampler.TryGetProperty("interpolation", out JsonElement value) ? value.GetString() ?? "LINEAR" : "LINEAR";
            if (named == interpolation)
                count++;
        }
        return count;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
