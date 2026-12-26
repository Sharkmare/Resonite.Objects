using Resonite.Assets.Values;

namespace Resonite.Objects.Hands;

/// <summary>Exact triangle tests on posed vertex positions.</summary>
public static class TriangleGeometry
{
    /// <summary>Moller's crossing test, where coplanar or touching pairs miss as in Blender's isect_tri_tri_v3.</summary>
    public static bool Intersect(Double3 a0, Double3 a1, Double3 a2, Double3 b0, Double3 b1, Double3 b2)
    {
        Double3 normalB = Double3.Cross(b1 - b0, b2 - b0);
        double offsetB = -Double3.Dot(normalB, b0);
        double da0 = Double3.Dot(normalB, a0) + offsetB, da1 = Double3.Dot(normalB, a1) + offsetB, da2 = Double3.Dot(normalB, a2) + offsetB;
        if (SameSide(da0, da1, da2))
            return false;
        Double3 normalA = Double3.Cross(a1 - a0, a2 - a0);
        double offsetA = -Double3.Dot(normalA, a0);
        double db0 = Double3.Dot(normalA, b0) + offsetA, db1 = Double3.Dot(normalA, b1) + offsetA, db2 = Double3.Dot(normalA, b2) + offsetA;
        if (SameSide(db0, db1, db2))
            return false;
        Double3 direction = Double3.Cross(normalA, normalB);
        if (direction.SqrMagnitude() <= 1e-30 * normalA.SqrMagnitude() * normalB.SqrMagnitude())
            return false;
        int axis = Math.Abs(direction.X) >= Math.Abs(direction.Y)
            ? (Math.Abs(direction.X) >= Math.Abs(direction.Z) ? 0 : 2)
            : (Math.Abs(direction.Y) >= Math.Abs(direction.Z) ? 1 : 2);
        if (!Interval(a0[axis], a1[axis], a2[axis], da0, da1, da2, out double aLow, out double aHigh))
            return false;
        if (!Interval(b0[axis], b1[axis], b2[axis], db0, db1, db2, out double bLow, out double bHigh))
            return false;
        return aLow < bHigh && bLow < aHigh;
    }

    private static bool SameSide(double d0, double d1, double d2) =>
        (d0 > 0 && d1 > 0 && d2 > 0) || (d0 < 0 && d1 < 0 && d2 < 0) || (d0 == 0 && d1 == 0 && d2 == 0);

    // Where a triangle meets the other's plane, projected on the chosen axis of the planes' common line.
    private static bool Interval(double p0, double p1, double p2, double d0, double d1, double d2, out double low, out double high)
    {
        var crossings = new List<double>(3);
        void Edge(double pa, double pb, double da, double db)
        {
            if ((da > 0 && db < 0) || (da < 0 && db > 0))
                crossings.Add(pa + (pb - pa) * da / (da - db));
        }
        if (d0 == 0) crossings.Add(p0);
        if (d1 == 0) crossings.Add(p1);
        if (d2 == 0) crossings.Add(p2);
        Edge(p0, p1, d0, d1);
        Edge(p1, p2, d1, d2);
        Edge(p2, p0, d2, d0);
        low = high = 0;
        if (crossings.Count == 0)
            return false;
        low = crossings.Min();
        high = crossings.Max();
        return true;
    }

    /// <summary>Closest point on a triangle (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    public static Double3 ClosestPoint(Double3 p, Double3 a, Double3 b, Double3 c)
    {
        Double3 ab = b - a, ac = c - a, ap = p - a;
        double d1 = Double3.Dot(ab, ap), d2 = Double3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return a;
        Double3 bp = p - b;
        double d3 = Double3.Dot(ab, bp), d4 = Double3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return b;
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return a + ab * (d1 / (d1 - d3));
        Double3 cp = p - c;
        double d5 = Double3.Dot(ab, cp), d6 = Double3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return c;
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return a + ac * (d2 / (d2 - d6));
        double va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
        double denominator = 1 / (va + vb + vc);
        return a + ab * (vb * denominator) + ac * (vc * denominator);
    }

    /// <summary>Signed solid angle at p, summing over a surface to 4 pi times the winding number (Jacobson 2013).</summary>
    public static double SolidAngle(Double3 p, Double3 a, Double3 b, Double3 c)
    {
        Double3 ra = a - p, rb = b - p, rc = c - p;
        double la = ra.Magnitude(), lb = rb.Magnitude(), lc = rc.Magnitude();
        double numerator = Double3.Dot(ra, Double3.Cross(rb, rc));
        double denominator = la * lb * lc + Double3.Dot(ra, rb) * lc + Double3.Dot(rb, rc) * la + Double3.Dot(rc, ra) * lb;
        return 2 * Math.Atan2(numerator, denominator);
    }
}

/// <summary>A bounding volume hierarchy over some triangles of one posed mesh.</summary>
public sealed class TriangleTree
{
    private const int LeafSize = 4;

    private readonly Double3[] positions;
    private readonly int[] triangles;
    private readonly int[] order;
    private readonly List<Node> nodes = [];

    private readonly record struct Node(Double3 Min, Double3 Max, int Start, int Count, int Left, int Right);

    /// <summary>selected lists triangle numbers (index / 3 into triangles).</summary>
    public TriangleTree(Double3[] positions, int[] triangles, IReadOnlyList<int> selected)
    {
        this.positions = positions;
        this.triangles = triangles;
        order = [.. selected];
        Triangles = selected;
        if (order.Length > 0)
            Build(0, order.Length);
    }

    public IReadOnlyList<int> Triangles { get; }

    public (Double3 A, Double3 B, Double3 C) Corners(int triangle) =>
        (positions[triangles[triangle * 3]], positions[triangles[triangle * 3 + 1]], positions[triangles[triangle * 3 + 2]]);

    private int Build(int start, int count)
    {
        Double3 min = new(double.MaxValue, double.MaxValue, double.MaxValue), max = -min;
        Double3 centroidMin = min, centroidMax = max;
        for (int i = start; i < start + count; i++)
        {
            (Double3 a, Double3 b, Double3 c) = Corners(order[i]);
            min = Double3.Min(Double3.Min(min, a), Double3.Min(b, c));
            max = Double3.Max(Double3.Max(max, a), Double3.Max(b, c));
            Double3 centroid = (a + b + c) * (1.0 / 3);
            centroidMin = Double3.Min(centroidMin, centroid);
            centroidMax = Double3.Max(centroidMax, centroid);
        }
        int index = nodes.Count;
        nodes.Add(new Node(min, max, start, count, -1, -1));
        if (count <= LeafSize)
            return index;
        Double3 extent = centroidMax - centroidMin;
        int axis = extent.X >= extent.Y ? (extent.X >= extent.Z ? 0 : 2) : (extent.Y >= extent.Z ? 1 : 2);
        Array.Sort(order, start, count, Comparer<int>.Create((p, q) => CentroidOn(p, axis).CompareTo(CentroidOn(q, axis))));
        int half = count / 2;
        int left = Build(start, half);
        int right = Build(start + half, count - half);
        nodes[index] = nodes[index] with { Left = left, Right = right };
        return index;
    }

    private double CentroidOn(int triangle, int axis)
    {
        (Double3 a, Double3 b, Double3 c) = Corners(triangle);
        return a[axis] + b[axis] + c[axis];
    }

    /// <summary>Every triangle whose box meets the given box.</summary>
    public void Query(Double3 min, Double3 max, List<int> found)
    {
        if (nodes.Count == 0)
            return;
        var pending = new Stack<int>([0]);
        while (pending.Count > 0)
        {
            Node node = nodes[pending.Pop()];
            if (node.Max.X < min.X || node.Max.Y < min.Y || node.Max.Z < min.Z || node.Min.X > max.X || node.Min.Y > max.Y || node.Min.Z > max.Z)
                continue;
            if (node.Left < 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                    found.Add(order[i]);
                continue;
            }
            pending.Push(node.Left);
            pending.Push(node.Right);
        }
    }

    /// <summary>The nearest triangle and its distance, or (-1, infinity) for an empty tree.</summary>
    public (int Triangle, double Distance) Nearest(Double3 p)
    {
        int best = -1;
        double bestSquared = double.PositiveInfinity;
        if (nodes.Count == 0)
            return (best, bestSquared);
        var pending = new Stack<int>([0]);
        while (pending.Count > 0)
        {
            Node node = nodes[pending.Pop()];
            if (BoxDistanceSquared(p, node.Min, node.Max) >= bestSquared)
                continue;
            if (node.Left < 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    (Double3 a, Double3 b, Double3 c) = Corners(order[i]);
                    double squared = (TriangleGeometry.ClosestPoint(p, a, b, c) - p).SqrMagnitude();
                    if (squared < bestSquared)
                    {
                        bestSquared = squared;
                        best = order[i];
                    }
                }
                continue;
            }
            Node left = nodes[node.Left], right = nodes[node.Right];
            bool leftFirst = BoxDistanceSquared(p, left.Min, left.Max) <= BoxDistanceSquared(p, right.Min, right.Max);
            pending.Push(leftFirst ? node.Right : node.Left);
            pending.Push(leftFirst ? node.Left : node.Right);
        }
        return (best, Math.Sqrt(bestSquared));
    }

    public double WindingNumber(Double3 p)
    {
        double total = 0;
        foreach (int triangle in Triangles)
        {
            (Double3 a, Double3 b, Double3 c) = Corners(triangle);
            total += TriangleGeometry.SolidAngle(p, a, b, c);
        }
        return total / (4 * Math.PI);
    }

    private static double BoxDistanceSquared(Double3 p, Double3 min, Double3 max)
    {
        double dx = Math.Max(Math.Max(min.X - p.X, 0), p.X - max.X);
        double dy = Math.Max(Math.Max(min.Y - p.Y, 0), p.Y - max.Y);
        double dz = Math.Max(Math.Max(min.Z - p.Z, 0), p.Z - max.Z);
        return dx * dx + dy * dy + dz * dz;
    }
}
