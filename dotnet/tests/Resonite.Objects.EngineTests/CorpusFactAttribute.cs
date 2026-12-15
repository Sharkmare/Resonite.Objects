namespace Resonite.Objects.EngineTests;

/// <summary>A fact that reads the bone corpus, skipped when RESONITE_BONE_CORPUS is unset.</summary>
public sealed class CorpusFactAttribute : FactAttribute
{
    public const string Variable = "RESONITE_BONE_CORPUS";

    public CorpusFactAttribute()
    {
        if (string.IsNullOrEmpty(Directory()))
            Skip = $"no bone corpus: {Variable} is unset";
    }

    /// <summary>The folder of NAME.skeleton.json files, beside which the corpus test writes engine/NAME.engine.json.</summary>
    public static string? Directory() => Environment.GetEnvironmentVariable(Variable);
}
