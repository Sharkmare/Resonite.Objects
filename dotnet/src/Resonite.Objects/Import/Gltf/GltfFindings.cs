namespace Resonite.Objects.Import.Gltf;

/// <summary>
/// The import findings of Resonite.Assets (catalog/import_findings.json) that a package written from a glTF file
/// avoids. Each id names what the package sets where the engine's own import does not; leaving an id in
/// <see cref="GltfPackageOptions.LeaveAtEngineDefault"/> writes that part as if the file had said nothing about it.
/// </summary>
public static class GltfFindings
{
    public const string MorphTargetWeights = "morph-target-weights-ignored";
    public const string MetallicRoughnessFactors = "metallic-roughness-factors-ignored";
    public const string MetallicRoughnessTexture = "metallic-roughness-texture-misread";
    public const string OcclusionTexture = "occlusion-texture-ignored";
    public const string AlphaMode = "alpha-mode-ignored";
    public const string DoubleSided = "double-sided-ignored";
    public const string Unlit = "unlit-ignored";
    public const string NormalScale = "normal-scale-ignored";
    public const string TextureTransform = "texture-transform-ignored";
    public const string TextureUvSet = "texture-uv-set-ignored";
    public const string EmissiveStrength = "emissive-strength-ignored";
    public const string MaterialExtension = "material-extension-ignored";
    public const string SamplerWrapMode = "sampler-wrap-mode-lost";
    public const string SamplerFilter = "sampler-filter-ignored";

    public static IReadOnlyList<string> All { get; } =
    [
        MorphTargetWeights, MetallicRoughnessFactors, MetallicRoughnessTexture, OcclusionTexture, AlphaMode, DoubleSided, Unlit,
        NormalScale, TextureTransform, TextureUvSet, EmissiveStrength, MaterialExtension, SamplerWrapMode, SamplerFilter,
    ];
}
