using System.Globalization;
using System.Text;
using System.Text.Json;
using Resonite.Assets.Gltf;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

public static partial class GltfPackageWriter
{
    private sealed class SceneRig
    {
        public List<string> Renderers { get; } = [];
        public List<int> Joints { get; } = [];
        public HashSet<int> JointSet { get; } = [];

        public void AddRenderer(string id, IEnumerable<int> joints)
        {
            Renderers.Add(id);
            foreach (int joint in joints)
                if (JointSet.Add(joint))
                    Joints.Add(joint);
        }
    }

    // The engine's import puts one Rig and one material relay on the root.
    private static void RigText(StringBuilder text, SceneRig rig)
    {
        if (rig.Renderers.Count == 0)
            return;
        text.AppendLine($"  Rig {{ Bones = [{string.Join(", ", rig.Joints.Select(JointId).Select(id => "@" + id))}] }}");
        text.AppendLine($"  MeshRendererMaterialRelay {{ Renderers = [{string.Join(", ", rig.Renderers.Select(id => "@" + id))}] }}");
    }

    private static string JointId(int node) => $"joint_{node.ToString(CultureInfo.InvariantCulture)}";

    private static void NodeText(GltfFile file, int nodeIndex, int depth, ScenePlacing placing, GltfPackageOptions options, StringBuilder text, List<string> warnings)
    {
        JsonElement node = file.Item("nodes", nodeIndex);
        string label = Label(node, "node", nodeIndex);
        string indent = new(' ', depth * 2);
        bool named = placing.JointNodes.Contains(nodeIndex) || placing.AnimatedNodes.Contains(nodeIndex);
        text.AppendLine($"{indent}slot {String(label)}{(named ? $" as {GltfAnimationText.AnimatedNodeId(nodeIndex, placing.JointNodes)}" : "")} {{");
        foreach (string line in placing.Transforms[nodeIndex])
            text.AppendLine($"{indent}  {line}");
        if (node.TryGetProperty("mesh", out JsonElement meshElement))
        {
            int meshIndex = meshElement.GetInt32();
            WrittenMesh mesh = placing.Meshes[meshIndex].For(node.TryGetProperty("skin", out JsonElement skin) ? skin.GetInt32() : GltfMeshOptions.NoSkin);
            string members = $"Mesh = @{mesh.Id}; Materials = [{string.Join(", ", placing.MeshMaterials[meshIndex].Select(id => "@" + id))}]";
            if (mesh.BlendShapes > 0 || mesh.JointNodes.Count > 0)
            {
                string id = $"skinned_{Number(nodeIndex)}";
                string bones = mesh.JointNodes.Count > 0 ? $"; Bones = [{string.Join(", ", mesh.JointNodes.Select(JointId).Select(joint => "@" + joint))}]" : "";
                string weights = Weights(file, node, meshIndex, mesh, label, options, warnings, placing.MorphAnimatedNodes.Contains(nodeIndex));
                text.AppendLine(SceneText.SkinnedRendererLine(indent, id, members, bones, weights));
                placing.Rig.AddRenderer(id, mesh.JointNodes);
            }
            else
                text.AppendLine($"{indent}  MeshRenderer {{ {members} }}");
        }
        if (placing.Lights.TryGetValue(nodeIndex, out string? light))
            text.AppendLine($"{indent}  {light}");
        foreach (int child in Indices(node, "children"))
            NodeText(file, child, depth + 1, placing, options, text, warnings);
        text.AppendLine($"{indent}}}");
    }

    // glTF 2.0: a node's weights override its mesh's.
    private static string Weights(GltfFile file, JsonElement node, int meshIndex, WrittenMesh mesh, string label, GltfPackageOptions options, List<string> warnings, bool driven)
    {
        // An Animator drives an element of this list, which has to exist in the text before it can be named.
        string zeros = driven ? $"; BlendShapeWeights = [{string.Join(", ", Enumerable.Repeat("0", mesh.BlendShapes))}]" : "";
        if (DefaultWeights(file, node, meshIndex, label, options) is not { } values)
            return zeros;
        if (values.Length != mesh.BlendShapes)
            warnings.Add($"node {label}: the file gives {values.Length} default morph target weights for {mesh.BlendShapes} blendshapes; the first {Math.Min(values.Length, mesh.BlendShapes)} are written");
        var written = Enumerable.Range(0, mesh.BlendShapes).Select(index => index < values.Length ? values[index] : 0f);
        return $"; BlendShapeWeights = [{string.Join(", ", written.Select(Float))}]";
    }

    private static float[]? DefaultWeights(GltfFile file, JsonElement node, int meshIndex, string label, GltfPackageOptions options)
    {
        if (!options.Follows(GltfFindings.MorphTargetWeights))
            return null;
        JsonElement owner = node.TryGetProperty("weights", out _) ? node : file.Item("meshes", meshIndex);
        return owner.TryGetProperty("weights", out JsonElement weights)
            ? [.. weights.EnumerateArray().Select(weight => weight.ReadSingle($"node {label}: weights"))]
            : null;
    }

    private static void AssetsText(StringBuilder text, List<MeshCopies> meshes, Dictionary<string, (string Label, string Line)> materials, GltfTextureTable textures, IReadOnlyList<WrittenAnimation> animations)
    {
        text.AppendLine("  slot Assets {");
        text.AppendLine("    slot Meshes {");
        foreach (WrittenMesh mesh in meshes.SelectMany(copies => copies.All))
            text.AppendLine($"      slot {String(mesh.Label)} {{ StaticMesh as {mesh.Id} {{ URL = {String(mesh.Url)} }} }}");
        text.AppendLine("    }");
        text.AppendLine("    slot Materials {");
        foreach (var (_, (label, line)) in materials)
        {
            // An override's drivers sit beside its material, one component per line.
            if (!line.Contains('\n'))
            {
                text.AppendLine($"      slot {String(label)} {{ {line} }}");
                continue;
            }
            text.AppendLine($"      slot {String(label)} {{");
            foreach (string component in line.Split('\n'))
                text.AppendLine($"        {component}");
            text.AppendLine("      }");
        }
        text.AppendLine("    }");
        text.AppendLine("    slot Textures {");
        foreach (var texture in textures.Written)
            text.AppendLine($"      slot {String(texture.Label)} {{ {texture.Line} }}");
        text.AppendLine("    }");
        GltfAnimationText.AssetsText(text, animations);
        text.AppendLine("  }");
    }
}
