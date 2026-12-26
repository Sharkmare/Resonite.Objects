namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>A measured proportion: its typical value and the spread one unit of cost stands for.</summary>
public sealed record Proportion(double Centre, double Spread);

/// <summary>The body proportions the structure costs use, with defaults measured on the scoring corpus.</summary>
public sealed record BodyProportions
{
    /// <summary>Thigh length over shin length, compared in log space.</summary>
    public Proportion ThighToShin { get; init; } = new(0.9, 0.3);

    /// <summary>Leg length (thigh and shin) over body height, compared in log space.</summary>
    public Proportion LegToHeight { get; init; } = new(0.45, 0.45);

    /// <summary>Lowest ankle height over leg length before an ankle costs.</summary>
    public double AnkleHeightLow { get; init; } = 0.03;

    /// <summary>Highest ankle height over leg length before an ankle costs.</summary>
    public double AnkleHeightHigh { get; init; } = 0.25;

    /// <summary>Upper arm length over forearm length, compared in log space.</summary>
    public Proportion UpperArmToForearm { get; init; } = new(1.0, 0.22);

    /// <summary>Arm length over leg length, compared in log space.</summary>
    public Proportion ArmToLeg { get; init; } = new(0.62, 0.2);

    /// <summary>Distance of the shoulder joint from the middle plane over arm length.</summary>
    public Proportion ShoulderOut { get; init; } = new(0.28, 0.08);

    /// <summary>Head joint height between where the arms meet (0) and the top of the head (1).</summary>
    public Proportion HeadFraction { get; init; } = new(0.59, 0.2);

    /// <summary>Distance of an eye from the middle plane over leg length.</summary>
    public Proportion EyeApart { get; init; } = new(0.044, 0.02);

    public static BodyProportions Default { get; } = new();

    internal void Validate()
    {
        foreach (var (name, proportion, comparedInLog) in new[]
        {
            (nameof(ThighToShin), ThighToShin, true), (nameof(LegToHeight), LegToHeight, true),
            (nameof(UpperArmToForearm), UpperArmToForearm, true), (nameof(ArmToLeg), ArmToLeg, true),
            (nameof(ShoulderOut), ShoulderOut, false), (nameof(HeadFraction), HeadFraction, false), (nameof(EyeApart), EyeApart, false),
        })
        {
            if (!double.IsFinite(proportion.Centre) || (comparedInLog && proportion.Centre <= 0))
                throw new ArgumentException(FormattableString.Invariant($"proportion {name}: centre {proportion.Centre} cannot be compared with"));
            if (!double.IsFinite(proportion.Spread) || proportion.Spread <= 0)
                throw new ArgumentException(FormattableString.Invariant($"proportion {name}: spread {proportion.Spread} is not above 0"));
        }
        foreach (var (name, bound) in new[] { (nameof(AnkleHeightLow), AnkleHeightLow), (nameof(AnkleHeightHigh), AnkleHeightHigh) })
            if (!double.IsFinite(bound))
                throw new ArgumentException(FormattableString.Invariant($"proportion {name}: {bound} is not a finite number"));
    }
}
