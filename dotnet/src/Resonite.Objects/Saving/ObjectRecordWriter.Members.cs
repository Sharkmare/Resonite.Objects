using System.Globalization;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

/// <summary>Members as ISyncMember.Save saves them: SyncElement as { ID, Data }, SyncObject as { ID, members }.</summary>
public sealed partial class ObjectRecordWriter
{
    private const string LinearKey = "LinearKey";
    private const string CurveKey = "CurveKey";
    private static readonly string[] CurveKeyParts = ["Time", "Value", "LeftTangent", "RightTangent"];
    // A new SyncPlayback's speed, and SyncPlayback.DEFAULT_MAX_ERROR.
    private const double PlaybackSpeed = 1;
    private const double PlaybackMaxError = 5;

    // A member keeps its path under the component so a reference finds its id, a dictionary's has none.
    private DataTreeNode SaveMember(CatalogMember member, Expression value, string id, object? owner = null, string? path = null) =>
        member.Kind == MemberKind.Struct ? SaveStructure(member, value, id, owner, path) : Field(id, EncodeMember(member, value, owner, path));

    private string IdAt(object? owner, string? path) => owner is null || path is null ? NewId() : MemberIdOf(owner, path);

    private DataTreeNode EncodeMember(CatalogMember member, Expression value, object? owner, string? path) => member.Kind switch
    {
        MemberKind.Field => ValueEncoder.Encode(value, member.Type!, _catalog),
        MemberKind.Reference or MemberKind.Drive => ReferenceValue(value),
        MemberKind.List => ElementsOf(value, owner, path, (item, id) => Field(id, ValueEncoder.Encode(item, member.Type!, _catalog))),
        MemberKind.ReferenceList => ElementsOf(value, owner, path, (item, id) => Field(id, ReferenceValue(item))),
        MemberKind.Type => TypeValue(value),
        MemberKind.TypeList => ElementsOf(value, owner, path, (item, id) => Field(id, TypeValue(item))),
        MemberKind.Delegate => DelegateValue(value),
        MemberKind.DelegateList => ElementsOf(value, owner, path, (item, id) => Field(id, DelegateValue(item))),
        MemberKind.Array => ArrayValue(member, value),
        MemberKind.StructList => StructElements(member, value, owner, path),
        MemberKind.Dictionary => DictionaryValue(member, value),
        MemberKind.Playback => PlaybackValue(value),
        _ => throw new ObjectSaveException($"version 1 cannot save the {member.Kind} member {member.Name}"),
    };

    // Each element is saved as a member of its own, with the ID a reference to @id.List[N] names.
    private DataTreeList ElementsOf(Expression value, object? owner, string? path, Func<Expression, string, DataTreeNode> save)
    {
        var list = new DataTreeList();
        var items = ((ListExpression)value).Items;
        for (var index = 0; index < items.Count; index++)
        {
            string? elementPath = path is null ? null : $"{path}[{index}]";
            if (owner is not null && elementPath is not null)
                _writtenMembers.Add((owner, elementPath));
            list.Add(save(items[index], IdAt(owner, elementPath)));
        }

        return list;
    }

    private DataTreeList StructElements(CatalogMember member, Expression value, object? owner, string? path)
    {
        var list = new DataTreeList();
        var items = ((ListExpression)value).Items;
        for (var index = 0; index < items.Count; index++)
        {
            string? elementPath = path is null ? null : $"{path}[{index}]";
            if (owner is not null && elementPath is not null)
                _writtenMembers.Add((owner, elementPath));
            list.Add(SaveMember(member.Value!, items[index], IdAt(owner, elementPath), owner, elementPath));
        }

        return list;
    }

    // Only the members the text sets, because Worker.Load leaves an absent member at its default.
    private DataTreeDictionary SaveStructure(CatalogMember member, Expression value, string id, object? owner, string? path)
    {
        var members = _catalog.SyncObjectMembers(member.Type!)
            ?? throw new ObjectSaveException($"the catalog does not describe the structure {member.Type}");
        var structure = new DataTreeDictionary();
        structure.Add("ID", new DataTreeValue(id));
        foreach (var entry in ((BlockExpression)value).Entries)
        {
            var name = ((NameExpression)entry.Key).Name;
            string? memberPath = path is null ? null : $"{path}.{name}";
            structure.Add(name, SaveMember(members[name], entry.Value, IdAt(owner, memberPath), owner, memberPath));
            if (owner is not null && memberPath is not null)
                _writtenMembers.Add((owner, memberPath));
        }

        if (owner is not null && path is not null)
            _structures[(owner, path)] = structure;
        return structure;
    }

    // SyncPlayback.InternalLoad defaults no part, so an unset one is written as a new playback holds it.
    private DataTreeDictionary PlaybackValue(Expression value)
    {
        var parts = ((BlockExpression)value).Entries.ToDictionary(entry => ((NameExpression)entry.Key).Name, entry => entry.Value);
        object Part(string name, string type, object unset) =>
            parts.TryGetValue(name, out var part) ? ((DataTreeValue)ValueEncoder.Encode(part, type, _catalog)).Value! : unset;
        var playback = new DataTreeDictionary();
        playback.Add("Play", new DataTreeValue(Part("Play", "bool", false)));
        playback.Add("Loop", new DataTreeValue(Part("Loop", "bool", false)));
        playback.Add("RawPosition", new DataTreeValue(Part("Position", "float", 0.0)));
        playback.Add("Speed", new DataTreeValue(Part("Speed", "float", PlaybackSpeed)));
        playback.Add("MaxError", new DataTreeValue(PlaybackMaxError));
        playback.Add("MaxDeviation", new DataTreeValue(PlaybackMaxError));
        return playback;
    }

    // SyncDictionary.InternalSave: keys as Coder<K>.EncodeToString gives them, values saved as members.
    private DataTreeDictionary DictionaryValue(CatalogMember member, Expression value)
    {
        var dictionary = new DataTreeDictionary();
        foreach (var entry in ((BlockExpression)value).Entries)
            dictionary.Add(DictionaryKey(entry.Key, member.KeyType!), SaveMember(member.Value!, entry.Value, NewId()));
        return dictionary;
    }

    // Coder<K>.EncodeToString: an enum by name (Enums.AsString), anything else by invariant ToString.
    private string DictionaryKey(Expression key, string keyType)
    {
        if (_catalog.FindType(keyType) is { Kind: TypeKind.Enum })
        {
            if (key is NameExpression name)
                return name.Name;
            throw new ObjectSaveException($"a {keyType} dictionary key of several flags cannot be saved; Coder<{keyType}>.EncodeToString of one was not checked against the engine");
        }

        var literal = (LiteralExpression)key;
        return keyType switch
        {
            "string" => (string)literal.Value!,
            "bool" => ((bool)literal.Value!).ToString(),
            "byte" or "sbyte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" => ((decimal)literal.Value!).ToString(CultureInfo.InvariantCulture),
            "float" => ValueEncoder.Single(literal).ToString(CultureInfo.InvariantCulture),
            "double" => ValueEncoder.Double(literal).ToString(CultureInfo.InvariantCulture),
            _ => throw new ObjectSaveException($"version 1 cannot save a dictionary keyed by {keyType}"),
        };
    }

    private static double Number(LiteralExpression literal) => literal.Value is decimal whole ? (double)whole : (double)literal.Value!;

    // SyncType.InternalSave: the type's index in the record's type table (SaveControl.SaveType), or -1.
    private DataTreeValue TypeValue(Expression value) => value switch
    {
        LiteralExpression { Kind: LiteralKind.Null } => new DataTreeValue(-1),
        TypeOfExpression typeOf => new DataTreeValue(TypeIndex(EncodeTypeArgument(typeOf.Type), 0)),
        _ => throw new ObjectSaveException($"a type member holds typeof(...) or null, not {value}"),
    };

    // SyncDelegate.InternalSave writes Type only for a static method, which the language does not write.
    private DataTreeDictionary DelegateValue(Expression value)
    {
        var saved = new DataTreeDictionary();
        if (value is LiteralExpression { Kind: LiteralKind.Null })
        {
            saved.Add("Target", DataTreeValue.Null);
            return saved;
        }

        var reference = (ReferenceExpression)value;
        saved.Add("Target", ReferenceValue(reference with { Members = [] }));
        saved.Add("Method", new DataTreeValue(reference.Members[0]));
        return saved;
    }

    // SyncLinear and SyncCurve save each keyframe as its parts, with no id of its own (SyncArrayBase).
    private DataTreeList ArrayValue(CatalogMember member, Expression value)
    {
        var (name, arguments) = TypeText.Split(member.Type!);
        var parts = name switch
        {
            LinearKey when arguments.Count == 1 => 2,
            CurveKey when arguments.Count == 1 => 4,
            _ => 0,
        };
        var list = new DataTreeList();
        ValueShapes.EncodableElements.TryGetValue(member.Type!, out var encodableParts);
        foreach (var item in ((ListExpression)value).Items)
        {
            if (encodableParts is not null)
            {
                list.Add(EncodableElement(encodableParts, ((CallExpression)item).Arguments));
                continue;
            }

            if (parts == 0)
            {
                list.Add(ValueEncoder.Encode(item, member.Type!, _catalog));
                continue;
            }

            var keyframe = new DataTreeDictionary();
            var values = ((CallExpression)item).Arguments;
            keyframe.Add(CurveKeyParts[0], ValueEncoder.Encode(values[0].Value, "float", _catalog));
            for (var index = 1; index < parts; index++)
                keyframe.Add(CurveKeyParts[index], ValueEncoder.Encode(values[index].Value, arguments[0], _catalog));
            list.Add(keyframe);
        }

        return list;
    }

    // StripePoint and TubePoint save through IEncodable.Save as a dictionary of their parts.
    private DataTreeDictionary EncodableElement(IReadOnlyList<(string Name, string Type)> parts, IReadOnlyList<Argument> values)
    {
        var element = new DataTreeDictionary();
        for (var index = 0; index < parts.Count; index++)
            element.Add(parts[index].Name, ValueEncoder.Encode(values[index].Value, parts[index].Type, _catalog));
        return element;
    }
}
