using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

// Writes a checked object as the data tree Slot.SaveObject produces: the header, the type table, and the slot
// tree with every slot's fields (Slot.Save) and every component (WorkerSaveLoad.SaveWorker). A component member
// the text leaves out is not written, so the loaded component keeps the value the engine gives a component it
// instantiates for loading (WorkerBag.InternalLoad, Worker.Load skips absent members).
public sealed partial class ObjectRecordWriter
{
    // The slot fields in the order Slot.Save writes them, with the value of a slot the text says nothing about.
    private static readonly (string Name, string Type)[] SlotFields =
    [
        ("Name", "string"), ("Tag", "string"), ("Active", "bool"), ("Persistent", "bool"),
        ("Position", "float3"), ("Rotation", "floatQ"), ("Scale", "float3"), ("OrderOffset", "long"),
    ];

    private readonly Catalog _catalog;
    private readonly SaveProfile _profile;
    private readonly ObjectModel _model;
    private readonly Dictionary<object, string> _ids = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(object Owner, string Member), string> _memberIds = [];
    private readonly HashSet<(object Owner, string Member)> _writtenMembers = [];
    private readonly Dictionary<object, DataTreeDictionary> _componentData = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlyDictionary<GraphDeclaration, LaidOutGraph> _graphs;
    private readonly List<string> _types = [];
    private readonly Dictionary<string, int> _typeVersions = new(StringComparer.Ordinal);
    private int _nextId;

    private ObjectRecordWriter(ObjectModel model, Catalog catalog, SaveProfile profile, IReadOnlyDictionary<GraphDeclaration, LaidOutGraph>? graphs)
    {
        _model = model;
        _graphs = graphs ?? new Dictionary<GraphDeclaration, LaidOutGraph>();
        _catalog = catalog;
        _profile = profile;
    }

    // Graphs holds each graph of the object as Resonite.Code lowered and laid it out; a graph without one is refused.
    public static DataTreeDictionary Write(ObjectModel model, Catalog catalog, SaveProfile profile, IReadOnlyDictionary<GraphDeclaration, LaidOutGraph>? graphs = null) =>
        new ObjectRecordWriter(model, catalog, profile, graphs).Write();

    private DataTreeDictionary Write()
    {
        var external = _model.Elements.Values.OfType<ExternalElement>().FirstOrDefault();
        if (external is not null)
            throw new ObjectSaveException($"external {external.Id} points outside the object, which a saved record cannot hold; version 1 saves only self-contained objects");

        var flags = new DataTreeDictionary();
        foreach (var (name, version) in _profile.FeatureFlags)
            flags.Add(name, new DataTreeValue(version));
        var root = new DataTreeDictionary();
        root.Add("VersionNumber", new DataTreeValue(_profile.VersionNumber));
        root.Add("FeatureFlags", flags);
        var objectTree = WriteSlot(_model.Root);
        AddIdOnlyMembers();

        var types = new DataTreeList();
        foreach (var type in _types)
            types.Add(new DataTreeValue(type));
        var typeVersions = new DataTreeDictionary();
        foreach (var (type, version) in _typeVersions)
            typeVersions.Add(type, new DataTreeValue(version));
        root.Add("Types", types);
        root.Add("TypeVersions", typeVersions);
        root.Add("Object", objectTree);
        return root;
    }

    // ReferenceTranslator gives every saved element a Guid; the order only has to be unique within the record.
    private string NewId() => new Guid((uint)_nextId++, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0).ToString();

    private string IdOf(object element)
    {
        if (!_ids.TryGetValue(element, out var id))
            _ids[element] = id = NewId();
        return id;
    }

    private string MemberIdOf(object owner, string member)
    {
        if (!_memberIds.TryGetValue((owner, member), out var id))
            _memberIds[(owner, member)] = id = NewId();
        return id;
    }

    private DataTreeDictionary WriteSlot(ObjectSlot slot)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("ID", new DataTreeValue(IdOf(slot)));
        // Slot.Save gives the component bag its id before the components, so the ids follow the engine's order.
        var componentsId = MemberIdOf(slot, "Components");
        var components = new DataTreeList();
        foreach (var component in slot.Components)
            components.Add(WriteComponent(component));
        dictionary.Add("Components", Field(componentsId, components));

        var properties = slot.Properties.ToDictionary(property => property.Name, property => property.Value);
        foreach (var (name, type) in SlotFields)
        {
            dictionary.Add(name, Field(MemberIdOf(slot, name), name == "Name"
                ? new DataTreeValue(ValueEncoder.EscapeString(slot.Name))
                : properties.TryGetValue(name, out var written) ? EncodeSlotProperty(name, written, type) : DefaultSlotField(name)));
            _writtenMembers.Add((slot, name));
        }

        dictionary.Add("ParentReference", new DataTreeValue(MemberIdOf(slot, "ParentReference")));
        var children = new DataTreeList();
        foreach (var child in slot.Children)
            children.Add(WriteSlot(child));
        foreach (var graph in slot.Graphs)
        {
            if (!_graphs.TryGetValue(graph, out var laidOut))
                throw new ObjectSaveException($"slot {slot.Name} holds graph {graph.Name}, which was not lowered to nodes; a graph is not left out silently");
            children.Add(WriteGraph(graph, laidOut));
        }

        dictionary.Add("Children", children);
        return dictionary;
    }

    // Slot.Save's fields for a slot the writer makes itself (a graph or a node slot): a name and a position.
    private void AddSlotFields(DataTreeDictionary dictionary, string name, IReadOnlyList<double> position)
    {
        foreach (var (field, _) in SlotFields)
        {
            DataTreeNode value = field switch
            {
                "Name" => new DataTreeValue(ValueEncoder.EscapeString(name)),
                "Position" => Floats(position.Select(coordinate => (double)(float)coordinate).ToArray()),
                _ => DefaultSlotField(field),
            };
            dictionary.Add(field, Field(NewId(), value));
        }
    }

    private static DataTreeNode DefaultSlotField(string name) => name switch
    {
        "Tag" => DataTreeValue.Null,
        "Active" or "Persistent" => new DataTreeValue(true),
        "Position" => Floats(0, 0, 0),
        "Rotation" => Floats(0, 0, 0, 1),
        "Scale" => Floats(1, 1, 1),
        _ => new DataTreeValue(0L),
    };

    private DataTreeNode EncodeSlotProperty(string name, Expression value, string type)
    {
        if (name == "Scale" && value is LiteralExpression { Kind: LiteralKind.Integer or LiteralKind.Number } uniform)
        {
            var scale = ValueEncoder.EncodeScalar(uniform, "float");
            return new DataTreeList { Children = { scale, scale, scale } };
        }

        return ValueEncoder.Encode(value, type, _catalog);
    }

    private DataTreeDictionary WriteComponent(ObjectComponent component)
    {
        var binding = component.Binding ?? throw new ObjectSaveException($"component {TypeText.Format(component.Type)} is not in the catalog");
        var data = new DataTreeDictionary();
        data.Add("ID", new DataTreeValue(IdOf(component)));
        foreach (var member in component.Members)
        {
            data.Add(member.Member.Name, Field(MemberIdOf(component, member.Member.Name), EncodeMember(member)));
            _writtenMembers.Add((component, member.Member.Name));
        }

        _componentData[component] = data;
        var entry = new DataTreeDictionary();
        entry.Add("Type", new DataTreeValue(TypeIndex(binding)));
        entry.Add("Data", data);
        return entry;
    }

    // A member something points at but the text does not set is written by its id alone (Worker.Load reads
    // "<Member>-ID" as the member's id without a value), so the reference resolves and the value stays the engine's.
    private void AddIdOnlyMembers()
    {
        foreach (var ((owner, member), id) in _memberIds)
        {
            if (_writtenMembers.Contains((owner, member)) || !_componentData.TryGetValue(owner, out var data))
                continue;
            data.Add(member + "-ID", new DataTreeValue(id));
        }
    }

    private DataTreeNode EncodeMember(ObjectMemberValue member) => member.Member.Kind switch
    {
        MemberKind.Field => ValueEncoder.Encode(member.Value, member.Member.Type!, _catalog),
        MemberKind.Reference or MemberKind.Drive => ReferenceValue(member.Value),
        MemberKind.List => ListOf(((ListExpression)member.Value).Items, item => ValueEncoder.Encode(item, member.Member.Type!, _catalog)),
        MemberKind.ReferenceList => ListOf(((ListExpression)member.Value).Items, ReferenceValue),
        _ => throw new ObjectSaveException($"version 1 cannot save the {member.Member.Kind} member {member.Member.Name}"),
    };

    // SyncElementList.InternalSave: each element is saved as a field of its own, { ID, Data }.
    private DataTreeList ListOf(IReadOnlyList<Expression> items, Func<Expression, DataTreeNode> encode)
    {
        var list = new DataTreeList();
        foreach (var item in items)
            list.Add(Field(NewId(), encode(item)));
        return list;
    }

    private DataTreeValue ReferenceValue(Expression value)
    {
        if (value is LiteralExpression { Kind: LiteralKind.Null })
            return DataTreeValue.Null;
        var reference = (ReferenceExpression)value;
        var element = _model.Elements[reference.Id];
        object owner = element switch
        {
            SlotElement slot => slot.Slot,
            ComponentElement component => component.Component,
            _ => throw new ObjectSaveException($"{reference} points at {element.GetType().Name}, which version 1 cannot save a reference to"),
        };
        if (reference.Members.Count == 0)
            return new DataTreeValue(IdOf(owner));
        if (reference.Members.Count > 1)
            throw new ObjectSaveException($"{reference} points inside a structure, which version 1 cannot save");
        return new DataTreeValue(MemberIdOf(owner, reference.Members[0]));
    }

    private int TypeIndex(BoundComponent binding) => TypeIndex(EncodeComponentType(binding), binding.Definition.Version);

    private int TypeIndex(string encoded, int version)
    {
        var index = _types.IndexOf(encoded);
        if (index < 0)
        {
            index = _types.Count;
            _types.Add(encoded);
        }

        // Worker.Save registers a type's version only when it is above 0 (SaveControl.RegisterTypeVersion).
        if (version > 0)
            _typeVersions.TryAdd(encoded, version);
        return index;
    }

    private string EncodeComponentType(BoundComponent binding) =>
        binding.Arguments.Count == 0
            ? binding.Definition.Encoded
            : $"{binding.Definition.Encoded}<{string.Join(",", binding.Arguments.Select(EncodeTypeArgument))}>";

    // TypeManager.EncodeType through ReflectionExtensions.FormatType: arguments joined by "," alone, a nullable as "T?".
    private string EncodeTypeArgument(TypeName type)
    {
        string encoded;
        if (type.Arguments.Count == 0 && _catalog.FindType(type.Name) is { } known)
            encoded = known.Encoded;
        else if (_catalog.FindComponent(type.Name, type.Arguments.Count) is { } component)
            encoded = EncodeComponentType(new BoundComponent(component, type.Arguments));
        else
            throw new ObjectSaveException($"the catalog has no encoded name for the type {TypeText.Format(type)}");
        return type.Nullable ? encoded + "?" : encoded;
    }

    private static DataTreeDictionary Field(string id, DataTreeNode value)
    {
        var field = new DataTreeDictionary();
        field.Add("ID", new DataTreeValue(id));
        field.Add("Data", value);
        return field;
    }

    private static DataTreeList Floats(params double[] values)
    {
        var list = new DataTreeList();
        foreach (var value in values)
            list.Add(new DataTreeValue(value));
        return list;
    }
}
