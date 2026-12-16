using Resonite.Code.Catalogs;
using Resonite.Code.Ui;

namespace Resonite.Objects.Uix;

/// <summary>Resolves a press action's "#id" targets to the built elements' fields and slots.</summary>
internal sealed class UixPressTargets(IReadOnlyDictionary<string, (UiSlot Slot, UiComponent Main)> built, Catalog catalog) : IPressTargets
{
    private static readonly Dictionary<string, string> SlotFields = new(StringComparer.Ordinal)
    {
        ["Active"] = "bool", ["Persistent"] = "bool", ["Name"] = "string", ["Tag"] = "string", ["Order"] = "long",
    };

    public PressField Field(string targetId, string? member)
    {
        var (element, wantSlot) = Resolve(targetId);
        if (string.IsNullOrEmpty(member))
            throw new PressActionException($"targetId '{targetId}' names {(wantSlot ? "a slot" : "the " + element.Main.Type)}, not a field; add 'member'");
        if (member.Contains('.'))
            throw new PressActionException($"member '{member}' is a path; a press writes one field of the element, such as 'Value'");
        if (wantSlot)
        {
            string field = member is "ActiveSelf" or "ActiveSelf_Field" ? "Active" : member;
            return SlotFields.TryGetValue(field, out string? slotType)
                ? new PressField(element.Slot.Field(field), slotType)
                : throw new PressActionException($"a slot's member '{member}' is not one a press writes; valid: {string.Join(", ", SlotFields.Keys)}");
        }

        var (name, arguments) = TypeText.Split(element.Main.Type);
        var component = catalog.FindComponent(name, arguments.Count)
            ?? throw new PressActionException($"the catalog has no component {element.Main.Type}");
        if (!component.Members.TryGetValue(member, out var found) || found.Type is not { } declared)
            throw new PressActionException($"{element.Main.Type} has no value field '{member}'; fields: {string.Join(", ", component.Members.Where(pair => pair.Value.Type is not null).Select(pair => pair.Key))}");
        return new PressField(element.Main.Field(member), TypeText.Substitute(declared, component.TypeParameters, arguments));
    }

    public object Slot(string targetId) => new UiReference(Resolve(targetId).Element.Slot);

    private ((UiSlot Slot, UiComponent Main) Element, bool WantSlot) Resolve(string targetId)
    {
        if (!targetId.StartsWith('#'))
            throw new PressActionException($"targetId '{targetId}' must be \"#id\" of an element in this spec");
        string id = targetId[1..];
        bool wantSlot = false;
        if (id.EndsWith(":slot", StringComparison.Ordinal))
        {
            id = id[..^":slot".Length];
            wantSlot = true;
        }
        return built.TryGetValue(id, out var element)
            ? (element, wantSlot)
            : throw new PressActionException($"targetId '{targetId}': no element has id '{id}' (ids: {(built.Count == 0 ? "none" : string.Join(", ", built.Keys))})");
    }
}
