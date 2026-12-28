using System.Text;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import;

// The Resonite Code the glTF and FBX package writers both write.
internal static class SceneText
{
    public static string AnimatorLine(IEnumerable<string> fields) =>
        $"  Animator as animator {{ Clip = @animation_0; Fields = [{string.Join(", ", fields)}] }}";

    public static void AnimationSlots(StringBuilder text, IReadOnlyList<(string Label, string Url)> animations)
    {
        if (animations.Count == 0)
            return;
        text.AppendLine("    slot Animations {");
        for (int index = 0; index < animations.Count; index++)
            text.AppendLine($"      slot {String(animations[index].Label)} {{ StaticAnimationProvider as animation_{index} {{ URL = {String(animations[index].Url)} }} }}");
        text.AppendLine("    }");
    }

    public static string SkinnedRendererLine(string indent, string id, string members, string bones, string weights) =>
        $"{indent}  SkinnedMeshRenderer as {id} {{ {members}; BoundsComputeMethod = Static{bones}{weights} }}";
}
