using System.Text.Json;

namespace Resonite.Objects.Hands;

/// <summary>Posed hands as an .npz archive, so the same posed vertices can be measured here and in Blender.</summary>
/// <remarks>Arrays: steps, positions, triangles, region (into the JSON regions), moving, measured, arm (into the JSON hand_sides), hand_frames.</remarks>
public sealed record PosedHands(
    double[] Steps,
    Vec3[][] Positions,
    int[] Triangles,
    int[] Region,
    IReadOnlyList<(HandSide Side, string Part)> Regions,
    int[]? Moving = null,
    int[]? Measured = null,
    int[]? Arm = null,
    IReadOnlyList<HandSide>? ArmSides = null,
    Mat4[][]? HandFrames = null)
{
    public static PosedHands FromFitter(FingerCurlFitter fitter, SkinnedMesh mesh, FingerPresetName preset, IReadOnlyList<double> steps)
    {
        int vertices = mesh.VertexCount;
        var region = Enumerable.Repeat(-1, vertices).ToArray();
        var moving = Enumerable.Repeat(-1, vertices).ToArray();
        var measured = Enumerable.Repeat(-1, vertices).ToArray();
        var arm = Enumerable.Repeat(-1, vertices).ToArray();
        var regions = new List<(HandSide, string)>();
        var sides = new List<HandSide>();
        foreach (HandRegions hand in fitter.Regions)
        {
            int sideIndex = sides.Count;
            sides.Add(hand.Rig.Side);
            foreach (int v in hand.PalmVertices)
                region[v] = regions.Count;
            regions.Add((hand.Rig.Side, "palm"));
            foreach (FingerRegion finger in hand.Fingers.Values.OrderBy(f => f.Finger))
            {
                int index = regions.Count;
                regions.Add((hand.Rig.Side, finger.Finger.ToString()));
                foreach (int v in finger.TipVertices)
                    region[v] = index;
                foreach (int v in finger.FingerVertices)
                    moving[v] = index;
                foreach (int v in finger.MeasuredVertices)
                    measured[v] = index;
            }
            foreach (int v in hand.ArmVertices)
                arm[v] = sideIndex;
        }
        var posed = steps.Select(t => fitter.PosedWithBones(preset, (_, _) => t)).ToList();
        Mat4[][] frames = [.. posed.Select(step => fitter.Regions.Select(hand => step.BoneWorld[hand.Rig.Hand]).ToArray())];
        return new PosedHands([.. steps], [.. posed.Select(step => step.Positions)], mesh.Triangles, region, regions, moving, measured, arm, sides, frames);
    }

    public void Write(string path)
    {
        int vertexCount = Region.Length;
        var flat = new float[Positions.Length * vertexCount * 3];
        for (int step = 0; step < Positions.Length; step++)
        {
            for (int v = 0; v < vertexCount; v++)
            {
                int at = (step * vertexCount + v) * 3;
                flat[at] = (float)Positions[step][v].X;
                flat[at + 1] = (float)Positions[step][v].Y;
                flat[at + 2] = (float)Positions[step][v].Z;
            }
        }
        var arrays = new Dictionary<string, NumpyArray>
        {
            ["steps"] = NumpyArray.Of(Steps, Steps.Length),
            ["positions"] = NumpyArray.Of(flat, Positions.Length, vertexCount, 3),
            ["triangles"] = NumpyArray.Of(Triangles, Triangles.Length / 3, 3),
            ["region"] = NumpyArray.Of(Region, vertexCount),
            ["regions"] = NumpyArray.Of(JsonSerializer.Serialize(Regions.Select(r => new Dictionary<string, string> { ["side"] = r.Side.ToString(), ["part"] = r.Part }))),
        };
        if (Moving is not null && Measured is not null && Arm is not null && ArmSides is not null)
        {
            arrays["moving"] = NumpyArray.Of(Moving, vertexCount);
            arrays["measured"] = NumpyArray.Of(Measured, vertexCount);
            arrays["arm"] = NumpyArray.Of(Arm, vertexCount);
            arrays["hand_sides"] = NumpyArray.Of(JsonSerializer.Serialize(ArmSides.Select(s => s.ToString())));
        }
        if (HandFrames is not null)
        {
            int hands = HandFrames.Length == 0 ? 0 : HandFrames[0].Length;
            var frames = new double[HandFrames.Length * hands * 16];
            for (int step = 0; step < HandFrames.Length; step++)
            {
                for (int hand = 0; hand < hands; hand++)
                {
                    for (int element = 0; element < 16; element++)
                        frames[(step * hands + hand) * 16 + element] = HandFrames[step][hand][element / 4, element % 4];
                }
            }
            arrays["hand_frames"] = NumpyArray.Of(frames, HandFrames.Length, hands, 4, 4);
        }
        NumpyArchive.Write(path, arrays);
    }

    public static PosedHands Read(string path)
    {
        Dictionary<string, NumpyArray> arrays = NumpyArchive.Read(path);
        NumpyArray positions = arrays["positions"];
        double[] flat = positions.AsDoubles();
        int stepCount = positions.Shape[0], vertexCount = positions.Shape[1];
        var posed = new Vec3[stepCount][];
        for (int step = 0; step < stepCount; step++)
        {
            posed[step] = new Vec3[vertexCount];
            for (int v = 0; v < vertexCount; v++)
            {
                int at = (step * vertexCount + v) * 3;
                posed[step][v] = new Vec3(flat[at], flat[at + 1], flat[at + 2]);
            }
        }
        using JsonDocument regions = JsonDocument.Parse(arrays["regions"].AsString());
        var parsed = regions.RootElement.EnumerateArray()
            .Select(r => (Enum.Parse<HandSide>(r.GetProperty("side").GetString()!), r.GetProperty("part").GetString()!))
            .ToList();
        return new PosedHands(arrays["steps"].AsDoubles(), posed, arrays["triangles"].AsInts(), arrays["region"].AsInts(), parsed);
    }

    /// <summary>Per side, finger and step, the tip triangles crossing the palm.</summary>
    public Dictionary<HandSide, Dictionary<string, int[]>> PalmCrossings(out Dictionary<HandSide, Dictionary<string, int>> tipTriangles)
    {
        var crossings = new Dictionary<HandSide, Dictionary<string, int[]>>();
        tipTriangles = [];
        foreach (HandSide side in Regions.Select(r => r.Side).Distinct())
        {
            int palmIndex = Enumerable.Range(0, Regions.Count).First(i => Regions[i] == (side, "palm"));
            int[] palm = Within(palmIndex);
            crossings[side] = [];
            tipTriangles[side] = [];
            for (int index = 0; index < Regions.Count; index++)
            {
                if (Regions[index].Side != side || index == palmIndex)
                    continue;
                int[] tip = Within(index);
                tipTriangles[side][Regions[index].Part] = tip.Length;
                crossings[side][Regions[index].Part] = [.. Positions.Select(posed =>
                    FingerContacts.PalmCrossings(new TriangleTree(posed, Triangles, palm), tip, posed, Triangles))];
            }
        }
        return crossings;
    }

    private int[] Within(int region)
    {
        var selected = new List<int>();
        for (int triangle = 0; triangle < Triangles.Length / 3; triangle++)
        {
            if (Region[Triangles[triangle * 3]] == region && Region[Triangles[triangle * 3 + 1]] == region && Region[Triangles[triangle * 3 + 2]] == region)
                selected.Add(triangle);
        }
        return [.. selected];
    }
}
