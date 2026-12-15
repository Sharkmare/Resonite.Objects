namespace Resonite.Objects.Hands;

/// <summary>One finger in one pose: its tip triangles crossing the palm, and its deepest vertex inside the hand and arm skin (winding number at least one half), with the finger owning the nearest skin or null for the palm.</summary>
public sealed record FingerContact(Finger Finger, int TipTriangles, int PalmCrossings, double Depth, Finger? DepthInto, int InsideVertices);

public static class FingerContacts
{
    public const double InsideWinding = 0.5;

    public static Dictionary<Finger, FingerContact> Measure(HandRegions regions, Vec3[] posed, int[] triangles)
    {
        var palm = new TriangleTree(posed, triangles, regions.PalmTriangles);
        var contacts = new Dictionary<Finger, FingerContact>();
        foreach ((Finger finger, FingerRegion region) in regions.Fingers)
        {
            int crossings = PalmCrossings(palm, region.TipTriangles, posed, triangles);
            (double depth, Finger? into, int inside) = Depth(region, posed, triangles, regions.TriangleOwner);
            contacts[finger] = new FingerContact(finger, region.TipTriangles.Length, crossings, depth, into, inside);
        }
        return contacts;
    }

    public static int PalmCrossings(TriangleTree palm, IReadOnlyList<int> tipTriangles, Vec3[] posed, int[] triangles)
    {
        int crossing = 0;
        var candidates = new List<int>();
        foreach (int tip in tipTriangles)
        {
            Vec3 a = posed[triangles[tip * 3]], b = posed[triangles[tip * 3 + 1]], c = posed[triangles[tip * 3 + 2]];
            candidates.Clear();
            palm.Query(Vec3.Min(Vec3.Min(a, b), c), Vec3.Max(Vec3.Max(a, b), c), candidates);
            foreach (int other in candidates)
            {
                (Vec3 p, Vec3 q, Vec3 r) = palm.Corners(other);
                if (TriangleGeometry.Intersect(a, b, c, p, q, r))
                {
                    crossing++;
                    break;
                }
            }
        }
        return crossing;
    }

    private static (double Depth, Finger? Into, int Inside) Depth(FingerRegion region, Vec3[] posed, int[] triangles, Finger?[] owner)
    {
        var surface = new TriangleTree(posed, triangles, region.Surface);
        var depth = new double[region.MeasuredVertices.Length];
        var nearest = new int[region.MeasuredVertices.Length];
        Parallel.For(0, region.MeasuredVertices.Length, i =>
        {
            Vec3 point = posed[region.MeasuredVertices[i]];
            nearest[i] = -1;
            if (Math.Abs(surface.WindingNumber(point)) < InsideWinding)
                return;
            (nearest[i], depth[i]) = surface.Nearest(point);
        });
        int deepest = -1, inside = 0;
        for (int i = 0; i < depth.Length; i++)
        {
            if (nearest[i] < 0)
                continue;
            inside++;
            if (deepest < 0 || depth[i] > depth[deepest])
                deepest = i;
        }
        return deepest < 0 ? (0, null, 0) : (depth[deepest], owner[nearest[deepest]], inside);
    }
}
