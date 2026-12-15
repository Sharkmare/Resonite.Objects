using System.Globalization;
using Resonite.Objects.Text;

namespace Resonite.Objects.Particles;

/// <summary>A member value as the literal <c>RecordReader</c> writes, so a written and a read value compare as text.</summary>
public sealed record ParticleValue
{
    private ParticleValue(string text, string? part)
    {
        Text = text;
        Part = part;
    }

    public string Text { get; }

    /// <summary>The name of the part this value points at, or null for a plain value.</summary>
    public string? Part { get; }

    public static ParticleValue Float(float value) =>
        new(RcodeText.Float(value) ?? throw new ArgumentException($"{value} is not a finite number, which a saved field cannot hold", nameof(value)), null);

    public static ParticleValue Int(int value) => new(value.ToString(CultureInfo.InvariantCulture), null);

    public static ParticleValue Bool(bool value) => new(value ? "true" : "false", null);

    public static ParticleValue Float3(float x, float y, float z) => new($"float3({Number(x)}, {Number(y)}, {Number(z)})", null);

    public static ParticleValue Int2(int x, int y) => new($"int2({x.ToString(CultureInfo.InvariantCulture)}, {y.ToString(CultureInfo.InvariantCulture)})", null);

    /// <summary>A colour in the sRGB profile, the profile the engine's particle colour initializers convert to.</summary>
    public static ParticleValue Color(float r, float g, float b, float a = 1) => new($"colorX({Number(r)}, {Number(g)}, {Number(b)}, {Number(a)}, sRGB)", null);

    public static ParticleValue Enum(string name) =>
        RcodeText.IsIdentifier(name) ? new(name, null) : throw new ArgumentException($"{name} is not an enum value's name", nameof(name));

    public static ParticleValue String(string text) => new(RcodeText.String(text), null);

    /// <summary>A reference to the part of the effect with this name.</summary>
    public static ParticleValue PartReference(string partName) => new("@" + ParticleNames.Id(partName), partName);

    /// <summary>A literal taken as written, which <see cref="ParticleEffectReader"/> makes canonical.</summary>
    public static ParticleValue Literal(string text) => new(text, null);

    /// <summary>The value as a number, when it is one.</summary>
    public float? AsNumber() => Part is null && float.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ? number : null;

    public override string ToString() => Text;

    private static string Number(float value) => Float(value).Text;
}

public sealed record ParticleMember(string Name, ParticleValue Value);

/// <summary>One component: its catalog type name and the members it sets, in the order they are written.</summary>
public sealed class ParticleComponent(string type, IEnumerable<ParticleMember> members)
{
    public ParticleComponent(string type, params (string Name, ParticleValue Value)[] members)
        : this(type, members.Select(member => new ParticleMember(member.Name, member.Value)))
    {
    }

    public string Type { get; } = type;

    public IReadOnlyList<ParticleMember> Members { get; } = [.. members];

    public ParticleValue? Member(string name) => Members.FirstOrDefault(member => member.Name == name)?.Value;

    /// <summary>A copy with the member set to the value, replacing it where it is set already.</summary>
    public ParticleComponent With(string name, ParticleValue value) =>
        Member(name) is null
            ? new(Type, [.. Members, new ParticleMember(name, value)])
            : new(Type, Members.Select(member => member.Name == name ? member with { Value = value } : member));

    public ParticleComponent Without(string name) => new(Type, Members.Where(member => member.Name != name));
}

/// <summary>An emitter on a slot of its own: a shaped emitter takes its position and orientation from its slot.</summary>
public sealed record ParticleEmitterPlacement(string SlotName, ParticleComponent Emitter, IReadOnlyList<ParticleMember> SlotProperties)
{
    public ParticleEmitterPlacement(string slotName, ParticleComponent emitter)
        : this(slotName, emitter, [])
    {
    }
}

/// <summary>An asset provider the effect uses, with the image the writer packs for a texture's URL.</summary>
public sealed record ParticlePart(string Name, ParticleComponent Component, byte[]? Image = null);

/// <summary>One PhotonDust system and its wiring, held as the model's shape rather than as member values.</summary>
public sealed record ParticleEffect(
    string Name,
    IReadOnlyList<ParticleMember> System,
    IReadOnlyList<ParticleMember> Style,
    ParticleComponent Renderer,
    IReadOnlyList<ParticleComponent> Modules,
    IReadOnlyList<ParticleEmitterPlacement> Emitters,
    IReadOnlyList<ParticlePart> Parts)
{
    public ParticleValue? SystemMember(string name) => System.FirstOrDefault(member => member.Name == name)?.Value;

    public ParticlePart? Part(string name) => Parts.FirstOrDefault(part => part.Name == name);
}

/// <summary>Ids written into the effect's text, each derived from a name so a read finds the same one again.</summary>
public static class ParticleNames
{
    /// <summary>A part name as an id: lower case words joined by underscores.</summary>
    public static string Id(string name)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (char character in name)
        {
            if (char.IsLetterOrDigit(character))
                word.Append(char.ToLowerInvariant(character));
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        // the prefix keeps a part's id clear of keywords and of the ids the writer gives modules and emitters
        return "part_" + (words.Count > 0 ? string.Join('_', words) : "unnamed");
    }
}
