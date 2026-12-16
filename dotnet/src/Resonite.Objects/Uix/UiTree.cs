using System.Text;
using Resonite.Objects.Text;

namespace Resonite.Objects.Uix;

/// <summary>A reference member's value: a component, a slot, or one member of either.</summary>
internal sealed record UiReference(object Target, string? Member = null);

/// <summary>One element of a component's list member, with its members in the order set.</summary>
internal sealed class UiStructure
{
    public Dictionary<string, object?> Members { get; } = new(StringComparer.Ordinal);

    public UiStructure Set(string member, object? value)
    {
        Members[member] = value;
        return this;
    }
}

/// <summary>A reference the engine fills with a world-shared component, replaced by the writer.</summary>
internal sealed record UiWorldShared(string What);

// Members hold Code text, a UiReference, a UiStructure, a list of those, or a UiWorldShared.
/// <summary>A slot of a UI being written, with members, components and children in engine order.</summary>
internal sealed class UiSlot(string name, UiSlot? parent)
{
    public string Name { get; set; } = name;
    public string? Id { get; set; }
    public UiSlot? Parent { get; } = parent;
    public Dictionary<string, object?> Members { get; } = new(StringComparer.Ordinal);
    public List<UiComponent> Components { get; } = [];
    public List<UiSlot> Children { get; } = [];

    // Slot.AddSlot
    public UiSlot AddSlot(string name)
    {
        var child = new UiSlot(name, this);
        Children.Add(child);
        return child;
    }

    // Slot.AttachComponent<T>
    public UiComponent Attach(string type)
    {
        var component = new UiComponent(type, this);
        Components.Add(component);
        return component;
    }

    // Slot.GetComponent<T>
    public UiComponent? Get(string type) => Components.FirstOrDefault(component => component.Type == type);

    // Slot.GetComponentOrAttach<T>
    public UiComponent GetOrAttach(string type) => Get(type) ?? Attach(type);

    public UiReference Field(string member) => new(this, member);
}

internal sealed class UiComponent(string type, UiSlot slot)
{
    public string Type { get; } = type;
    public UiSlot Slot { get; } = slot;
    public string? Id { get; set; }
    public Dictionary<string, object?> Members { get; } = new(StringComparer.Ordinal);

    public UiComponent Set(string member, object? value)
    {
        Members[member] = value;
        return this;
    }

    public UiReference Reference => new(this);

    public UiReference Field(string member) => new(this, member);
}

/// <summary>Renders a slot tree as a Resonite Code object, giving ids only to what a reference names.</summary>
internal static class UiTreeText
{
    public static string Write(UiSlot root)
    {
        NameReferenced(root, UixSpec.GeneratedIdPrefix);
        var text = new StringBuilder();
        text.AppendLine($"object {RcodeText.Name(root.Name)}{As(root.Id)} {{");
        Body(text, root, "  ");
        text.AppendLine("}");
        return text.ToString();
    }

    public static string Fragment(UiSlot root, string generatedIdPrefix, string indent)
    {
        NameReferenced(root, generatedIdPrefix);
        var text = new StringBuilder();
        text.AppendLine($"{indent}slot {RcodeText.Name(root.Name)}{As(root.Id)} {{");
        Body(text, root, indent + "  ");
        text.Append($"{indent}}}");
        return text.ToString();
    }

    private static void NameReferenced(UiSlot root, string generatedIdPrefix)
    {
        var referenced = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Collect(root, referenced);
        int next = 0;
        void Name(UiSlot slot)
        {
            if (referenced.Contains(slot) && slot.Id is null)
                slot.Id = generatedIdPrefix + next++;
            foreach (var component in slot.Components)
                if (referenced.Contains(component) && component.Id is null)
                    component.Id = generatedIdPrefix + next++;
            foreach (var child in slot.Children)
                Name(child);
        }
        Name(root);
    }

    private static void Body(StringBuilder text, UiSlot slot, string indent)
    {
        foreach (var (member, value) in slot.Members)
            text.AppendLine($"{indent}{member} = {Value(value)}");
        foreach (var component in slot.Components)
        {
            string members = string.Join("; ", component.Members.Select(member => $"{member.Key} = {Value(member.Value)}"));
            text.AppendLine($"{indent}{component.Type}{As(component.Id)}{(members.Length == 0 ? "" : $" {{ {members} }}")}");
        }
        foreach (var child in slot.Children)
        {
            text.AppendLine($"{indent}slot {RcodeText.Name(child.Name)}{As(child.Id)} {{");
            Body(text, child, indent + "  ");
            text.AppendLine($"{indent}}}");
        }
    }

    private static string As(string? id) => id is null ? "" : $" as {id}";

    private static string Value(object? value) => value switch
    {
        null => "null",
        string literal => literal,
        UiReference { Target: UiComponent component, Member: var member } => $"@{component.Id}{(member is null ? "" : "." + member)}",
        UiReference { Target: UiSlot slot, Member: var member } => $"@{slot.Id}{(member is null ? "" : "." + member)}",
        IEnumerable<object?> list => $"[{string.Join(", ", list.Select(Value))}]",
        UiStructure structure => $"{{ {string.Join("; ", structure.Members.Select(member => $"{member.Key} = {Value(member.Value)}"))} }}",
        UiWorldShared shared => throw new InvalidOperationException($"the {shared.What} was left unresolved"),
        _ => throw new InvalidOperationException($"a member holds {value.GetType().Name}"),
    };

    private static void Collect(UiSlot slot, HashSet<object> referenced)
    {
        void Add(object? value)
        {
            switch (value)
            {
                case UiReference reference:
                    referenced.Add(reference.Target);
                    break;
                case IEnumerable<object?> list:
                    foreach (var item in list)
                        Add(item);
                    break;
                case UiStructure structure:
                    foreach (var member in structure.Members.Values)
                        Add(member);
                    break;
            }
        }

        foreach (var value in slot.Members.Values)
            Add(value);
        foreach (var component in slot.Components)
            foreach (var value in component.Members.Values)
                Add(value);
        foreach (var child in slot.Children)
            Collect(child, referenced);
    }
}
