namespace Resonite.Objects.Particles;

public sealed record ParticleRuleFinding(string Rule, string Message)
{
    public override string ToString() => $"{Rule}: {Message}";
}

public sealed class ParticleEffectException(IReadOnlyList<ParticleRuleFinding> refusals)
    : Exception("the particle effect is refused:\n" + string.Join("\n", refusals))
{
    public IReadOnlyList<ParticleRuleFinding> Refusals { get; } = refusals;
}

/// <summary>What makes an effect silently draw or simulate less than it says, read from the PhotonDust assembly.</summary>
public static class ParticleRules
{
    public const string NeedsPositionSimulator = "needs-position-simulator";
    public const string NeedsRotationSimulator = "needs-rotation-simulator";
    public const string SingleInstanceTwice = "single-instance-twice";
    public const string CapacityShort = "capacity-short";
    public const string SheetOffsetOverruns = "sheet-offset-overruns";
    public const string DrawsWithoutMaterial = "draws-without-material";
    public const string EmitsNothing = "emits-nothing";
    public const string MissingPart = "missing-part";
    public const string InitializersMultiply = "initializers-multiply";

    public const string PositionSimulator = "PositionSimulatorModule";
    public const string RotationSimulator = "RotationSimulatorModule";

    // a particle no lifetime module touches lives 1 s, as the system fills uninitialized lifetimes with 1
    public const int DefaultMaxParticleCount = 1000;
    public const float DefaultRate = 10f;
    public const float DefaultLifetime = 1f;
    public const float DefaultLifetimeConstant = 5f;
    public const float DefaultLifetimeRangeMax = 5f;
    private const int PeakDecimals = 3;

    /// <summary>Modules inert without a PositionSimulatorModule, by InitDependencyModule or SimulateChunk.</summary>
    public static readonly IReadOnlySet<string> NeedPositionSimulator = new HashSet<string>(StringComparer.Ordinal)
    {
        "SpeedConstantInitializer", "SpeedRangeInitializer",
        "LinearForce", "GravityForce", "VelocityDrag", "SimplexTurbulentForce", "RadialForce", "OriginRadialForce", "Texture3D_Force", "OrientByVelocity",
    };

    /// <summary>The same for RotationSimulatorModule, angular velocity initializers, angular force and drag.</summary>
    public static readonly IReadOnlySet<string> NeedRotationSimulator = new HashSet<string>(StringComparer.Ordinal)
    {
        "AngularVelocityConstantInitializer", "AngularVelocityRangeInitializer", "AngularVelocity3DConstantInitializer", "AngularVelocity3DRangeInitializer",
        "ConstantAngularVelocityForce", "AngularVelocityDrag",
    };

    /// <summary>Modules with AllowMultipleInstances false, of which the system keeps only the first active.</summary>
    public static readonly IReadOnlySet<string> SingleInstance = new HashSet<string>(StringComparer.Ordinal)
    {
        PositionSimulator, RotationSimulator, "PivotModule", "OrientByVelocity", "OrientAtPoint",
    };

    // Renderers that draw through a material, NullParticleRenderer drawing nothing by design.
    private static readonly IReadOnlySet<string> MaterialRenderers = new HashSet<string>(StringComparer.Ordinal)
    {
        "BillboardParticleRenderer", "MeshParticleRenderer", "PointCloudParticleRenderer", "DebugQuadMeshRenderer", "ParticleTrailsModule",
    };

    // Angular velocity initializers overwrite (Fill) instead of multiplying, so two of them is a choice.
    private static bool Multiplies(string type) => type.EndsWith("Initializer", StringComparison.Ordinal) && !type.StartsWith("AngularVelocity", StringComparison.Ordinal);

    public static IReadOnlyList<ParticleRuleFinding> Refusals(ParticleEffect effect)
    {
        var refusals = new List<ParticleRuleFinding>();
        var moduleTypes = effect.Modules.Select(module => module.Type).ToList();

        foreach (var type in moduleTypes.Distinct())
        {
            if (NeedPositionSimulator.Contains(type) && !moduleTypes.Contains(PositionSimulator))
                refusals.Add(new(NeedsPositionSimulator, $"{type} does nothing without a {PositionSimulator} in the style's modules"));
            if (NeedRotationSimulator.Contains(type) && !moduleTypes.Contains(RotationSimulator))
                refusals.Add(new(NeedsRotationSimulator, $"{type} does nothing without a {RotationSimulator} in the style's modules"));
            if (SingleInstance.Contains(type) && moduleTypes.Count(other => other == type) > 1)
                refusals.Add(new(SingleInstanceTwice, $"{type} is listed {moduleTypes.Count(other => other == type)} times, and the system runs only the first"));
        }

        foreach (var drawer in effect.Modules.Prepend(effect.Renderer).Where(component => MaterialRenderers.Contains(component.Type)))
        {
            if (drawer.Member("Material") is not { Part: not null })
                refusals.Add(new(DrawsWithoutMaterial, $"{drawer.Type} has no Material and draws nothing"));
        }

        foreach (var reference in References(effect))
        {
            if (effect.Part(reference.Value.Part!) is null)
                refusals.Add(new(MissingPart, $"{reference.Owner}.{reference.Name} points at {reference.Value.Part}, which the effect has no part named"));
        }

        foreach (var sheet in effect.Modules.Where(module => module.Type == "TextureSheetAnimator"))
        {
            // a random offset up to frameCount-1 plus a cycle runs past the last tile, where the index holds
            if (sheet.Member("StartWithRandomOffset")?.Text == "true" && (sheet.Member("AnimationCycleCount")?.AsNumber() ?? 1f) != 0f)
                refusals.Add(new(SheetOffsetOverruns, "TextureSheetAnimator starts at a random frame and also cycles, so most particles run past the last tile; set AnimationCycleCount 0 or StartWithRandomOffset false"));
        }

        if (effect.Emitters.Count == 0)
            refusals.Add(new(EmitsNothing, "the effect has no emitter"));
        foreach (var placement in effect.Emitters)
        {
            float rate = placement.Emitter.Member("Rate")?.AsNumber() ?? DefaultRate;
            float burst = placement.Emitter.Member("BurstOnActivatedMax")?.AsNumber() ?? 0f;
            if (rate <= 0 && burst <= 0)
                refusals.Add(new(EmitsNothing, $"emitter {placement.SlotName} has no rate and no burst"));
        }

        if (PeakParticles(effect) is { } exactPeak)
        {
            // floats written as decimals make 140 times 1.2f a hair above 168, which is still 168 particles
            double peak = Math.Ceiling(Math.Round(exactPeak, PeakDecimals));
            int capacity = (int?)effect.SystemMember("MaxParticleCount")?.AsNumber() ?? DefaultMaxParticleCount;
            if (peak > capacity)
                refusals.Add(new(CapacityShort, $"the emitters can keep {peak} particles alive and MaxParticleCount is {capacity}; the system stops emitting at its capacity. Raise MaxParticleCount to at least {peak}"));
        }

        return refusals;
    }

    public static IReadOnlyList<ParticleRuleFinding> Warnings(ParticleEffect effect) =>
        [.. effect.Modules.GroupBy(module => module.Type).Where(group => group.Count() > 1 && Multiplies(group.Key))
            .Select(group => new ParticleRuleFinding(InitializersMultiply, $"{group.Count()} {group.Key} modules multiply their values together"))];

    /// <summary>Most particles alive at once: rate times the longest lifetime plus the largest burst.</summary>
    public static double? PeakParticles(ParticleEffect effect)
    {
        double longest = DefaultLifetime;
        foreach (var module in effect.Modules)
        {
            float? factor = module.Type switch
            {
                "LifetimeConstantInitializer" => module.Member("Value") is { } value ? value.AsNumber() : DefaultLifetimeConstant,
                "LifetimeRangeInitializer" => Max(module.Member("MinValue")?.AsNumber() ?? DefaultLifetime, module.Member("MaxValue") is { } max ? max.AsNumber() : DefaultLifetimeRangeMax),
                _ => 1f,
            };
            if (factor is null)
                return null;
            longest *= factor.Value;
        }

        double peak = 0;
        foreach (var placement in effect.Emitters)
        {
            float? rate = placement.Emitter.Member("Rate") is { } written ? written.AsNumber() : DefaultRate;
            float? burst = placement.Emitter.Member("BurstOnActivatedMax") is { } burstWritten ? burstWritten.AsNumber() : 0f;
            if (rate is null || burst is null)
                return null;
            peak += Math.Max(0, rate.Value) * longest + Math.Max(0, burst.Value);
        }
        return peak;
    }

    private static float? Max(float? first, float? second) => first is null || second is null ? null : Math.Max(first.Value, second.Value);

    internal static IEnumerable<(string Owner, string Name, ParticleValue Value)> References(ParticleEffect effect)
    {
        IEnumerable<(string, ParticleMember)> owned =
            effect.System.Select(member => ("ParticleSystem", member))
            .Concat(effect.Style.Select(member => ("ParticleStyle", member)))
            .Concat(effect.Renderer.Members.Select(member => (effect.Renderer.Type, member)))
            .Concat(effect.Modules.SelectMany(module => module.Members.Select(member => (module.Type, member))))
            .Concat(effect.Emitters.SelectMany(placement => placement.Emitter.Members.Select(member => (placement.Emitter.Type, member))))
            .Concat(effect.Parts.SelectMany(part => part.Component.Members.Select(member => (part.Name, member))));
        foreach (var (owner, member) in owned)
        {
            if (member.Value.Part is not null)
                yield return (owner, member.Name, member.Value);
        }
    }
}
