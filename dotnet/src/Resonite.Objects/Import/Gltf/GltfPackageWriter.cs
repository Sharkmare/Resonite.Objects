using System.Globalization;
using System.Text;
using System.Text.Json;
using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

public sealed record GltfPackageResult(string Text, CheckResult Check, IReadOnlyList<ConversionLoss> MeshLosses, IReadOnlyList<string> Warnings, IReadOnlyList<ConversionLoss>? AnimationLosses = null, IReadOnlyList<ConversionLoss>? LightLosses = null, IReadOnlyList<ConversionLoss>? NodeLosses = null);

public static partial class GltfPackageWriter
{
    private const int TrianglesMode = 4, TriangleStripMode = 5, TriangleFanMode = 6, PointsMode = 0;
    public static GltfPackageResult Write(string gltfPath, string packagePath, Catalog catalog, SaveProfile profile, GltfPackageOptions? options = null)
    {
        options ??= new GltfPackageOptions();
        options.Validate();
        using GltfFile file = GltfFile.Read(gltfPath);
        string baseDirectory = Path.GetDirectoryName(Path.GetFullPath(gltfPath))!;
        var refusals = new List<string>();
        var warnings = new List<string>();
        RefuseWhatTheSceneCannotCarry(file, options, refusals, warnings);
        (IReadOnlyList<int> roots, IReadOnlySet<int> placed) = SceneRoots(file, refusals);
        List<string> overrideRefusals = GltfMaterialOverrides.Check(options.MaterialOverrides, catalog, file.Count("materials"), file.Count("textures"));
        refusals.AddRange(overrideRefusals);
        var lightLosses = new List<ConversionLoss>();
        IReadOnlyDictionary<int, string> lights = options.Keeps(GltfLeaveOut.Lights) ? GltfLightText.Lines(file, options, refusals, lightLosses) : new Dictionary<int, string>();
        var nodeLosses = new LossLedger(GltfNodeLosses.All, options.NodeLosses);
        Dictionary<int, IReadOnlyList<string>> transforms = NodeTransforms(file, placed, options, nodeLosses, refusals, warnings);

        return StagedPackage.Write(packagePath, package =>
        {
            // Everything that can refuse without mesh data runs before the first mesh, which can take hours.
            var animationLosses = new List<ConversionLoss>();
            IReadOnlyList<WrittenAnimation> animations = GltfAnimationText.Write(file, package, options, animationLosses, refusals);
            GltfAnimationText.RefuseMorphWeightsWithNoBlendShape(file, animations, [.. Enumerable.Range(0, file.Count("meshes")).Select(mesh => BlendShapeCount(file, mesh))], refusals);
            var textures = new GltfTextureTable(file, baseDirectory, package, options);
            var materials = new Dictionary<string, (string Label, string Line)>(StringComparer.Ordinal);
            var meshMaterials = Enumerable.Range(0, file.Count("meshes")).Select(mesh => MaterialIds(file, mesh, materials, options, overrideRefusals.Count > 0, textures, refusals)).ToList();
            if (refusals.Count > 0)
                throw new GltfPackageException(refusals);

            var losses = new List<ConversionLoss>();
            List<MeshCopies> meshes = WriteMeshes(file, options, package, losses, refusals, warnings);
            if (refusals.Count > 0)
                throw new GltfPackageException(refusals);
            textures.AddImagesNoMaterialSamples();
            if (textures.UnsampledImagesLeftOut > 0)
                warnings.Add($"{Count(textures.UnsampledImagesLeftOut, "image")} no material samples left out, as asked");
            warnings.AddRange(textures.Findings);
            warnings.AddRange(GltfAnimationText.Findings(file, animations));

            string objectName = options.ObjectName ?? Path.GetFileNameWithoutExtension(gltfPath);
            var text = new StringBuilder();
            text.AppendLine($"object {String(objectName)} {{");
            var rig = new SceneRig();
            foreach (var mesh in meshes.SelectMany(copies => copies.All))
                foreach (int joint in mesh.JointNodes)
                    rig.JointSet.Add(joint);
            var scene = new StringBuilder();
            var placedRig = new SceneRig();
            IReadOnlySet<int> animatedNodes = GltfAnimationText.AnimatedNodes(animations), morphAnimatedNodes = GltfAnimationText.MorphAnimatedNodes(animations);
            var placing = new ScenePlacing(meshes, meshMaterials, transforms, lights, rig.JointSet, placedRig, animatedNodes, morphAnimatedNodes);
            foreach (int root in roots)
                NodeText(file, root, 1, placing, options, scene, warnings);
            RigText(text, placedRig);
            if (animations.Count > 0)
                text.AppendLine(GltfAnimationText.AnimatorLine(animations, rig.JointSet));
            text.Append(scene);
            AssetsText(text, meshes, materials, textures, animations);
            text.AppendLine("}");

            var outcome = ObjectSaver.BuildOrRefuse(text.ToString(), catalog, profile, "the object written from the glTF file");
            package.WriteMainObject(outcome.Tree!, objectName);
            return new GltfPackageResult(text.ToString(), outcome.Check, losses, warnings, animationLosses, lightLosses, nodeLosses.Losses);
        });
    }

    private sealed record WrittenMesh(string Id, string Label, string Url, int BlendShapes, IReadOnlyList<int> JointNodes);

    private sealed class MeshCopies
    {
        public WrittenMesh? Shared { get; set; }
        public SortedDictionary<int, WrittenMesh> BySkin { get; } = [];
        public IEnumerable<WrittenMesh> All => Shared is null ? BySkin.Values : [Shared];
        public WrittenMesh For(int skin) => Shared ?? BySkin[skin];
    }

    private sealed record ScenePlacing(List<MeshCopies> Meshes, List<List<string>> MeshMaterials, IReadOnlyDictionary<int, IReadOnlyList<string>> Transforms, IReadOnlyDictionary<int, string> Lights, HashSet<int> JointNodes, SceneRig Rig, IReadOnlySet<int> AnimatedNodes, IReadOnlySet<int> MorphAnimatedNodes);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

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
                    if (extension.Name == GltfLightText.Extension)
                        lights++;
                    else
                        refusals.Add($"node {Label(description, "node", node)} uses {extension.Name}, which the package writer does not write");
                }
        }
        LeaveOutOrRefuse(cameras, "camera", GltfLeaveOut.Cameras, options, refusals, warnings);
        if (lights > 0 && !options.Keeps(GltfLeaveOut.Lights))
            warnings.Add($"{Count(lights, "light")} left out, as asked");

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
    private static (IReadOnlyList<int> Roots, IReadOnlySet<int> Placed) SceneRoots(GltfFile file, List<string> refusals)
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
        return (roots, reached);
    }

    private static Dictionary<int, IReadOnlyList<string>> NodeTransforms(GltfFile file, IReadOnlySet<int> nodes, GltfPackageOptions options, LossLedger losses, List<string> refusals, List<string> warnings)
    {
        var transforms = new Dictionary<int, IReadOnlyList<string>>();
        (double Error, string Node) worst = (0, "");
        foreach (int index in nodes.Order())
        {
            JsonElement node = file.Item("nodes", index);
            string label = Label(node, "node", index);
            RcodeLiterals.Named($"node {label}", () =>
            {
                transforms[index] = GltfNodeTransform.Lines(node, label, losses.IsAllowed(GltfNodeLosses.MatrixShear), refusals, out double droppedShearError);
                if (droppedShearError == 0)
                    return;
                losses.Add(GltfNodeLosses.MatrixShear);
                if (droppedShearError > worst.Error)
                    worst = (droppedShearError, label);
            });
            if (node.TryGetProperty("mesh", out JsonElement mesh))
                DefaultWeights(file, node, mesh.GetInt32(), label, options);
        }
        foreach (ConversionLoss loss in losses.Losses)
            warnings.Add($"{loss.Name}: {Count(loss.Count, "node")} written without the shear of the matrix; the largest error is {worst.Error.ToString("G3", CultureInfo.InvariantCulture)}, at node {worst.Node}");
        return transforms;
    }

    // Resonite.Assets leaves line primitives out of the mesh.
    private static IEnumerable<JsonElement> DrawnPrimitives(GltfFile file, int meshIndex) =>
        file.Item("meshes", meshIndex).GetProperty("primitives").EnumerateArray().Where(primitive =>
            (primitive.TryGetProperty("mode", out JsonElement mode) ? mode.GetInt32() : TrianglesMode) is PointsMode or TrianglesMode or TriangleStripMode or TriangleFanMode);

    private static int BlendShapeCount(GltfFile file, int meshIndex) =>
        DrawnPrimitives(file, meshIndex).Select(primitive => primitive.TryGetProperty("targets", out JsonElement targets) ? targets.GetArrayLength() : 0).DefaultIfEmpty(0).Max();

    private static List<string> MaterialIds(GltfFile file, int meshIndex, Dictionary<string, (string Label, string Line)> materials, GltfPackageOptions options, bool overridesRefused, GltfTextureTable textures, List<string> refusals)
    {
        var ids = new List<string>();
        foreach (JsonElement primitive in DrawnPrimitives(file, meshIndex))
        {
            int? material = primitive.TryGetProperty("material", out JsonElement materialElement) ? materialElement.GetInt32() : null;
            string id = material is int index ? $"material_{index}" : "default_material";
            if (!materials.ContainsKey(id))
            {
                JsonElement? description = material is int found ? file.Item("materials", found) : null;
                string label = material is int named ? Label(description!.Value, "material", named) : "default (the file names none)";
                try
                {
                    materials[id] = (label, material is int overridden && options.MaterialOverrides.TryGetValue(overridden, out GltfMaterialOverride? replacement)
                        ? overridesRefused ? "" : GltfMaterialOverrides.Write(replacement, id, textures.IdOf)
                        : GltfMaterialText.Write(description, label, id, options, textures.IdOf, textures.HasImage, refusals));
                }
                catch (GltfPackageException refused)
                {
                    refusals.AddRange(refused.Reasons);
                    materials[id] = (label, "");
                }
            }
            ids.Add(id);
        }
        return ids;
    }

    private static IEnumerable<int> Indices(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement list) ? list.EnumerateArray().Select(item => item.GetInt32()) : [];

    private static string Count(int amount, string what) => $"{amount.ToString(CultureInfo.InvariantCulture)} {what}{(amount == 1 ? "" : "s")}";

    internal static string Label(JsonElement element, string kind, int index) =>
        element.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } text ? text : $"{kind} {index.ToString(CultureInfo.InvariantCulture)}";
}
