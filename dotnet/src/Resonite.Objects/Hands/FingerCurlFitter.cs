using Resonite.Assets.Values;
using System.Diagnostics;

namespace Resonite.Objects.Hands;

public sealed record FingerCurlOptions
{
    /// <summary>Lerps toward the flat hand from the full preset at 0, with 1 among them as the baseline.</summary>
    public IReadOnlyList<double> Steps { get; init; } = [0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1];
    public FingerPresetName Preset { get; init; } = FingerPresetName.Fist;
    /// <summary>How far past its flat-hand depth a finger may sink before it clips, in mesh units.</summary>
    public double DepthTolerance { get; init; } = 0.001;
    /// <summary>Fraction of a finger's tip triangles that may cross the palm beyond its flat-hand count.</summary>
    public double CrossingTolerance { get; init; }
    /// <summary>How far one tuning round opens a finger that still clips with every finger at its limit.</summary>
    public double TuneStep { get; init; } = 0.025;
    public int MaxTuneRounds { get; init; } = 40;
}

public sealed record FingerStep(double Lerp, FingerContact Contact);

public sealed record FingerFit(
    HandSide Side,
    Finger Finger,
    IReadOnlyList<FingerStep> Sweep,
    FingerContact Flat,
    double ClearFrom,
    FingerContact AtLimit);

public sealed record FingerCurlFit(
    IReadOnlyList<FingerFit> Fingers,
    // One lerp per finger for both hands, the curl kept being `1 - lerp`.
    IReadOnlyDictionary<Finger, double> Limits,
    // The largest single-lerp ClearFrom: the one lerp that would serve every finger.
    double SingleLerp,
    int TuneRounds,
    bool Clean,
    // Non-thumb fingers crossing the palm even when flat, where the regions break the measure's premise.
    IReadOnlyList<string> ControlFailures,
    // The local rotation each driven bone takes at the limits, by bone name, in the engine's space.
    IReadOnlyDictionary<string, DoubleQ> LimitPose,
    TimeSpan Elapsed);

/// <summary>Fits each finger's curl to an avatar's skin so the hand closes without clipping.</summary>
public sealed class FingerCurlFitter
{
    private readonly Skeleton skeleton;
    private readonly SkinnedMesh mesh;
    private readonly List<(HandRig Rig, HandPoserModel Poser, HandRegions Regions)> hands;

    public FingerCurlFitter(Skeleton skeleton, SkinnedMesh mesh, IEnumerable<HandRig> rigs)
    {
        this.skeleton = skeleton;
        this.mesh = mesh;
        hands = [.. rigs.Select(rig => (rig, new HandPoserModel(skeleton, rig), new HandRegions(skeleton, mesh, rig)))];
        if (hands.Select(h => h.Rig.Side).Distinct().Count() != hands.Count)
            throw new ArgumentException("Each side may have one hand.");
    }

    public IReadOnlyList<HandRegions> Regions => [.. hands.Select(h => h.Regions)];

    /// <summary>The skinned mesh with every finger at its lerp from the preset toward the flat hand.</summary>
    public Double3[] Posed(FingerPresetName preset, Func<HandSide, Finger, double> lerp) => PosedWithBones(preset, lerp).Positions;

    public (Double3[] Positions, Double4x4[] BoneWorld) PosedWithBones(FingerPresetName preset, Func<HandSide, Finger, double> lerp)
    {
        Double4x4[] world = skeleton.WorldMatrices(LocalPose(preset, lerp));
        return (mesh.Pose(world), world);
    }

    public Dictionary<int, DoubleQ> LocalPose(FingerPresetName preset, Func<HandSide, Finger, double> lerp)
    {
        var local = new Dictionary<int, DoubleQ>();
        foreach ((HandRig rig, HandPoserModel poser, _) in hands)
        {
            FingerPose pose = FingerPose.Lerp(FingerPosePresets.Get(preset, rig.Side), FingerPosePresets.FlatHand(rig.Side), finger => lerp(rig.Side, finger));
            foreach ((int bone, DoubleQ rotation) in poser.Drive(pose))
                local[bone] = rotation;
        }
        return local;
    }

    public Dictionary<HandSide, Dictionary<Finger, FingerContact>> Measure(Double3[] posed) =>
        hands.ToDictionary(h => h.Rig.Side, h => FingerContacts.Measure(h.Regions, posed, mesh.Triangles));

    public FingerCurlFit Fit(FingerCurlOptions options)
    {
        if (!options.Steps.Contains(1.0))
            throw new ArgumentException("The steps must include 1, the flat hand every finger is measured against.");
        static void RequireFinite(double value, string option)
        {
            if (!double.IsFinite(value))
                throw new ArgumentException(FormattableString.Invariant($"{option} {value} is not a finite number"));
        }
        foreach (double step in options.Steps)
            RequireFinite(step, "the step");
        RequireFinite(options.DepthTolerance, "the depth tolerance");
        RequireFinite(options.CrossingTolerance, "the crossing tolerance");
        RequireFinite(options.TuneStep, "the tune step");
        if (options.TuneStep <= 0)
            throw new ArgumentException(FormattableString.Invariant($"the tune step {options.TuneStep} is not above 0"));
        var clock = Stopwatch.StartNew();
        double[] steps = [.. options.Steps.Distinct().Order()];
        var sweep = steps.ToDictionary(t => t, t => Measure(Posed(options.Preset, (_, _) => t)));
        Dictionary<HandSide, Dictionary<Finger, FingerContact>> flat = sweep[1.0];

        var controlFailures = new List<string>();
        foreach ((HandSide side, Dictionary<Finger, FingerContact> contacts) in flat)
        {
            foreach (FingerContact contact in contacts.Values)
            {
                if (contact.Finger != Finger.Thumb && contact.PalmCrossings > 0)
                    controlFailures.Add($"{side} {contact.Finger}: {contact.PalmCrossings} of {contact.TipTriangles} tip triangles cross the palm in the flat hand");
            }
        }

        bool Clear(HandSide side, FingerContact contact) => IsClear(contact, flat[side][contact.Finger], options);

        var clearFrom = new Dictionary<(HandSide, Finger), double>();
        foreach ((HandSide side, Dictionary<Finger, FingerContact> contacts) in flat)
        {
            foreach (Finger finger in contacts.Keys)
            {
                clearFrom[(side, finger)] = steps.First(t => steps.Where(later => later >= t).All(later => Clear(side, sweep[later][side][finger])));
            }
        }

        var limits = clearFrom.GroupBy(entry => entry.Key.Item2).ToDictionary(group => group.Key, group => group.Max(entry => entry.Value));
        // A finger the rig lacks has no bone to drive, so its lerp is never read.
        double LimitOf(Finger finger) => limits.GetValueOrDefault(finger);
        Dictionary<HandSide, Dictionary<Finger, FingerContact>> atLimit = Measure(Posed(options.Preset, (_, finger) => LimitOf(finger)));
        int rounds = 0;
        while (rounds < options.MaxTuneRounds)
        {
            Finger[] clipping = [.. atLimit.SelectMany(hand => hand.Value.Values.Where(contact => !Clear(hand.Key, contact)).Select(contact => contact.Finger)).Distinct()];
            if (clipping.Length == 0)
                break;
            rounds++;
            foreach (Finger finger in clipping)
                limits[finger] = Math.Min(1.0, limits[finger] + options.TuneStep);
            atLimit = Measure(Posed(options.Preset, (_, finger) => LimitOf(finger)));
        }
        bool clean = atLimit.All(hand => hand.Value.Values.All(contact => Clear(hand.Key, contact)));

        var fits = new List<FingerFit>();
        foreach ((HandSide side, Dictionary<Finger, FingerContact> contacts) in flat)
        {
            foreach (Finger finger in contacts.Keys.Order())
            {
                fits.Add(new FingerFit(side, finger, [.. steps.Select(t => new FingerStep(t, sweep[t][side][finger]))],
                    contacts[finger], clearFrom[(side, finger)], atLimit[side][finger]));
            }
        }
        var limitPose = LocalPose(options.Preset, (_, finger) => LimitOf(finger))
            .ToDictionary(entry => skeleton.Bones[entry.Key].Name, entry => entry.Value);
        return new FingerCurlFit(fits, limits, clearFrom.Values.DefaultIfEmpty(1.0).Max(), rounds, clean, controlFailures, limitPose, clock.Elapsed);
    }

    public static bool IsClear(FingerContact contact, FingerContact flat, FingerCurlOptions options) =>
        contact.PalmCrossings - flat.PalmCrossings <= options.CrossingTolerance * Math.Max(contact.TipTriangles, 1)
        && contact.Depth <= flat.Depth + options.DepthTolerance;
}
