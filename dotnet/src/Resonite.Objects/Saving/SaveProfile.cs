using System.Text.Json.Nodes;
using Resonite.Assets.DataTrees;

namespace Resonite.Objects.Saving;

// The header of a saved record: the engine version and its feature flags. A record without a flag is loaded
// through the engine's legacy converters (LoadControl.InitializeLoaders), so the flags of the build that will
// load the record must be written, not left out.
public sealed record SaveProfile(string VersionNumber, IReadOnlyList<KeyValuePair<string, int>> FeatureFlags)
{
    public static SaveProfile Load(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new ObjectSaveException($"{path} is not a JSON object");
        var version = root["versionNumber"]?.GetValue<string>() ?? throw new ObjectSaveException($"{path} has no versionNumber");
        if (root["featureFlags"] is not JsonObject flags)
            throw new ObjectSaveException($"{path} has no featureFlags");
        return new SaveProfile(version, flags.Select(flag => KeyValuePair.Create(flag.Key, flag.Value!.GetValue<int>())).ToList());
    }

    // The header of a record the engine saved: the surest source for the build it came from.
    public static SaveProfile FromRecord(DataTreeDictionary tree)
    {
        if (!tree.TryGet("VersionNumber", out var version) || version is not DataTreeValue { Value: string versionText })
            throw new ObjectSaveException("the record has no VersionNumber");
        if (!tree.TryGet("FeatureFlags", out var flagsNode) || flagsNode is not DataTreeDictionary flags)
            throw new ObjectSaveException("the record has no FeatureFlags");
        var pairs = flags.Children.Select(flag => KeyValuePair.Create(flag.Key, Convert.ToInt32(((DataTreeValue)flag.Value).Value))).ToList();
        return new SaveProfile(versionText, pairs);
    }
}

public sealed class ObjectSaveException(string message) : Exception(message);
