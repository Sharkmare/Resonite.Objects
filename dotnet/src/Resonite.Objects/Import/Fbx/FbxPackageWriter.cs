using System.Globalization;
using System.Text;
using Resonite.Assets.Animations;
using Resonite.Assets.Conversion;
using Resonite.Assets.Fbx;
using Resonite.Assets.Meshes;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;
using AssetsFloat3 = Resonite.Assets.Values.Float3;
using AssetsFloatQ = Resonite.Assets.Values.FloatQ;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Fbx;

/// <summary>Parts of an FBX scene the package can be written without.</summary>
public static class FbxLeaveOut
{
    public const string Materials = "materials";
    public const string CamerasAndLights = "cameras-lights";

    public static IReadOnlyList<string> All { get; } = [Materials, CamerasAndLights];
}

/// <summary>Findings the FBX import report names, each line starting with its id.</summary>
public static class FbxReportFindings
{
    public const string AnimatorSavedStopped = "animator-saved-stopped";
    public const string AnimationOnlyFirstPlays = "animation-only-first-plays";
    public const string AnimationOnModelSlot = "fbx-animation-on-model-slot";
    public const string AnimationTracksOnlyThoseAnimated = "fbx-animation-tracks-only-those-animated";
    public const string AnimationInSeconds = "fbx-animation-in-seconds";
}

public sealed class FbxPackageOptions
{
    public IReadOnlySet<string> LeaveOut { get; init; } = new HashSet<string>();

    /// <summary>Mesh losses to accept, each a <see cref="FbxToMesh"/> loss name.</summary>
    public IReadOnlyCollection<string> MeshLosses { get; init; } = [];

    /// <summary>Animation losses to accept, each an <see cref="FbxSceneFile"/> loss name.</summary>
    public IReadOnlyCollection<string> AnimationLosses { get; init; } = [];

    public string? ObjectName { get; init; }

    internal bool Keeps(string part) => !LeaveOut.Contains(part);
}

/// <summary>No component can hold what the file asks, each reason saying how to accept the loss.</summary>
public sealed class FbxPackageException(IReadOnlyList<string> reasons)
    : Exception("the FBX file cannot be written as a package without losing what its author wrote:\n" + string.Join("\n", reasons))
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}

public sealed record FbxPackageResult(string Text, CheckResult Check, IReadOnlyList<ConversionLoss> MeshLosses, IReadOnlyList<ConversionLoss> AnimationLosses, IReadOnlyList<string> Warnings);

/// <summary>Writes an FBX scene as a ResonitePackage: one slot per model, its meshes, skins and animations.</summary>
public static class FbxPackageWriter
{
    private const double IdentityTolerance = 1e-9;
    private static readonly double[] IdentityMatrix = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

    private sealed record WrittenMesh(FbxModel Model, string Url, int BlendShapes, int Submeshes, IReadOnlyList<FbxModel> Joints);

    private sealed record WrittenStack(string Label, string Url, FbxAnimationConversion Conversion);

    public static FbxPackageResult Write(string fbxPath, string packagePath, Catalog catalog, SaveProfile profile, FbxPackageOptions? options = null)
    {
        options ??= new FbxPackageOptions();
        var unknownParts = options.LeaveOut.Where(part => !FbxLeaveOut.All.Contains(part)).ToList();
        if (unknownParts.Count > 0)
            throw new FbxPackageException([$"{string.Join(", ", unknownParts)} is not a part the FBX package writer can leave out; it can leave out {string.Join(", ", FbxLeaveOut.All)}"]);
        FbxSceneFile scene = FbxSceneFile.Read(fbxPath);
        var refusals = new List<string>();
        var warnings = new List<string>();
        RefuseWhatTheSlotsCannotHold(scene, options, refusals);
        if (refusals.Count > 0)
            throw new FbxPackageException(refusals);

        using var package = ResonitePackageWriter.Create(packagePath);
        var meshLosses = new List<ConversionLoss>();
        var meshes = new Dictionary<FbxModel, WrittenMesh>();
        foreach (FbxModel model in scene.Models.Where(model => model.Geometry is not null))
        {
            try
            {
                var conversion = scene.ConvertMesh(model, new FbxMeshOptions { AllowedLosses = options.MeshLosses });
                IReadOnlyList<FbxModel> joints = JointsOf(scene, model, conversion.Mesh, refusals);
                string url = PackageLayout.AssetUrl(package.WriteAsset(MeshXFormat.ToArray(conversion.Mesh)));
                meshes[model] = new WrittenMesh(model, url, conversion.Mesh.BlendShapes.Count, conversion.Mesh.Submeshes.Count, joints);
                meshLosses.AddRange(conversion.Losses);
                warnings.AddRange(conversion.Warnings);
            }
            catch (LossRefusedException refused)
            {
                refusals.Add($"mesh of model {model.Name}: {refused.Message} Accept them with their names in MeshLosses.");
            }
            catch (InvalidDataException invalid)
            {
                refusals.Add($"mesh of model {model.Name}: {invalid.Message}");
            }
        }

        var animationLosses = new List<ConversionLoss>();
        IReadOnlyList<WrittenStack> stacks = WriteStacks(scene, package, options, animationLosses, refusals);
        RefuseTargetsWithNoSlotMember(scene, stacks, meshes, refusals);
        if (refusals.Count > 0)
            throw new FbxPackageException(refusals);
        warnings.AddRange(Findings(stacks));

        var ids = new Dictionary<FbxModel, string>(ReferenceEqualityComparer.Instance as IEqualityComparer<FbxModel>);
        for (int index = 0; index < scene.Models.Count; index++)
            ids[scene.Models[index]] = ModelId(index);
        string objectName = options.ObjectName ?? Path.GetFileNameWithoutExtension(fbxPath);
        var text = new StringBuilder();
        text.AppendLine($"object {String(objectName)} {{");
        var skinned = meshes.Values.Where(mesh => mesh.Joints.Count > 0).ToList();
        if (skinned.Count > 0)
        {
            var joints = skinned.SelectMany(mesh => mesh.Joints).Distinct(ReferenceEqualityComparer.Instance as IEqualityComparer<FbxModel>).ToList();
            text.AppendLine($"  Rig {{ Bones = [{string.Join(", ", joints.Select(joint => "@" + ids[joint]))}] }}");
            text.AppendLine($"  MeshRendererMaterialRelay {{ Renderers = [{string.Join(", ", skinned.Select(mesh => "@" + RendererId(ids[mesh.Model])))}] }}");
        }
        if (stacks.Count > 0)
            text.AppendLine(AnimatorLine(stacks[0], ids));
        foreach (FbxModel root in scene.Roots)
            ModelText(root, 1, ids, meshes, text);
        AssetsText(text, meshes, ids, stacks);
        text.AppendLine("}");

        var outcome = ObjectSaver.Build(text.ToString(), catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the object written from the FBX file does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
        package.WriteMainObject(outcome.Tree!, objectName);
        return new FbxPackageResult(text.ToString(), outcome.Check, meshLosses, animationLosses, warnings);
    }

    private static string ModelId(int index) => $"model_{index.ToString(CultureInfo.InvariantCulture)}";

    private static string RendererId(string modelId) => "renderer_" + modelId["model_".Length..];

    private static void RefuseWhatTheSlotsCannotHold(FbxSceneFile scene, FbxPackageOptions options, List<string> refusals)
    {
        foreach (FbxModel model in scene.Models)
        {
            if (model.HasShear)
                refusals.Add($"model {model.Name} has a local matrix with shear, which a slot cannot hold");
            if (model.Geometry is not null && model.GeometricMatrix.Length == 16 && !model.GeometricMatrix.Zip(IdentityMatrix).All(pair => Math.Abs(pair.First - pair.Second) <= IdentityTolerance))
                refusals.Add($"model {model.Name} has a geometric transform, which moves its geometry and not its children, and the package has no place for it");
            if (model.Kind is "Camera" or "Light" && options.Keeps(FbxLeaveOut.CamerasAndLights))
                refusals.Add($"model {model.Name} is a {model.Kind}, which the package does not write. Write the scene with {FbxLeaveOut.CamerasAndLights} in LeaveOut to keep only its slot.");
        }

        if (options.Keeps(FbxLeaveOut.Materials) && scene.Models.Any(model => model.Geometry is not null))
            refusals.Add($"the package does not write FBX materials yet, so a mesh would show none of what the file's author set. Write the scene with {FbxLeaveOut.Materials} in LeaveOut to give every mesh one default material.");
    }

    // Bones follow the skin's cluster order, so each joint is the cluster's at the same position.
    private static IReadOnlyList<FbxModel> JointsOf(FbxSceneFile scene, FbxModel model, Mesh mesh, List<string> refusals)
    {
        if (mesh.Bones.Count == 0)
            return [];
        FbxSkin? skin = scene.Skins.FirstOrDefault(candidate => ReferenceEquals(candidate.Mesh, model));
        if (skin is null || skin.Clusters.Count != mesh.Bones.Count || !skin.Clusters.Select(cluster => cluster.Joint.Name).SequenceEqual(mesh.Bones.Select(bone => bone.Name)))
        {
            refusals.Add($"mesh of model {model.Name} has {mesh.Bones.Count} bones, and the skin's clusters do not name the same joints in the same order");
            return [];
        }
        return [.. skin.Clusters.Select(cluster => cluster.Joint)];
    }

    private static IReadOnlyList<WrittenStack> WriteStacks(FbxSceneFile scene, ResonitePackageWriter package, FbxPackageOptions options, List<ConversionLoss> losses, List<string> refusals)
    {
        var written = new List<WrittenStack>();
        for (int stack = 0; stack < scene.AnimationStacks.Count; stack++)
        {
            string label = scene.AnimationStacks[stack].Name;
            try
            {
                var conversion = scene.ConvertAnimation(new FbxAnimationOptions { StackIndex = stack, AllowedLosses = options.AnimationLosses });
                written.Add(new WrittenStack(label, PackageLayout.AssetUrl(package.WriteAsset(AnimXFormat.ToArray(conversion.Animation))), conversion));
                losses.AddRange(conversion.Losses);
            }
            catch (LossRefusedException refused)
            {
                refusals.Add($"animation {label}: {refused.Message} Accept them with their names in AnimationLosses.");
            }
            catch (InvalidDataException invalid)
            {
                refusals.Add($"animation {label}: {invalid.Message}");
            }
        }
        return written;
    }

    private static void RefuseTargetsWithNoSlotMember(FbxSceneFile scene, IReadOnlyList<WrittenStack> stacks, Dictionary<FbxModel, WrittenMesh> meshes, List<string> refusals)
    {
        if (stacks.Count == 0)
            return;
        foreach (var target in stacks[0].Conversion.Targets.Where(target => target.Property == FbxAnimationProperty.BlendShape))
            if (!meshes.TryGetValue(target.Model, out WrittenMesh? mesh) || (target.BlendShapeIndex ?? 0) >= mesh.BlendShapes)
                refusals.Add($"animation {stacks[0].Label}: model {target.Model.Name} has a blendshape track for channel {target.BlendShapeIndex}, and its mesh has {meshes.GetValueOrDefault(target.Model)?.BlendShapes ?? 0} blendshapes");
    }

    private static string AnimatorLine(WrittenStack stack, Dictionary<FbxModel, string> ids)
    {
        var fields = stack.Conversion.Targets.Select(target => target.Property switch
        {
            FbxAnimationProperty.Translation => $"@{ids[target.Model]}.Position",
            FbxAnimationProperty.Rotation => $"@{ids[target.Model]}.Rotation",
            FbxAnimationProperty.Scale => $"@{ids[target.Model]}.Scale",
            _ => $"@{RendererId(ids[target.Model])}.BlendShapeWeights[{(target.BlendShapeIndex ?? 0).ToString(CultureInfo.InvariantCulture)}]",
        });
        return $"  Animator as animator {{ Clip = @animation_0; Fields = [{string.Join(", ", fields)}] }}";
    }

    private static void ModelText(FbxModel model, int depth, Dictionary<FbxModel, string> ids, Dictionary<FbxModel, WrittenMesh> meshes, StringBuilder text)
    {
        string indent = new(' ', depth * 2);
        text.AppendLine($"{indent}slot {String(model.Name)} as {ids[model]} {{");
        FbxEngineTransform transform = model.EngineTransform;
        if (transform.Position != default)
            text.AppendLine($"{indent}  Position = {Float3(transform.Position.X, transform.Position.Y, transform.Position.Z)}");
        if (transform.Rotation != new AssetsFloatQ(0, 0, 0, 1))
            text.AppendLine($"{indent}  Rotation = {FloatQ(transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W)}");
        if (transform.Scale != new AssetsFloat3(1, 1, 1))
            text.AppendLine($"{indent}  Scale = {Float3(transform.Scale.X, transform.Scale.Y, transform.Scale.Z)}");
        if (meshes.TryGetValue(model, out WrittenMesh? mesh))
        {
            string materials = string.Join(", ", Enumerable.Repeat("@default_material", Math.Max(1, mesh.Submeshes)));
            string members = $"Mesh = @mesh_{ids[model]["model_".Length..]}; Materials = [{materials}]";
            if (mesh.Joints.Count > 0 || mesh.BlendShapes > 0)
            {
                string bones = mesh.Joints.Count > 0 ? $"; Bones = [{string.Join(", ", mesh.Joints.Select(joint => "@" + ids[joint]))}]" : "";
                string weights = mesh.BlendShapes > 0 ? $"; BlendShapeWeights = [{string.Join(", ", Enumerable.Repeat("0", mesh.BlendShapes))}]" : "";
                text.AppendLine($"{indent}  SkinnedMeshRenderer as {RendererId(ids[model])} {{ {members}; BoundsComputeMethod = Static{bones}{weights} }}");
            }
            else
                text.AppendLine($"{indent}  MeshRenderer {{ {members} }}");
        }
        foreach (FbxModel child in model.Children)
            ModelText(child, depth + 1, ids, meshes, text);
        text.AppendLine($"{indent}}}");
    }

    private static void AssetsText(StringBuilder text, Dictionary<FbxModel, WrittenMesh> meshes, Dictionary<FbxModel, string> ids, IReadOnlyList<WrittenStack> stacks)
    {
        text.AppendLine("  slot Assets {");
        text.AppendLine("    slot Meshes {");
        foreach (var (model, mesh) in meshes)
            text.AppendLine($"      slot {String(model.Name)} {{ StaticMesh as mesh_{ids[model]["model_".Length..]} {{ URL = {String(mesh.Url)} }} }}");
        text.AppendLine("    }");
        text.AppendLine("    slot Materials {");
        text.AppendLine("      slot \"default\" { PBS_Metallic as default_material { } }");
        text.AppendLine("    }");
        if (stacks.Count > 0)
        {
            text.AppendLine("    slot Animations {");
            for (int stack = 0; stack < stacks.Count; stack++)
                text.AppendLine($"      slot {String(stacks[stack].Label)} {{ StaticAnimationProvider as animation_{stack} {{ URL = {String(stacks[stack].Url)} }} }}");
            text.AppendLine("    }");
        }
        text.AppendLine("  }");
    }

    private static IEnumerable<string> Findings(IReadOnlyList<WrittenStack> stacks)
    {
        if (stacks.Count == 0)
            yield break;
        yield return $"{FbxReportFindings.AnimatorSavedStopped}: the Animator is saved stopped at position 0 and not looping, since a playback state is not written; the engine's import sets it looping";
        if (stacks.Count > 1)
            yield return $"{FbxReportFindings.AnimationOnlyFirstPlays}: the Animator plays the first of {stacks.Count.ToString(CultureInfo.InvariantCulture)} animation stacks and the others are assets under Animations";
        yield return $"{FbxReportFindings.AnimationOnModelSlot}: the keys of a model hold its whole local transform and are set on the model's own slot; the engine's import splits a model with pivots into a chain of slots, keys the last and leaves the rest at their file values";
        yield return $"{FbxReportFindings.AnimationTracksOnlyThoseAnimated}: only the models the file animates get tracks, and only the tracks that animate; the engine's import adds a one key track for the rest and a key before each constant key";
        yield return $"{FbxReportFindings.AnimationInSeconds}: key times are seconds as the file gives them";
        foreach (WrittenStack stack in stacks)
            foreach (string warning in stack.Conversion.Warnings)
                yield return $"animation {stack.Label}: {warning}";
    }
}
