using System.Globalization;
using System.Text;
using System.Text.Json;
using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using Resonite.Assets.Meshes;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>The object as Resonite Code, its check, the mesh and animation conversion losses and the warnings.</summary>
public sealed record GltfPackageResult(string Text, CheckResult Check, IReadOnlyList<ConversionLoss> MeshLosses, IReadOnlyList<string> Warnings, IReadOnlyList<ConversionLoss>? AnimationLosses = null);

/// <summary>Writes a static glTF scene as a ResonitePackage, every mesh and image included.</summary>
public static class GltfPackageWriter
{
    private const int TrianglesMode = 4, TriangleStripMode = 5, TriangleFanMode = 6, PointsMode = 0;
    private const string LightsExtension = "KHR_lights_punctual";

    public static GltfPackageResult Write(string gltfPath, string packagePath, Catalog catalog, SaveProfile profile, GltfPackageOptions? options = null)
    {
        options ??= new GltfPackageOptions();
        options.Validate();
        using GltfFile file = GltfFile.Read(gltfPath);
        string baseDirectory = Path.GetDirectoryName(Path.GetFullPath(gltfPath))!;
        var refusals = new List<string>();
        var warnings = new List<string>();
        // What this version cannot carry is refused before any conversion, so the reasons come together.
        RefuseWhatTheSceneCannotCarry(file, options, refusals, warnings);
        IReadOnlyList<int> roots = SceneRoots(file, refusals);
        refusals.AddRange(GltfMaterialOverrides.Check(options.MaterialOverrides, catalog, file.Count("materials"), file.Count("textures")));
        if (refusals.Count > 0)
            throw new GltfPackageException(refusals);

        using var package = ResonitePackageWriter.Create(packagePath);
        var meshes = new List<WrittenMesh>();
        var losses = new List<ConversionLoss>();
        for (int mesh = 0; mesh < file.Count("meshes"); mesh++)
        {
            GltfMeshConversion conversion;
            try
            {
                conversion = GltfToMesh.Convert(file, WithMesh(options.Mesh, mesh));
            }
            catch (LossRefusedException refused)
            {
                // Collected like an animation's, so every mesh that loses something is named in one refusal.
                refusals.Add($"{Label(file.Item("meshes", mesh), "mesh", mesh)}: {refused.Message} Accept them with their names in Mesh.AllowedLosses.");
                continue;
            }

            string url = PackageLayout.AssetUrl(package.WriteAsset(MeshXFormat.ToArray(conversion.Mesh)));
            meshes.Add(new WrittenMesh(Label(file.Item("meshes", mesh), "mesh", mesh), url, conversion.Mesh.BlendShapes.Count, JointNodes(file, mesh, conversion.Mesh.Bones.Count, refusals)));
            losses.AddRange(conversion.Losses);
            // The package carries the materials and nodes a lone MeshX drops, so that warning is replaced.
            warnings.AddRange(conversion.Warnings.Where(warning => !warning.Contains(" is converted alone;", StringComparison.Ordinal)));
        }

        var animationLosses = new List<ConversionLoss>();
        IReadOnlyList<WrittenAnimation> animations = GltfAnimationText.Write(file, package, options, animationLosses, refusals);
        GltfAnimationText.RefuseMorphWeightsWithNoBlendShape(file, animations, [.. meshes.Select(mesh => mesh.BlendShapes)], refusals);
        var textures = new GltfTextureTable(file, baseDirectory, package, options);
        var materials = new Dictionary<string, (string Label, string Line)>(StringComparer.Ordinal);
        var meshMaterials = Enumerable.Range(0, file.Count("meshes")).Select(mesh => MaterialIds(file, mesh, materials, options, textures, refusals)).ToList();
        if (refusals.Count > 0)
            throw new GltfPackageException(refusals);
        textures.AddImagesNoMaterialSamples();
        warnings.AddRange(textures.Findings);
        warnings.AddRange(GltfAnimationText.Findings(file, animations));

        string objectName = options.ObjectName ?? Path.GetFileNameWithoutExtension(gltfPath);
        var text = new StringBuilder();
        text.AppendLine($"object {String(objectName)} {{");
        var rig = new SceneRig();
        foreach (var mesh in meshes)
            foreach (int joint in mesh.JointNodes)
                rig.JointSet.Add(joint);
        var scene = new StringBuilder();
        var placedRig = new SceneRig();
        IReadOnlySet<int> animatedNodes = GltfAnimationText.AnimatedNodes(animations), morphAnimatedNodes = GltfAnimationText.MorphAnimatedNodes(animations);
        foreach (int root in roots)
            NodeText(file, root, 1, meshes, meshMaterials, options, scene, refusals, warnings, rig.JointSet, placedRig, animatedNodes, morphAnimatedNodes);
        if (refusals.Count > 0)
            throw new GltfPackageException(refusals);
        RigText(text, placedRig);
        if (animations.Count > 0)
            text.AppendLine(GltfAnimationText.AnimatorLine(animations, rig.JointSet));
        text.Append(scene);
        AssetsText(text, meshes, materials, textures, animations);
        text.AppendLine("}");

        var outcome = ObjectSaver.Build(text.ToString(), catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the object written from the glTF file does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
        package.WriteMainObject(outcome.Tree!, objectName);
        return new GltfPackageResult(text.ToString(), outcome.Check, losses, warnings, animationLosses);
    }

    private sealed record WrittenMesh(string Label, string Url, int BlendShapes, IReadOnlyList<int> JointNodes);

    // The joint nodes of the mesh's skin, in joint order, which is the mesh's bone order.
    private static IReadOnlyList<int> JointNodes(GltfFile file, int meshIndex, int boneCount, List<string> refusals)
    {
        var skins = new SortedSet<int>();
        bool placedWithoutSkin = false;
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (!description.TryGetProperty("mesh", out JsonElement placed) || placed.GetInt32() != meshIndex)
                continue;
            if (description.TryGetProperty("skin", out JsonElement skin))
                skins.Add(skin.GetInt32());
            else
                placedWithoutSkin = true;
        }

        string label = Label(file.Item("meshes", meshIndex), "mesh", meshIndex);
        if (boneCount == 0)
            return [];
        if (skins.Count > 1 || placedWithoutSkin && skins.Count == 1)
        {
            refusals.Add($"mesh {label} is placed by nodes with different skins ({(placedWithoutSkin ? "one with none" : string.Join(", ", skins))}); a mesh is written once, with the bones of one skin");
            return [];
        }
        return skins.Count == 0 ? [] : [.. file.Item("skins", skins.Single()).GetProperty("joints").EnumerateArray().Select(joint => joint.GetInt32())];
    }

    /// <summary>The skinned renderers of the scene and the joint nodes they list.</summary>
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

    private static GltfMeshOptions WithMesh(GltfMeshOptions chosen, int mesh) => new()
    {
        MeshIndex = mesh,
        AllowedLosses = chosen.AllowedLosses,
        InfluenceTrim = chosen.InfluenceTrim,
        VertexColourProfile = chosen.VertexColourProfile,
    };

    private static void RefuseWhatTheSceneCannotCarry(GltfFile file, GltfPackageOptions options, List<string> refusals, List<string> warnings)
    {

        int cameras = 0, lights = 0;
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (description.TryGetProperty("camera", out _))
                cameras++;
            if (description.TryGetProperty("extensions", out JsonElement extensions))
                foreach (JsonProperty extension in extensions.EnumerateObject())
                {
                    if (extension.Name == LightsExtension)
                        lights++;
                    else
                        refusals.Add($"node {Label(description, "node", node)} uses {extension.Name}, which the package writer does not write");
                }
        }
        LeaveOutOrRefuse(cameras, "camera", GltfLeaveOut.Cameras, options, refusals, warnings);
        LeaveOutOrRefuse(lights, "light", GltfLeaveOut.Lights, options, refusals, warnings);

        for (int texture = 0; texture < file.Count("textures"); texture++)
            if (file.Item("textures", texture).TryGetProperty("extensions", out JsonElement extensions))
                refusals.Add($"texture {texture} uses {string.Join(", ", extensions.EnumerateObject().Select(extension => extension.Name))}, whose image the package writer does not choose between");
    }

    private static void LeaveOutOrRefuse(int amount, string what, string part, GltfPackageOptions options, List<string> refusals, List<string> warnings)
    {
        if (amount == 0)
            return;
        if (options.Keeps(part))
            refusals.Add($"the file places {Count(amount, what)}, which the package writer does not write yet. Write the rest without them with {part} in LeaveOut.");
        else
            warnings.Add($"{Count(amount, what)} left out, as asked");
    }

    // The default scene's nodes, or every parentless node when the file has no scene.
    private static IReadOnlyList<int> SceneRoots(GltfFile file, List<string> refusals)
    {
        var parents = new Dictionary<int, int>();
        for (int node = 0; node < file.Count("nodes"); node++)
            foreach (int child in Indices(file.Item("nodes", node), "children"))
                if (!parents.TryAdd(child, node))
                    refusals.Add($"node {child} has two parents, {parents[child]} and {node}, which glTF forbids");

        if (file.Count("scenes") > 1)
            refusals.Add($"the file has {file.Count("scenes")} scenes, and the package holds one object: its default scene");
        IReadOnlyList<int> roots = file.Count("scenes") == 0
            ? [.. Enumerable.Range(0, file.Count("nodes")).Where(node => !parents.ContainsKey(node))]
            : [.. Indices(file.Item("scenes", file.Root.TryGetProperty("scene", out JsonElement scene) ? scene.GetInt32() : 0), "nodes")];

        var reached = new HashSet<int>();
        var pending = new Stack<int>(roots);
        while (pending.TryPop(out int node))
            if (reached.Add(node))
                foreach (int child in Indices(file.Item("nodes", node), "children"))
                    pending.Push(child);
        var unplaced = Enumerable.Range(0, file.Count("nodes")).Where(node => !reached.Contains(node)).Select(node => Label(file.Item("nodes", node), "node", node)).ToList();
        if (unplaced.Count > 0)
            refusals.Add($"{Count(unplaced.Count, "node")} ({string.Join(", ", unplaced)}) {(unplaced.Count == 1 ? "is" : "are")} in no scene the package holds");
        return roots;
    }

    private static List<string> MaterialIds(GltfFile file, int meshIndex, Dictionary<string, (string Label, string Line)> materials, GltfPackageOptions options, GltfTextureTable textures, List<string> refusals)
    {
        var ids = new List<string>();
        foreach (JsonElement primitive in file.Item("meshes", meshIndex).GetProperty("primitives").EnumerateArray())
        {
            int mode = primitive.TryGetProperty("mode", out JsonElement modeElement) ? modeElement.GetInt32() : TrianglesMode;
            if (mode is not (PointsMode or TrianglesMode or TriangleStripMode or TriangleFanMode))
                continue;   // Resonite.Assets leaves line primitives out of the mesh, so they have no submesh to colour
            int? material = primitive.TryGetProperty("material", out JsonElement materialElement) ? materialElement.GetInt32() : null;
            string id = material is int index ? $"material_{index}" : "default_material";
            if (!materials.ContainsKey(id))
            {
                JsonElement? description = material is int found ? file.Item("materials", found) : null;
                string label = material is int named ? Label(description!.Value, "material", named) : "default (the file names none)";
                materials[id] = (label, material is int overridden && options.MaterialOverrides.TryGetValue(overridden, out GltfMaterialOverride? replacement)
                    ? GltfMaterialOverrides.Write(replacement, id, textures.IdOf)
                    : GltfMaterialText.Write(description, label, id, options, textures.IdOf, textures.HasImage, refusals));
            }
            ids.Add(id);
        }
        return ids;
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

    private static void NodeText(GltfFile file, int nodeIndex, int depth, List<WrittenMesh> meshes, List<List<string>> meshMaterials, GltfPackageOptions options,
        StringBuilder text, List<string> refusals, List<string> warnings, HashSet<int> jointNodes, SceneRig placed, IReadOnlySet<int> animatedNodes, IReadOnlySet<int> morphAnimatedNodes)
    {
        JsonElement node = file.Item("nodes", nodeIndex);
        string label = Label(node, "node", nodeIndex);
        string indent = new(' ', depth * 2);
        bool named = jointNodes.Contains(nodeIndex) || animatedNodes.Contains(nodeIndex);
        text.AppendLine($"{indent}slot {String(label)}{(named ? $" as {GltfAnimationText.AnimatedNodeId(nodeIndex, jointNodes)}" : "")} {{");
        foreach (string line in GltfNodeTransform.Lines(node, label, refusals))
            text.AppendLine($"{indent}  {line}");
        if (node.TryGetProperty("mesh", out JsonElement meshElement))
        {
            int meshIndex = meshElement.GetInt32();
            WrittenMesh mesh = meshes[meshIndex];
            string members = $"Mesh = @mesh_{meshIndex}; Materials = [{string.Join(", ", meshMaterials[meshIndex].Select(id => "@" + id))}]";
            if (mesh.BlendShapes > 0 || mesh.JointNodes.Count > 0)
            {
                string id = $"skinned_{nodeIndex.ToString(CultureInfo.InvariantCulture)}";
                string bones = mesh.JointNodes.Count > 0 ? $"; Bones = [{string.Join(", ", mesh.JointNodes.Select(JointId).Select(joint => "@" + joint))}]" : "";
                text.AppendLine($"{indent}  SkinnedMeshRenderer as {id} {{ {members}; BoundsComputeMethod = Static{bones}{Weights(file, node, meshIndex, mesh, label, options, warnings, morphAnimatedNodes.Contains(nodeIndex))} }}");
                placed.AddRenderer(id, mesh.JointNodes);
            }
            else
                text.AppendLine($"{indent}  MeshRenderer {{ {members} }}");
        }
        foreach (int child in Indices(node, "children"))
            NodeText(file, child, depth + 1, meshes, meshMaterials, options, text, refusals, warnings, jointNodes, placed, animatedNodes, morphAnimatedNodes);
        text.AppendLine($"{indent}}}");
    }

    // glTF 2.0: a node's weights override its mesh's.
    private static string Weights(GltfFile file, JsonElement node, int meshIndex, WrittenMesh mesh, string label, GltfPackageOptions options, List<string> warnings, bool driven)
    {
        // An Animator drives an element of this list, which has to exist in the text before it can be named.
        string zeros = driven ? $"; BlendShapeWeights = [{string.Join(", ", Enumerable.Repeat("0", mesh.BlendShapes))}]" : "";
        if (!options.Follows(GltfFindings.MorphTargetWeights))
            return zeros;
        JsonElement owner = node.TryGetProperty("weights", out _) ? node : file.Item("meshes", meshIndex);
        if (!owner.TryGetProperty("weights", out JsonElement weights))
            return zeros;
        float[] values = [.. weights.EnumerateArray().Select(weight => weight.GetSingle())];
        if (values.Length != mesh.BlendShapes)
            warnings.Add($"node {label}: the file gives {values.Length} default morph target weights for {mesh.BlendShapes} blendshapes; the first {Math.Min(values.Length, mesh.BlendShapes)} are written");
        var written = Enumerable.Range(0, mesh.BlendShapes).Select(index => index < values.Length ? values[index] : 0f);
        return $"; BlendShapeWeights = [{string.Join(", ", written.Select(Float))}]";
    }

    private static void AssetsText(StringBuilder text, List<WrittenMesh> meshes, Dictionary<string, (string Label, string Line)> materials, GltfTextureTable textures, IReadOnlyList<WrittenAnimation> animations)
    {
        text.AppendLine("  slot Assets {");
        text.AppendLine("    slot Meshes {");
        for (int mesh = 0; mesh < meshes.Count; mesh++)
            text.AppendLine($"      slot {String(meshes[mesh].Label)} {{ StaticMesh as mesh_{mesh} {{ URL = {String(meshes[mesh].Url)} }} }}");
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

    private static IEnumerable<int> Indices(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement list) ? list.EnumerateArray().Select(item => item.GetInt32()) : [];

    private static string Count(int amount, string what) => $"{amount.ToString(CultureInfo.InvariantCulture)} {what}{(amount == 1 ? "" : "s")}";

    internal static string Label(JsonElement element, string kind, int index) =>
        element.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } text ? text : $"{kind} {index.ToString(CultureInfo.InvariantCulture)}";
}
