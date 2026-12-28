using Resonite.Assets.Compression;
using Resonite.Assets.Gltf;

namespace Resonite.Objects.Import.Gltf;

public sealed class GltfPackageOptions
{
    /// <summary>Finding ids whose members keep the engine's new-component value instead of the file's.</summary>
    public IReadOnlySet<string> LeaveAtEngineDefault { get; init; } = new HashSet<string>();

    /// <summary>The mesh losses to accept and the vertex settings, passed to Resonite.Assets for every mesh.</summary>
    public GltfMeshOptions Mesh { get; init; } = new();

    /// <summary>Parts of the scene to write without, each a <see cref="GltfLeaveOut"/> id, refused otherwise.</summary>
    public IReadOnlySet<string> LeaveOut { get; init; } = new HashSet<string>();

    /// <summary>The animation losses to accept, each a <see cref="GltfToAnimation"/> loss name, passed to Resonite.Assets for every animation.</summary>
    public IReadOnlyCollection<string> AnimationLosses { get; init; } = [];

    public IReadOnlyCollection<string> LightLosses { get; init; } = [];

    public IReadOnlyCollection<string> NodeLosses { get; init; } = [];

    public bool NormalizeLightIntensity { get; init; }

    public AssetEncoding MeshEncoding { get; init; } = AssetEncoding.Lz4;

    /// <summary>Adds slerp keys in linear rotation segments so nlerp plays the file's slerp.</summary>
    public bool SubdivideLinearRotations { get; init; }

    /// <summary>Per glTF material index, the component written in place of the writer's own.</summary>
    public IReadOnlyDictionary<int, GltfMaterialOverride> MaterialOverrides { get; init; } = new Dictionary<int, GltfMaterialOverride>();

    /// <summary>Marks every imported texture Uncompressed, so the GPU gets what the file holds.</summary>
    public bool UncompressedTextures { get; init; }

    /// <summary>The object's name, the file name without its extension when left out.</summary>
    public string? ObjectName { get; init; }

    internal bool Follows(string finding) => !LeaveAtEngineDefault.Contains(finding);

    internal bool Keeps(string part) => !LeaveOut.Contains(part);

    internal void Validate()
    {
        Refuse(LeaveAtEngineDefault, GltfFindings.All, "is not a finding the glTF package writer handles; it handles");
        Refuse(LeaveOut, GltfLeaveOut.All, "is not a part the glTF package writer can leave out; it can leave out");
        Refuse(Mesh.AllowedLosses, GltfToMesh.LossNames, "is not a mesh loss; the mesh conversion defines");
        Refuse(LightLosses, GltfLightText.LossNames, "is not a light loss; the light writer defines");
        Refuse(NodeLosses, GltfNodeLosses.All, "is not a node loss; the package writer defines");
        if (Mesh.MeshIndex is not null || Mesh.MeshName is not null)
            throw new GltfPackageException(["the package holds every mesh of the file, so a mesh is not chosen"]);
    }

    private static void Refuse(IEnumerable<string> given, IEnumerable<string> known, string between)
    {
        if (UnknownNames.Message(given, known, between) is { } message)
            throw new GltfPackageException([message]);
    }
}

/// <summary>No component can hold what the file asks, each reason naming the finding id that accepts the loss.</summary>
public sealed class GltfPackageException(IReadOnlyList<string> reasons)
    : Exception("the glTF file cannot be written as a package without losing what its author wrote:\n" + string.Join("\n", reasons))
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}
