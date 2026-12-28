using System.Globalization;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;

namespace Resonite.Objects.Reading;

public sealed partial class RecordReader
{
    private void Claim(DataTreeNode? idNode, Owner owner, string where)
    {
        if (idNode is not DataTreeValue { Value: string id })
        {
            Refuse($"{where} has no id");
            return;
        }

        if (!_owners.TryAdd(id, owner))
            Refuse($"{where} has the id {id}, which an earlier element already has");
    }

    private SlotEntry IndexSlot(DataTreeDictionary data, string path)
    {
        var slot = new SlotEntry(path);
        foreach (var (key, value) in data.Children)
        {
            switch (key)
            {
                case IdKey:
                    Claim(value, new Owner(slot, null, false), path);
                    break;
                case ParentField:
                    Claim(value, new Owner(slot, ParentField, false), $"{path} {ParentField}");
                    break;
                case "Children":
                    foreach (var child in ((DataTreeList)value).Children.Cast<DataTreeDictionary>())
                    {
                        if (IndexGraph(child, $"{path}/{SlotName(child)}") is { } graph)
                            slot.Graphs.Add(graph);
                        else
                            slot.Children.Add(IndexSlot(child, $"{path}/{SlotName(child)}"));
                    }

                    break;
                case ComponentsField:
                    var bag = (DataTreeDictionary)value;
                    Claim(bag[IdKey], new Owner(slot, ComponentsField, false), $"{path} {ComponentsField}");
                    foreach (var entry in ((DataTreeList)bag[DataKey]).Children.Cast<DataTreeDictionary>())
                        slot.Components.Add(IndexComponent(entry, path));
                    break;
                default:
                    if (key != NameField && !SlotProperties.Types.ContainsKey(key))
                    {
                        Refuse($"slot {path} holds {key}, which is not a slot field Slot.Save writes");
                        break;
                    }

                    var field = (DataTreeDictionary)value;
                    Claim(field[IdKey], new Owner(slot, key, false), $"{path} {key}");
                    slot.Fields.Add(key, field[DataKey]);
                    break;
            }
        }

        if (slot.Fields.TryGet(NameField, out var name) && name is DataTreeValue { Value: string text })
            slot.Name = Unescape(text);
        else
            Refuse($"slot {path} has no name, which a text slot needs");
        return slot;
    }

    private static string SlotName(DataTreeDictionary data) =>
        data.TryGet(NameField, out var field) && field is DataTreeDictionary { Children: var children } && children.TryGetValue(DataKey, out var name) && name is DataTreeValue { Value: string text }
            ? Unescape(text)
            : Unreadable;

    private ComponentEntry IndexComponent(DataTreeDictionary entry, string slotPath)
    {
        int typeIndex = Convert.ToInt32(((DataTreeValue)entry["Type"]).Value, CultureInfo.InvariantCulture);
        string encoded = typeIndex >= 0 && typeIndex < _types.Count ? _types[typeIndex] : Unreadable;
        var data = (DataTreeDictionary)entry[DataKey];
        var resolved = ResolveComponentType(encoded);
        var component = resolved is { } binding
            ? new ComponentEntry($"{slotPath} {binding.Text}") { Binding = binding.Binding, TypeText = binding.Text, Data = data }
            : new ComponentEntry($"{slotPath} component {encoded}") { Data = data };
        if (component.Binding is { } bound)
        {
            int saved = _typeVersions.GetValueOrDefault(encoded);
            if (saved != bound.Definition.Version)
                Refuse($"{component.Where} was saved at type version {saved} and the catalog's is {bound.Definition.Version}; the engine would upgrade it on load, which the text cannot say");
        }
        else
        {
            Refuse($"{component.Where} is not a component of the catalog");
        }

        foreach (var (key, value) in component.Data.Children)
        {
            if (key == IdKey)
                Claim(value, new Owner(component, null, false), component.Where);
            else if (key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                Claim(value, new Owner(component, key[..^IdOnlySuffix.Length], false), $"{component.Where} {key}");
            else if (value is DataTreeDictionary field)
            {
                Claim(field[IdKey], new Owner(component, key, false), $"{component.Where} {key}");
                if (!field.TryGet(DataKey, out var fieldData))
                    ClaimStructure(component, key, field);
                else if (fieldData is DataTreeList items && items.Children.All(item => item is DataTreeDictionary listItem && listItem.TryGet(IdKey, out _)))
                    for (int index = 0; index < items.Children.Count; index++)
                    {
                        var item = (DataTreeDictionary)items.Children[index];
                        if (IsStructure(item))
                        {
                            Claim(item[IdKey], new Owner(component, $"{key}[{index}]", false), $"{component.Where} {key}[{index}]");
                            ClaimStructure(component, $"{key}[{index}]", item);
                        }
                        else
                        {
                            Claim(item[IdKey], new Owner(component, key, true), $"{component.Where} {key} item");
                        }
                    }
            }
        }

        return component;
    }

    // A list item with more than an id and data is a structure.
    private static bool IsStructure(DataTreeDictionary item) => item.Children.Keys.Any(key => key is not (IdKey or DataKey));

    private void ClaimStructure(ComponentEntry component, string path, DataTreeDictionary structure)
    {
        foreach (var (key, value) in structure.Children)
        {
            if (key == IdKey)
                continue;
            if (key.EndsWith(IdOnlySuffix, StringComparison.Ordinal) && value is DataTreeValue)
                Claim(value, new Owner(component, $"{path}.{key[..^IdOnlySuffix.Length]}", false), $"{component.Where} {path}.{key}");
            else if (value is DataTreeDictionary member)
            {
                Claim(member[IdKey], new Owner(component, $"{path}.{key}", false), $"{component.Where} {path}.{key}");
                if (!member.TryGet(DataKey, out _))
                    ClaimStructure(component, $"{path}.{key}", member);
            }
        }
    }

    // TypeManager.EncodeType gives "[Assembly]Namespace.Type<argument,argument?>", "?" for nullable.
    private (BoundComponent Binding, string Text)? ResolveComponentType(string encoded)
    {
        if (!SplitGeneric(encoded, out string baseName, out var arguments))
            return null;
        if (!_componentsByEncoding.TryGetValue((baseName, arguments.Count), out var definition))
            return null;
        var argumentNames = new List<Resonite.Code.Syntax.TypeName>();
        foreach (string argument in arguments)
        {
            if (ResolveArgument(argument) is not { } name)
                return null;
            argumentNames.Add(name);
        }

        var binding = new BoundComponent(definition, argumentNames);
        return (binding, binding.DisplayName);
    }

    private Resonite.Code.Syntax.TypeName? ResolveArgument(string encoded)
    {
        bool nullable = encoded.EndsWith('?');
        string bare = nullable ? encoded[..^1] : encoded;
        string? name = _typesByEncoding.GetValueOrDefault(bare);
        IReadOnlyList<Resonite.Code.Syntax.TypeName> inner = [];
        if (name is null)
        {
            if (ResolveComponentType(bare) is not { } component)
                return null;
            name = Catalog.KeyBaseName(component.Binding.Definition.Name);
            inner = component.Binding.Arguments;
        }

        return new Resonite.Code.Syntax.TypeName(name, inner, nullable, default);
    }

    internal static bool SplitGeneric(string encoded, out string baseName, out List<string> arguments)
    {
        arguments = [];
        int open = encoded.IndexOf('<');
        if (open < 0)
        {
            baseName = encoded;
            return true;
        }

        // The arguments may sit inside the name, as in FieldDriveBase<float>+Proxy.
        int depth = 0, start = open + 1;
        for (int index = start; index < encoded.Length; index++)
        {
            char character = encoded[index];
            if (character == '<')
                depth++;
            else if (character == '>' && depth > 0)
                depth--;
            else if (character == ',' && depth == 0)
            {
                arguments.Add(encoded[start..index]);
                start = index + 1;
            }
            else if (character == '>')
            {
                arguments.Add(encoded[start..index]);
                baseName = encoded[..open] + encoded[(index + 1)..];
                return true;
            }
        }

        baseName = encoded;
        return false;
    }
}
