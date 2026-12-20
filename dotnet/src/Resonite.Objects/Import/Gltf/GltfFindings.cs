namespace Resonite.Objects.Import.Gltf;

/// <summary>The Resonite.Assets import findings a glTF package avoids, each one a <see cref="GltfPackageOptions.LeaveAtEngineDefault"/> id.</summary>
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

/// <summary>What the import report names without refusing, each line starting with the id.</summary>
public static class GltfReportFindings
{
    public const string MetallicMapRounded = "metallic-map-rounded";
    public const string AnimationStepKept = "animation-step-kept";
    public const string AnimationCubicSplineKept = "animation-cubic-spline-kept";
    public const string AnimationMorphWeightsUnbound = "animation-morph-weights-unbound";
    public const string AnimationNoPaddingTracks = "animation-no-padding-tracks";
    public const string AnimationZeroLengthKept = "animation-zero-length-kept";
    public const string AnimationRotationsSubdivided = "animation-rotations-subdivided";
    public const string AnimationOnlyFirstPlays = "animation-only-first-plays";
    public const string AnimatorSavedStopped = "animator-saved-stopped";
}

/// <summary>Scene parts the writer has no component for yet, refused unless left out.</summary>
public static class GltfLeaveOut
{
    public const string Cameras = "cameras";
    public const string Lights = "lights";
    public const string MorphWeightTracks = "morph-weight-tracks";

    public static IReadOnlyList<string> All { get; } = [Cameras, Lights, MorphWeightTracks];
}
