using System.Globalization;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

/// <summary>Members as ISyncMember.Save saves them: a SyncElement as { ID, Data }, a SyncObject as a Worker, { ID, members }.</summary>
public sealed partial class ObjectRecordWriter
{
    private const string LinearKey = "LinearKey";
    private const string CurveKey = "CurveKey";
    private static readonly string[] CurveKeyParts = ["Time", "Value", "LeftTangent", "RightTangent"];
    // A new SyncPlayback's speed, and SyncPlayback.DEFAULT_MAX_ERROR.
    private const double PlaybackSpeed = 1;
    private const double PlaybackMaxError = 5;

    private DataTreeNode SaveMember(CatalogMember member, Expression value, string id) =>
        member.Kind == MemberKind.Struct ? SaveStructure(member, value, id) : Field(id, EncodeMember(member, value));

    private DataTreeNode EncodeMember(CatalogMember member, Expression value) => member.Kind switch
    {
        MemberKind.Field => ValueEncoder.Encode(value, member.Type!, _catalog),
        MemberKind.Reference or MemberKind.Drive => ReferenceValue(value),
        MemberKind.List => ElementsOf(value, item => Field(NewId(), ValueEncoder.Encode(item, member.Type!, _catalog))),
        MemberKind.ReferenceList => ElementsOf(value, item => Field(NewId(), ReferenceValue(item))),
        MemberKind.Type => TypeValue(value),
        MemberKind.TypeList => ElementsOf(value, item => Field(NewId(), TypeValue(item))),
        MemberKind.Delegate => DelegateValue(value),
        MemberKind.DelegateList => ElementsOf(value, item => Field(NewId(), DelegateValue(item))),
        MemberKind.Array => ArrayValue(member, value),
        MemberKind.StructList => ElementsOf(value, item => SaveMember(member.Value!, item, NewId())),
        MemberKind.Dictionary => DictionaryValue(member, value),
        MemberKind.Playback => PlaybackValue(value),
        _ => throw new ObjectSaveException($"version 1 cannot save the {member.Kind} member {member.Name}"),
    };

    // SyncElementList.InternalSave and SyncList.InternalSave: each element saved as a member of its own.
    private static DataTreeList ElementsOf(Expression value, Func<Expression, DataTreeNode> save)
    {
        var list = new DataTreeList();
        foreach (var item in ((ListExpression)value).Items)
            list.Add(save(item));
        return list;
    }

    // Only the members the text sets: Worker.Load skips absent members, so the rest keep the structure's defaults.
    private DataTreeDictionary SaveStructure(CatalogMember member, Expression value, string id)
    {
        var members = _catalog.SyncObjectMembers(member.Type!)
            ?? throw new ObjectSaveException($"the catalog does not describe the structure {member.Type}");
        var structure = new DataTreeDictionary();
        structure.Add("ID", new DataTreeValue(id));
        foreach (var entry in ((BlockExpression)value).Entries)
        {
            var name = ((NameExpression)entry.Key).Name;
            structure.Add(name, SaveMember(members[name], entry.Value, NewId()));
        }

        return structure;
    }

    // InternalLoad has no default for Play, Loop, RawPosition or Speed, so an unset part is written as a new playback holds it.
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

    // SyncDictionary.InternalSave: each key as Coder<K>.EncodeToString gives it, each value saved as a member.
    private DataTreeDictionary DictionaryValue(CatalogMember member, Expression value)
    {
        var dictionary = new DataTreeDictionary();
        foreach (var entry in ((BlockExpression)value).Entries)
            dictionary.Add(DictionaryKey(entry.Key, member.KeyType!), SaveMember(member.Value!, entry.Value, NewId()));
        return dictionary;
    }

    // Coder<K>.EncodeToString: an enum by its name (Enums.AsString), anything else by its invariant ToString.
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
            "float" => ((float)Number(literal)).ToString(CultureInfo.InvariantCulture),
            "double" => Number(literal).ToString(CultureInfo.InvariantCulture),
            _ => throw new ObjectSaveException($"version 1 cannot save a dictionary keyed by {keyType}"),
        };
    }

    private static double Number(LiteralExpression literal) => literal.Value is decimal whole ? (double)whole : (double)literal.Value!;

    // SyncType.InternalSave: SaveControl.SaveType, the type's index in the record's type table, or -1 for none.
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

    // SyncArrayBase.InternalSave gives an element no id of its own; SyncLinear and SyncCurve save a keyframe by its parts.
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
        foreach (var item in ((ListExpression)value).Items)
        {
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
}
