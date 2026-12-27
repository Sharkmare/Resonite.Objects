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

public sealed record GltfPackageResult(string Text, CheckResult Check, IReadOnlyList<ConversionLoss> MeshLosses, IReadOnlyList<string> Warnings, IReadOnlyList<ConversionLoss>? AnimationLosses = null, IReadOnlyList<ConversionLoss>? LightLosses = null, IReadOnlyList<ConversionLoss>? NodeLosses = null);

public static class GltfPackageWriter
{
    private const int TrianglesMode = 4, TriangleStripMode = 5, TriangleFanMode = 6, PointsMode = 0;

    // Converting holds under 1 kB a vertex, so the vertex limit keeps meshes in flight near 12 GB.
    private const long VerticesAtOnce = 16_000_000;
    private static readonly int MeshesAtOnce = Math.Min(Environment.ProcessorCount, 8);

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

            var outcome = ObjectSaver.Build(text.ToString(), catalog, profile);
            if (outcome.Check.HasErrors)
                throw new ObjectSaveException("the object written from the glTF file does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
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

    private sealed record MeshJob(int? SkinCopy, string Id, string Label, int? Skin, GltfMeshOptions Options);

    private sealed record MeshPlan(IReadOnlyList<MeshJob> Jobs, string? Warning);

    private sealed record ConvertedMesh(byte[]? Bytes, IReadOnlyList<ConversionLoss> Losses, IReadOnlyList<string> Warnings, int BlendShapes, IReadOnlyList<int> Joints, string? Refusal);

    private static List<MeshCopies> WriteMeshes(GltfFile file, GltfPackageOptions options, ResonitePackageWriter package, List<ConversionLoss> losses, List<string> refusals, List<string> warnings)
    {
        IReadOnlyDictionary<int, SortedSet<int>> placingSkins = GltfMeshCopies.PlacingSkins(file);
        List<MeshPlan> plans = [.. Enumerable.Range(0, file.Count("meshes")).Select(mesh => Plan(file, mesh, placingSkins.GetValueOrDefault(mesh) ?? [], options))];
        using IEnumerator<ConvertedMesh> converted = InOrder(plans.SelectMany(plan => plan.Jobs), job => ConvertMesh(file, job, options), job => VertexCount(file, job.Options.MeshIndex!.Value)).GetEnumerator();
        var meshes = new List<MeshCopies>();
        foreach (MeshPlan plan in plans)
        {
            var copies = new MeshCopies();
            foreach (MeshJob job in plan.Jobs)
            {
                converted.MoveNext();
                ConvertedMesh mesh = converted.Current;
                if (mesh.Refusal is not null)
                {
                    refusals.Add(mesh.Refusal);
                    continue;
                }
                var written = new WrittenMesh(job.Id, job.Label, PackageLayout.AssetUrl(package.WriteAsset(mesh.Bytes!)), mesh.BlendShapes, mesh.Joints);
                losses.AddRange(mesh.Losses);
                warnings.AddRange(mesh.Warnings);
                if (job.SkinCopy is int skin)
                    copies.BySkin[skin] = written;
                else
                    copies.Shared = written;
            }
            if (plan.Warning is not null)
                warnings.Add(plan.Warning);
            meshes.Add(copies);
        }
        return meshes;
    }

    private static MeshPlan Plan(GltfFile file, int meshIndex, SortedSet<int> skins, GltfPackageOptions options)
    {
        string label = Label(file.Item("meshes", meshIndex), "mesh", meshIndex);
        if (skins.Count <= 1 || !GltfMeshCopies.HasJoints(file, meshIndex))
        {
            int? onlySkin = skins.Count == 1 && skins.Min != GltfMeshOptions.NoSkin ? skins.Min : null;
            // NoSkin spares the conversion a search of every node for a skin that none of them has.
            int? conversionSkin = skins.All(skin => skin == GltfMeshOptions.NoSkin) ? GltfMeshOptions.NoSkin : onlySkin;
            return new MeshPlan([new MeshJob(null, $"mesh_{Number(meshIndex)}", label, onlySkin, WithMesh(options.Mesh, meshIndex, conversionSkin, options.Mesh.AllowedLosses))], null);
        }

        var jobs = new List<MeshJob>();
        foreach (int skin in skins)
        {
            IReadOnlyCollection<string> allowed = skin == GltfMeshOptions.NoSkin ? [.. options.Mesh.AllowedLosses.Append(GltfToMesh.UnskinnedJoints).Distinct()] : options.Mesh.AllowedLosses;
            string id = skin == GltfMeshOptions.NoSkin ? $"mesh_{Number(meshIndex)}_no_skin" : $"mesh_{Number(meshIndex)}_skin_{Number(skin)}";
            string copyLabel = $"{label} ({(skin == GltfMeshOptions.NoSkin ? "no skin" : Label(file.Item("skins", skin), "skin", skin))})";
            jobs.Add(new MeshJob(skin, id, copyLabel, skin == GltfMeshOptions.NoSkin ? null : skin, WithMesh(options.Mesh, meshIndex, skin, allowed)));
        }
        string skinList = string.Join(", ", skins.Where(skin => skin != GltfMeshOptions.NoSkin).Select(skin => Label(file.Item("skins", skin), "skin", skin)));
        return new MeshPlan(jobs, $"{GltfReportFindings.MeshWrittenPerSkin}: mesh {label} is placed with {skinList}{(skins.Contains(GltfMeshOptions.NoSkin) ? " and without a skin" : "")}, and is written once for each, {Number(skins.Count)} MeshX assets{(skins.Contains(GltfMeshOptions.NoSkin) ? "; the copy without a skin holds no bones, which a node without a skin does not use, and the skinned copies keep them" : "")}");
    }

    private static ConvertedMesh ConvertMesh(GltfFile file, MeshJob job, GltfPackageOptions options)
    {
        GltfMeshConversion conversion;
        try
        {
            conversion = GltfToMesh.Convert(file, job.Options);
        }
        catch (LossRefusedException refused)
        {
            return new ConvertedMesh(null, [], [], 0, [], $"{job.Label}: {refused.Message} Accept them with their names in Mesh.AllowedLosses.");
        }

        IReadOnlyList<int> joints = conversion.Mesh.Bones.Count > 0 && job.Skin is int bound
            ? [.. file.Item("skins", bound).GetProperty("joints").EnumerateArray().Select(joint => joint.GetInt32())]
            : [];
        return new ConvertedMesh(MeshXFormat.ToArray(conversion.Mesh, options.MeshEncoding), conversion.Losses,
            [.. conversion.Warnings.Where(warning => !warning.Contains(" is converted alone;", StringComparison.Ordinal))], conversion.Mesh.BlendShapes.Count, joints, null);
    }

    private static long VertexCount(GltfFile file, int meshIndex) =>
        DrawnPrimitives(file, meshIndex).Select(primitive => primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()).Distinct().Sum(accessor => (long)file.AccessorCount(accessor));

    // Results come in the order of the items, however the work finishes.
    private static IEnumerable<TResult> InOrder<TItem, TResult>(IEnumerable<TItem> items, Func<TItem, TResult> work, Func<TItem, long> vertices)
    {
        var running = new Queue<(Task<TResult> Task, long Vertices)>();
        long inFlight = 0;
        TResult Oldest()
        {
            var (task, weight) = running.Dequeue();
            inFlight -= weight;
            return task.GetAwaiter().GetResult();
        }
        try
        {
            foreach (TItem item in items)
            {
                long weight = vertices(item);
                while (running.Count > 0 && (running.Count >= MeshesAtOnce || inFlight + weight > VerticesAtOnce))
                    yield return Oldest();
                inFlight += weight;
                running.Enqueue((Task.Run(() => work(item)), weight));
            }
            while (running.Count > 0)
                yield return Oldest();
        }
        finally
        {
            // The glTF file must outlive every conversion still reading it.
            Task.WhenAll(running.Select(entry => entry.Task)).ContinueWith(_ => { }, TaskScheduler.Default).Wait();
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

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

    private static GltfMeshOptions WithMesh(GltfMeshOptions chosen, int mesh, int? skin, IReadOnlyCollection<string> allowedLosses) => new()
    {
        MeshIndex = mesh,
        SkinIndex = skin,
        AllowedLosses = allowedLosses,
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
                text.AppendLine($"{indent}  SkinnedMeshRenderer as {id} {{ {members}; BoundsComputeMethod = Static{bones}{Weights(file, node, meshIndex, mesh, label, options, warnings, placing.MorphAnimatedNodes.Contains(nodeIndex))} }}");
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

    private static IEnumerable<int> Indices(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement list) ? list.EnumerateArray().Select(item => item.GetInt32()) : [];

    private static string Count(int amount, string what) => $"{amount.ToString(CultureInfo.InvariantCulture)} {what}{(amount == 1 ? "" : "s")}";

    internal static string Label(JsonElement element, string kind, int index) =>
        element.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } text ? text : $"{kind} {index.ToString(CultureInfo.InvariantCulture)}";
}
