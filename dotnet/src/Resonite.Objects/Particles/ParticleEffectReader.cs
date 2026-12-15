using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Syntax;
using Resonite.Objects.Reading;

namespace Resonite.Objects.Particles;

public sealed class ParticleReadException(IReadOnlyList<string> reasons)
    : Exception($"the object cannot be read as a particle effect: {string.Join("; ", reasons)}")
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}

/// <summary>Reads a checked object back into a <see cref="ParticleEffect"/> by following the wiring, wherever its components sit.</summary>
public sealed class ParticleEffectReader
{
    private const string EmitterBase = "ParticleEmitter";

    private readonly ObjectModel _model;
    private readonly Catalog _catalog;
    private readonly List<string> _reasons = [];
    private readonly Dictionary<ObjectComponent, ObjectSlot> _slotOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ObjectComponent, string> _partNames = new(ReferenceEqualityComparer.Instance);
    private readonly List<ParticlePart> _parts = [];
    private HashSet<ObjectComponent> _wired = new(ReferenceEqualityComparer.Instance);

    private ParticleEffectReader(ObjectModel model, Catalog catalog)
    {
        _model = model;
        _catalog = catalog;
        Index(model.Root);
    }

    public static ParticleEffect FromObject(ObjectModel model, Catalog catalog) => new ParticleEffectReader(model, catalog).Read();

    /// <summary>The object of a checked text that holds one particle effect.</summary>
    public static ParticleEffect FromText(string text, Catalog catalog)
    {
        var check = Checker.Check(text, catalog);
        if (check.HasErrors)
            throw new ParticleReadException([.. check.Findings.Where(finding => finding.Severity == Severity.Error).Select(finding => finding.ToString())]);
        return check.Objects.Count == 1 ? FromObject(check.Objects[0], catalog) : throw new ParticleReadException([$"the text holds {check.Objects.Count} objects, not one"]);
    }

    private void Index(ObjectSlot slot)
    {
        foreach (var component in slot.Components)
            _slotOf[component] = slot;
        foreach (var child in slot.Children)
            Index(child);
    }

    private ParticleEffect Read()
    {
        var systems = _slotOf.Keys.Where(component => TypeOf(component) == "ParticleSystem").ToList();
        if (systems.Count != 1)
            throw new ParticleReadException([$"the object holds {systems.Count} ParticleSystem components; a particle effect is one"]);
        var system = systems[0];
        var style = Target(system, "Style") ?? throw new ParticleReadException(["the ParticleSystem has no Style, so the engine never registers it"]);
        var renderer = Target(style, "Renderer") ?? throw new ParticleReadException(["the ParticleStyle has no Renderer"]);
        var modules = ListTargets(style, "Modules");
        var emitters = _slotOf.Keys.Where(component => IsEmitter(component) && Target(component, "System") == system).ToList();
        _wired = new HashSet<ObjectComponent>([system, style, renderer, .. modules, .. emitters], ReferenceEqualityComparer.Instance);

        var effect = new ParticleEffect(
            _model.Declaration.Name,
            Values(system, "Style"),
            Values(style, "Renderer", "Modules"),
            Component(renderer),
            [.. modules.Select(module => Component(module))],
            [.. emitters.Select(Placement)],
            _parts);
        if (_reasons.Count > 0)
            throw new ParticleReadException(_reasons);
        return effect;
    }

    private ParticleEmitterPlacement Placement(ObjectComponent emitter)
    {
        var slot = _slotOf[emitter];
        var properties = slot.Properties
            .Select(property => new ParticleMember(property.Name, Literal(property.Value, SlotProperties.Types[property.Name], $"slot {slot.Name}.{property.Name}")))
            .ToList();
        return new ParticleEmitterPlacement(slot.Name, Component(emitter, "System"), properties);
    }

    private ParticleComponent Component(ObjectComponent component, params string[] wiring) => new(TypeOf(component)!, Values(component, wiring));

    private List<ParticleMember> Values(ObjectComponent component, params string[] wiring)
    {
        var members = new List<ParticleMember>();
        foreach (var member in component.Members.Where(member => !wiring.Contains(member.Member.Name)))
        {
            string where = $"{TypeOf(component)}.{member.Member.Name}";
            switch (member.Member.Kind)
            {
                case MemberKind.Reference:
                    members.Add(new(member.Member.Name, PartValue(member.Value, where)));
                    break;
                case MemberKind.Field:
                    members.Add(new(member.Member.Name, Literal(member.Value, member.Member.Type!, where)));
                    break;
                case MemberKind.List when member.Value is ListExpression list:
                    members.Add(new(member.Member.Name, ParticleValue.Literal(
                        $"[{string.Join(", ", list.Items.Select(item => Literal(item, member.Member.Type!, where).Text))}]")));
                    break;
                default:
                    _reasons.Add($"{where} is a {member.Member.Kind} member, which a particle effect does not hold");
                    break;
            }
        }
        return members;
    }

    private ParticleValue Literal(Expression value, string type, string where)
    {
        try
        {
            return ParticleValue.Literal(RecordReader.Literal(value, type, _catalog));
        }
        catch (RecordReadException exception)
        {
            _reasons.AddRange(exception.Reasons.Select(reason => $"{where}: {reason}"));
            return ParticleValue.Literal("?");
        }
    }

    // A reference out of the effect's wiring lands on a part, an asset provider named by its slot.
    private ParticleValue PartValue(Expression value, string where)
    {
        if (value is LiteralExpression { Kind: LiteralKind.Null })
            return ParticleValue.Literal("null");
        if (value is not ReferenceExpression { Members.Count: 0 } reference || !_model.Elements.TryGetValue(reference.Id, out var element) || element is not ComponentElement { Component: var target })
        {
            _reasons.Add($"{where} points at {value}, which is not a component of the object");
            return ParticleValue.Literal("?");
        }
        if (_wired.Contains(target))
        {
            _reasons.Add($"{where} points at the effect's own {TypeOf(target)}, which the model writes only as wiring");
            return ParticleValue.Literal("?");
        }
        if (!_partNames.TryGetValue(target, out string? name))
        {
            var slot = _slotOf[target];
            name = slot.Name;
            if (_parts.Any(part => part.Name == name))
            {
                _reasons.Add($"{where} points at a {TypeOf(target)} on slot {name}, which holds another part already; a part is named by its slot");
                return ParticleValue.Literal("?");
            }
            _partNames[target] = name;
            // the place is taken before the part's references are read, so parts keep their first-met order
            int place = _parts.Count;
            _parts.Add(new ParticlePart(name, new ParticleComponent(TypeOf(target)!)));
            _parts[place] = _parts[place] with { Component = Component(target) };
        }
        return ParticleValue.PartReference(name);
    }

    private ObjectComponent? Target(ObjectComponent component, string memberName) =>
        component.Members.FirstOrDefault(member => member.Member.Name == memberName)?.Value is ReferenceExpression { Members.Count: 0 } reference
        && _model.Elements.TryGetValue(reference.Id, out var element) && element is ComponentElement found
            ? found.Component
            : null;

    private List<ObjectComponent> ListTargets(ObjectComponent component, string memberName)
    {
        if (component.Members.FirstOrDefault(member => member.Member.Name == memberName)?.Value is not ListExpression list)
            return [];
        var targets = new List<ObjectComponent>();
        foreach (var item in list.Items)
        {
            if (item is ReferenceExpression { Members.Count: 0 } reference && _model.Elements.TryGetValue(reference.Id, out var element) && element is ComponentElement found)
                targets.Add(found.Component);
            else
                _reasons.Add($"{TypeOf(component)}.{memberName} holds {item}, which is not a component of the object");
        }
        return targets;
    }

    private static string? TypeOf(ObjectComponent component) => component.Binding?.Definition.Name;

    private static bool IsEmitter(ObjectComponent component) => component.Binding?.Definition.Implements.Contains(EmitterBase) == true;
}
