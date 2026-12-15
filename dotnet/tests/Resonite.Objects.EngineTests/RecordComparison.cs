#if ENGINE
using System.Text.RegularExpressions;
using FrooxEngine;
using Resonite.Assets.DataTrees;

namespace Resonite.Objects.EngineTests;

/// <summary>Holds what the engine built from a saved record to the record: the same slot tree with the same names, the
/// same component types in the saved order, and every reference landing on the slot, component, member or list element
/// whose id the record names. Each difference is one line of the result.</summary>
internal sealed partial class RecordComparison
{
    private readonly World _world;
    private readonly List<string> _types;
    private readonly Dictionary<string, IWorldElement> _engineElementById = new();
    private readonly List<(string Where, string Target, ISyncRef Engine)> _references = new();
    private readonly List<string> _differences = new();

    private RecordComparison(DataTreeDictionary record, World world)
    {
        _world = world;
        _types = ((DataTreeList)record["Types"]).Children.Select(type => (string)((DataTreeValue)type).Value!).ToList();
    }

    public int SlotCount { get; private set; }
    public int ComponentCount { get; private set; }
    public int ReferenceCount => _references.Count;

    public static RecordComparison Compare(DataTreeDictionary record, Slot engineRoot)
    {
        var comparison = new RecordComparison(record, engineRoot.World);
        comparison.Walk((DataTreeDictionary)record["Object"], engineRoot, "");
        comparison.CheckReferences();
        return comparison;
    }

    public IReadOnlyList<string> Differences => _differences;

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex SavedIdPattern();

    private void Walk(DataTreeDictionary saved, Slot engine, string parentPath)
    {
        string savedName = (string)((DataTreeValue)Field(saved, "Name")).Value!;
        string path = $"{parentPath}/{savedName}";
        SlotCount++;
        if (engine.Name != savedName)
            _differences.Add($"{path}: the engine named the slot {engine.Name}");
        Declare(saved, engine);
        foreach (var (name, value) in saved.Children)
            if (value is DataTreeDictionary member && member.Children.ContainsKey("ID") && name is not "Components" and not "Children")
                DeclareMember($"{path}.{name}", member, engine.GetSyncMember(name));

        var savedComponents = ((DataTreeList)Field(saved, "Components")).Children.Cast<DataTreeDictionary>().ToList();
        // RefIDs are allocated in load order, so they give the saved order whatever the component bag enumerates in
        var engineComponents = engine.Components.OrderBy(component => (ulong)component.ReferenceID).ToList();
        if (savedComponents.Count != engineComponents.Count)
            _differences.Add($"{path}: {savedComponents.Count} components saved, the engine built {engineComponents.Count}");
        for (int index = 0; index < Math.Min(savedComponents.Count, engineComponents.Count); index++)
            WalkComponent(savedComponents[index], engineComponents[index], $"{path}#{index}");

        var savedChildren = ((DataTreeList)saved["Children"]).Children.Cast<DataTreeDictionary>().ToList();
        if (savedChildren.Count != engine.ChildrenCount)
            _differences.Add($"{path}: {savedChildren.Count} children saved, the engine built {engine.ChildrenCount}");
        for (int index = 0; index < Math.Min(savedChildren.Count, engine.ChildrenCount); index++)
            Walk(savedChildren[index], engine[index], path);
    }

    private void WalkComponent(DataTreeDictionary entry, Component engine, string where)
    {
        ComponentCount++;
        string savedType = _types[Convert.ToInt32(((DataTreeValue)entry["Type"]).Value)];
        Type? decoded = _world.Types.DecodeType(savedType);
        if (decoded != engine.WorkerType)
            _differences.Add($"{where}: saved as {savedType}, the engine built {engine.WorkerType}");
        var data = (DataTreeDictionary)entry["Data"];
        Declare(data, engine);
        foreach (var (name, value) in data.Children)
        {
            if (name == "ID")
                continue;
            string memberName = name.EndsWith("-ID", StringComparison.Ordinal) ? name[..^3] : name;
            ISyncMember? engineMember = engine.GetSyncMember(memberName);
            if (engineMember is null)
            {
                _differences.Add($"{where}.{memberName}: the engine's {engine.WorkerType.Name} has no such member");
                continue;
            }
            if (value is DataTreeValue idOnly)
                _engineElementById[(string)idOnly.Value!] = engineMember;
            else
                DeclareMember($"{where}.{memberName}", (DataTreeDictionary)value, engineMember);
        }
    }

    private void Declare(DataTreeDictionary saved, IWorldElement engine) => _engineElementById[(string)((DataTreeValue)saved["ID"]).Value!] = engine;

    private void DeclareMember(string where, DataTreeDictionary saved, ISyncMember? engine)
    {
        if (engine is null)
        {
            _differences.Add($"{where}: the engine has no such member");
            return;
        }
        Declare(saved, engine);
        DataTreeNode data = saved["Data"];
        if (engine is ISyncList list && data is DataTreeList elements)
        {
            if (elements.Children.Count != list.Count)
                _differences.Add($"{where}: {elements.Children.Count} elements saved, the engine holds {list.Count}");
            for (int index = 0; index < Math.Min(elements.Children.Count, list.Count); index++)
                DeclareMember($"{where}[{index}]", (DataTreeDictionary)elements.Children[index], list.GetElement(index));
        }
        else if (engine is ISyncRef reference)
        {
            string target = data is DataTreeValue { Value: string id } && SavedIdPattern().IsMatch(id) ? id : "";
            _references.Add((where, target, reference));
        }
    }

    private void CheckReferences()
    {
        foreach (var (where, target, engine) in _references)
        {
            if (target.Length == 0)
            {
                if (engine.Target is not null)
                    _differences.Add($"{where}: saved empty, the engine points it at {engine.Target}");
                continue;
            }
            if (!_engineElementById.TryGetValue(target, out IWorldElement? expected))
                _differences.Add($"{where}: names {target}, which the record never declares");
            else if (!ReferenceEquals(engine.Target, expected))
                _differences.Add($"{where}: should point at {expected} ({expected.ReferenceID}), the engine points it at {engine.Target?.ToString() ?? "nothing"}");
        }
    }

    private static DataTreeNode Field(DataTreeDictionary owner, string member) => ((DataTreeDictionary)owner[member])["Data"];
}
#endif
