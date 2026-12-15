using static Resonite.Objects.Particles.ParticleValue;

namespace Resonite.Objects.Particles;

/// <summary>Ready effects setting only what differs from a new component, tuned by eye live, the only proof.</summary>
public static class ParticlePresets
{
    public const string ParticleMaterial = "Particle Material";
    public const string TrailMaterial = "Trail Material";
    public const string Sprite = "Soft Dot";

    public static IReadOnlyDictionary<string, Func<ParticleEffect>> All { get; } = new Dictionary<string, Func<ParticleEffect>>(StringComparer.Ordinal)
    {
        ["fire"] = Fire,
        ["smoke"] = Smoke,
        ["sparks"] = Sparks,
        ["magic"] = Magic,
        ["dust"] = Dust,
        ["trails"] = Trails,
    };

    /// <summary>Flames from a small base: a narrow cone, slow rise, warm colours fading to dark red.</summary>
    public static ParticleEffect Fire() => Effect("Fire", Additive,
        [
            Lifetime(0.6f, 1.2f),
            Speed(0.2f, 0.5f),
            UniformSize(0.04f, 0.09f),
            new("ColorConstantInitializer", ("Value", Color(1, 0.9f, 0.4f))),
            ColorOverLife(Color(1, 0.75f, 0.25f), Color(0.5f, 0.08f, 0, 0)),
            new(ParticleRules.PositionSimulator),
            new("SimplexTurbulentForce", ("Strength", Float(0.4f))),
        ],
        new ParticleEmitterPlacement("Flame Base", new ParticleComponent("ConeEmitter",
            ("Rate", Float(140)), ("BaseRadius", Float(0.1f)), ("Height", Float(0.6f)),
            ("RandomDirectionWeight", Float(0.15f)), ("Direction", Float3(0, 1, 0)))));

    /// <summary>Soft grey puffs that rise, slow down, grow and fade.</summary>
    public static ParticleEffect Smoke() => Effect("Smoke", AlphaBlended,
        [
            Lifetime(2.5f, 4),
            Speed(0.2f, 0.4f),
            UniformSize(0.3f, 0.45f),
            new("UniformSizeOverLifetimeStartEnd", ("StartSize", Float(0.5f)), ("EndSize", Float(1.4f))),
            ColorOverLife(Color(0.3f, 0.3f, 0.3f, 0.5f), Color(0.5f, 0.5f, 0.5f, 0)),
            new(ParticleRules.PositionSimulator),
            new("LinearForce", ("Force", Float3(0, 0.4f, 0))),
            new("VelocityDrag"),
            new("SimplexTurbulentForce", ("Strength", Float(0.4f))),
        ],
        new ParticleEmitterPlacement("Smoke Source", new ParticleComponent("ConeEmitter",
            ("Rate", Float(12)), ("BaseRadius", Float(0.15f)), ("Height", Float(0.3f)),
            ("RandomDirectionWeight", Float(0.2f)), ("Direction", Float3(0, 1, 0)))));

    /// <summary>Hot streaks thrown every way and falling, billboards stretched along their velocity.</summary>
    public static ParticleEffect Sparks() => Effect("Sparks", Additive,
        [
            Lifetime(0.5f, 1.2f),
            Speed(1.5f, 3),
            // Direction alignment lays the billboard's X along the velocity: X is the streak's length, Y its width
            new("SizeConstantInitializer", ("Value", Float3(0.08f, 0.012f, 0.012f))),
            new("ColorConstantInitializer", ("Value", Color(1, 0.85f, 0.4f))),
            ColorOverLife(Color(1, 1, 1), Color(1, 0.25f, 0, 0)),
            new(ParticleRules.PositionSimulator),
            new("GravityForce"),
            new("VelocityDrag", ("Drag", Float(0.5f))),
        ],
        new ParticleEmitterPlacement("Spark Point", new ParticleComponent("PointEmitter", ("Rate", Float(120)))),
        rendererMembers: [new("Alignment", Enum("Direction"))]);

    /// <summary>Slow drifting motes of every hue, twinkling out.</summary>
    public static ParticleEffect Magic() => Effect("Magic", Additive,
        [
            Lifetime(min: null, max: 2),
            Speed(0.05f, 0.2f),
            UniformSize(min: null, max: 0.05f),
            new("ColorHSV_RangeInitializer", ("SaturationMin", Float(0.6f)), ("ValueMin", Float(1))),
            ColorOverLife(Color(1, 1, 1), Color(1, 1, 1, 0)),
            new(ParticleRules.PositionSimulator),
            new("SimplexTurbulentForce", ("Strength", Float(0.5f))),
        ],
        new ParticleEmitterPlacement("Magic Volume", new ParticleComponent("SphereEmitter", ("Rate", Float(40)), ("Radius", Float(0.3f)))));

    /// <summary>Tiny warm motes hanging in a room-sized box, barely drifting.</summary>
    public static ParticleEffect Dust() => Effect("Dust", AlphaBlended,
        [
            Lifetime(6, 10),
            Speed(0.01f, 0.04f),
            UniformSize(0.006f, 0.015f),
            new("ColorConstantInitializer", ("Value", Color(1, 0.95f, 0.85f, 0.6f))),
            ColorOverLife(Color(1, 1, 1), Color(1, 1, 1, 0)),
            new(ParticleRules.PositionSimulator),
            new("SimplexTurbulentForce", ("Strength", Float(0.05f))),
            new("VelocityDrag", ("Drag", Float(0.5f))),
        ],
        new ParticleEmitterPlacement("Dust Volume", new ParticleComponent("BoxEmitter", ("Rate", Float(6)), ("Size", Float3(2, 1, 2)))));

    /// <summary>Glowing comets arcing under light gravity, each trailing the last part of its path.</summary>
    public static ParticleEffect Trails() => Effect("Trails", Additive,
        [
            Lifetime(1.5f, 2.5f),
            Speed(1, 2),
            UniformSize(0.03f, 0.05f),
            new("ColorConstantInitializer", ("Value", Color(0.5f, 0.8f, 1))),
            ColorOverLife(Color(1, 1, 1), Color(1, 1, 1, 0)),
            new(ParticleRules.PositionSimulator),
            new("GravityForce", ("Gravity", Float(2))),
            // the trail takes the particle's size and colour, ParticleTrailsModule's inheritance defaults
            new("ParticleTrailsModule", ("Material", PartReference(TrailMaterial)), ("MinVertexDistance", Float(0.02f))),
            // a trail's lifetime is a share of its particle's life: 0.35 keeps the path of the last 35% of it
            new("TrailLifetimeConstantInitializer", ("Value", Float(0.35f))),
        ],
        new ParticleEmitterPlacement("Comet Source", new ParticleComponent("SphereEmitter", ("Rate", Float(8)), ("Radius", Float(0.05f)))),
        extraParts: [new ParticlePart(TrailMaterial, new ParticleComponent("UnlitMaterial", ("BlendMode", Enum(Additive))))]);

    /// <summary>A soft dot texture clamped at its edges, so neighbouring texels do not bleed round the border.</summary>
    public static ParticlePart SoftDot() => new(Sprite,
        new ParticleComponent("StaticTexture2D", ("WrapModeU", Enum("Clamp")), ("WrapModeV", Enum("Clamp"))),
        SoftDotSprite.Png());

    private const string Additive = "Additive";
    private const string AlphaBlended = "Alpha";

    private static ParticleEffect Effect(string name, string blendMode, IReadOnlyList<ParticleComponent> modules, ParticleEmitterPlacement emitter,
        IReadOnlyList<ParticleMember>? rendererMembers = null, IReadOnlyList<ParticlePart>? extraParts = null)
    {
        var renderer = new ParticleComponent("BillboardParticleRenderer", [new("Material", PartReference(ParticleMaterial)), .. rendererMembers ?? []]);
        var material = new ParticlePart(ParticleMaterial, new ParticleComponent("UnlitMaterial", ("Texture", PartReference(Sprite)), ("BlendMode", Enum(blendMode))));
        return new ParticleEffect(name, [], [], renderer, modules, [emitter], [material, SoftDot(), .. extraParts ?? []]);
    }

    // a bound left null is not written, so it keeps the engine's default
    private static ParticleComponent Range(string type, float? min, float? max) =>
        new(type, new (string Member, float? Value)[] { ("MinValue", min), ("MaxValue", max) }
            .Where(bound => bound.Value is not null).Select(bound => new ParticleMember(bound.Member, Float(bound.Value!.Value))));

    private static ParticleComponent Lifetime(float? min, float? max) => Range("LifetimeRangeInitializer", min, max);

    private static ParticleComponent Speed(float? min, float? max) => Range("SpeedRangeInitializer", min, max);

    private static ParticleComponent UniformSize(float? min, float? max) => Range("UniformSizeRangeInitializer", min, max);

    private static ParticleComponent ColorOverLife(ParticleValue start, ParticleValue end) => new("ColorOverLifetimeStartEnd", ("StartColor", start), ("EndColor", end));
}
