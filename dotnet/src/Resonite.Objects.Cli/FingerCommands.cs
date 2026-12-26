using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Objects.Hands;
using static Resonite.Objects.Cli.Program;

namespace Resonite.Objects.Cli;

internal static class FingerCommands
{
    public const string Usage = """
          resonite-objects finger-curls AVATAR.glb --rig RIG.json [--mesh INDEX] [--blendshape NAME=WEIGHT ...]
                                [--steps T,T,...] [--preset Fist|Point|Idle] [--depth-tolerance M]
                                [--crossing-tolerance F] [--tune-step S] [--out REPORT.json] [--posed OUT.npz]
          resonite-objects finger-crossings POSED.npz [--out CROSSINGS.json]
        """;

    public const string Help = """
        finger-curls  poses the avatar's hands as the engine's HandPoser does, the preset curl through FingerPoseLerp
               toward the flat hand, skins the mesh, and measures every finger: tip triangles crossing the palm and how
               deep it sinks into the hand's skin. Reports each finger's clear lerp, the per-finger limits tuned with every
               finger at its limit, and the bone rotations at those limits. RIG.json names the hand and finger bones.
               Blend shapes start at the file's default weights; --blendshape sets one by name (repeatable), for the
               weights the avatar shows in world.
               --posed writes the swept poses as .npz, for a cross-check in Blender. Exit 0: every finger clear at
               its limit; 1: a finger still clips, or a finger crosses the palm in the flat hand; 2: misuse.
        finger-crossings  counts, per finger and step, the tip triangles crossing the palm in a posed-hands .npz, and
               writes them as JSON per side, finger and step. Exit 0: counted; 2: misuse.
        """;

    public static int RunFingerCurls(string[] arguments, TextWriter output)
    {
        string? avatar = null, rigPath = null, outPath = null, posedPath = null;
        int? mesh = null;
        var blendShapes = new Dictionary<string, double>(StringComparer.Ordinal);
        var options = new FingerCurlOptions();
        for (int index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--rig": rigPath = Value(arguments, ref index); break;
                case "--out": outPath = Value(arguments, ref index); break;
                case "--posed": posedPath = Value(arguments, ref index); break;
                case "--blendshape":
                    string setting = Value(arguments, ref index);
                    int equals = setting.LastIndexOf('=');
                    if (equals <= 0)
                        throw new UsageException("--blendshape takes NAME=WEIGHT");
                    blendShapes[setting[..equals]] = Number(setting[(equals + 1)..]);
                    break;
                case "--mesh": mesh = int.TryParse(Value(arguments, ref index), out int chosen) ? chosen : throw new UsageException("--mesh takes a mesh index"); break;
                case "--steps": options = options with { Steps = [.. Value(arguments, ref index).Split(',').Select(Number)] }; break;
                case "--preset": options = options with { Preset = Enum.TryParse(Value(arguments, ref index), out FingerPresetName preset) ? preset : throw new UsageException("--preset is Fist, Point or Idle") }; break;
                case "--depth-tolerance": options = options with { DepthTolerance = Number(Value(arguments, ref index)) }; break;
                case "--crossing-tolerance": options = options with { CrossingTolerance = Number(Value(arguments, ref index)) }; break;
                case "--tune-step": options = options with { TuneStep = Number(Value(arguments, ref index)) }; break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    avatar = avatar is null ? arguments[index] : throw new UsageException("finger-curls takes one file");
                    break;
            }
        }
        if (avatar is null || rigPath is null)
            throw new UsageException("finger-curls needs a glTF file and --rig");

        SkinnedAvatar loaded;
        FingerCurlFitter fitter;
        try
        {
            loaded = GltfSkinnedAvatar.Load(avatar, mesh, blendShapes);
            fitter = new FingerCurlFitter(loaded.Skeleton, loaded.Mesh, HandRig.FromJson(File.ReadAllText(rigPath), loaded.Skeleton));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or KeyNotFoundException or JsonException)
        {
            throw new UsageException(exception.Message);
        }
        FingerCurlFit fit = fitter.Fit(options);
        if (posedPath is not null)
            PosedHands.FromFitter(fitter, loaded.Mesh, options.Preset, options.Steps).Write(posedPath);

        JsonObject report = Report(fit, loaded, options);
        string text = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        if (outPath is null)
            output.WriteLine(text);
        else
            File.WriteAllText(outPath, text + "\n");
        foreach (FingerFit finger in fit.Fingers)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{finger.Side} {finger.Finger}: clear from {finger.ClearFrom:0.###}, limit {fit.Limits[finger.Finger]:0.###}, depth at limit {finger.AtLimit.Depth * 1000:0.##} mm, palm crossings {finger.AtLimit.PalmCrossings}/{finger.AtLimit.TipTriangles}"));
        }
        foreach (string failure in fit.ControlFailures)
            output.WriteLine($"control: {failure}");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"single lerp {fit.SingleLerp:0.###}; {fit.TuneRounds} tuning rounds; {(fit.Clean ? "clean" : "still clipping")}; {fit.Elapsed.TotalSeconds:0.0} s"));
        return fit.Clean && fit.ControlFailures.Count == 0 ? Saved : FoundErrors;
    }

    public static int RunFingerCrossings(string[] arguments, TextWriter output)
    {
        string? posedPath = null, outPath = null;
        for (int index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    posedPath = posedPath is null ? arguments[index] : throw new UsageException("finger-crossings takes one file");
                    break;
            }
        }
        if (posedPath is null)
            throw new UsageException("finger-crossings needs a posed-hands .npz");
        PosedHands posed = PosedHands.Read(posedPath);
        var crossings = posed.PalmCrossings(out Dictionary<HandSide, Dictionary<string, int>> tipTriangles);
        var sides = new JsonObject();
        foreach ((HandSide side, Dictionary<string, int[]> fingers) in crossings)
        {
            var perFinger = new JsonObject();
            foreach ((string finger, int[] counts) in fingers)
            {
                perFinger[finger] = new JsonObject
                {
                    ["tip_faces"] = tipTriangles[side][finger],
                    ["steps"] = new JsonArray([.. counts.Select((count, step) => (JsonNode)new JsonObject
                    {
                        ["t"] = posed.Steps[step],
                        ["crossing"] = count,
                        ["fraction"] = count / (double)Math.Max(tipTriangles[side][finger], 1),
                    })]),
                };
            }
            sides[side.ToString()] = new JsonObject { ["fingers"] = perFinger };
        }
        var document = new JsonObject { ["steps"] = new JsonArray([.. posed.Steps.Select(t => (JsonNode)t)]), ["sides"] = sides };
        string text = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        if (outPath is null)
            output.WriteLine(text);
        else
            File.WriteAllText(outPath, text + "\n");
        return Saved;
    }

    private static JsonObject Report(FingerCurlFit fit, SkinnedAvatar avatar, FingerCurlOptions options)
    {
        static JsonObject Contact(FingerContact contact) => new()
        {
            ["palm_crossings"] = contact.PalmCrossings,
            ["tip_triangles"] = contact.TipTriangles,
            ["depth"] = contact.Depth,
            ["depth_into"] = contact.DepthInto?.ToString() ?? (contact.Depth > 0 ? "palm" : null),
            ["inside_vertices"] = contact.InsideVertices,
        };
        var fingers = new JsonArray();
        foreach (FingerFit finger in fit.Fingers)
        {
            fingers.Add(new JsonObject
            {
                ["side"] = finger.Side.ToString(),
                ["finger"] = finger.Finger.ToString(),
                ["clear_from"] = finger.ClearFrom,
                ["flat"] = Contact(finger.Flat),
                ["at_limit"] = Contact(finger.AtLimit),
                ["sweep"] = new JsonArray([.. finger.Sweep.Select(step => (JsonNode)new JsonObject { ["lerp"] = step.Lerp, ["contact"] = Contact(step.Contact) })]),
            });
        }
        return new JsonObject
        {
            ["mesh"] = avatar.MeshName,
            ["vertices"] = avatar.Mesh.VertexCount,
            ["triangles"] = avatar.Mesh.TriangleCount,
            ["blendshapes"] = new JsonObject([.. avatar.BlendShapeWeights.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => KeyValuePair.Create(w.Key, (JsonNode?)w.Value))]),
            ["preset"] = options.Preset.ToString(),
            ["depth_tolerance"] = options.DepthTolerance,
            ["crossing_tolerance"] = options.CrossingTolerance,
            ["limits"] = new JsonObject([.. fit.Limits.OrderBy(l => l.Key).Select(l => KeyValuePair.Create(l.Key.ToString(), (JsonNode?)l.Value))]),
            ["single_lerp"] = fit.SingleLerp,
            ["tune_rounds"] = fit.TuneRounds,
            ["clean"] = fit.Clean,
            ["control_failures"] = new JsonArray([.. fit.ControlFailures.Select(f => (JsonNode)f)]),
            ["limit_pose"] = new JsonObject([.. fit.LimitPose.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)new JsonArray(p.Value.X, p.Value.Y, p.Value.Z, p.Value.W)))]),
            ["fingers"] = fingers,
            ["warnings"] = new JsonArray([.. avatar.Warnings.Select(w => (JsonNode)w)]),
            ["seconds"] = fit.Elapsed.TotalSeconds,
        };
    }

    private static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : throw new UsageException($"{text} is not a finite number");
}
