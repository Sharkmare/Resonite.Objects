using Resonite.Assets.Gltf;

namespace Resonite.Objects.Import.Gltf;

public sealed class GltfPackageOptions
{
    /// <summary>
    /// Finding ids (<see cref="GltfFindings"/>) whose part of the file is written as if the file had said nothing about it,
    /// so each member involved keeps the value the engine gives a new component. Empty by default: a package follows
    /// what the file's author wrote wherever a component can hold it. Naming an id is also how a material the writer
    /// refuses is accepted with that part left out.
    /// </summary>
    public IReadOnlySet<string> LeaveAtEngineDefault { get; init; } = new HashSet<string>();

    /// <summary>Which mesh to write and which mesh losses to accept, passed to Resonite.Assets' conversion.</summary>
    public GltfMeshOptions Mesh { get; init; } = new();

    /// <summary>The object's name; the file name without its extension when left out.</summary>
    public string? ObjectName { get; init; }

    internal bool Follows(string finding) => !LeaveAtEngineDefault.Contains(finding);

    internal void Validate()
    {
        var unknown = LeaveAtEngineDefault.Where(id => !GltfFindings.All.Contains(id)).ToList();
        if (unknown.Count > 0)
            throw new GltfPackageException([$"{string.Join(", ", unknown)} is not a finding the glTF package writer handles; it handles {string.Join(", ", GltfFindings.All)}"]);
    }
}

/// <summary>The file asks for something no component can hold. Every reason names the finding id that accepts its loss.</summary>
public sealed class GltfPackageException(IReadOnlyList<string> reasons)
    : Exception("the glTF file cannot be written as a package without losing what its author wrote:\n" + string.Join("\n", reasons))
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}
