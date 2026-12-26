using Resonite.Assets.Values;
using Resonite.Objects.Hands;

namespace Resonite.Objects.Tests.Hands;

public sealed class FingerContactTests
{
    private const double Tolerance = 1e-9;

    // Middle finger folded flat under the palm: top at y = -7 mm, palm underside at -12.5 mm, nearest.
    private static readonly NeutralHandOptions UnderPalm = new() { ProximalLength = 0.015, FingerHalfWidth = 0.008 };
    private const double UnderPalmDepth = NeutralHand.PalmHalfThickness - (0.015 - 0.008);

    [Fact]
    public void A_finger_folded_under_the_palm_sinks_to_the_analytic_depth()
    {
        var hand = new NeutralHand(UnderPalm);
        HandRig rig = hand.Rig(HandSide.Right);
        var regions = new HandRegions(hand.Skeleton, hand.Mesh, rig);
        Double3[] posed = hand.Mesh.Pose(hand.Skeleton.WorldMatrices(FoldMiddleUnderPalm(rig)));

        Dictionary<Finger, FingerContact> contacts = FingerContacts.Measure(regions, posed, hand.Mesh.Triangles);

        FingerContact middle = contacts[Finger.Middle];
        Assert.Equal(UnderPalmDepth, middle.Depth, 9);
        // The distal box's end caps and side faces pass through the palm's underside, its top and bottom not.
        Assert.Equal(12, middle.TipTriangles);
        Assert.Equal(8, middle.PalmCrossings);
        // Its top face: four intermediate and four distal vertices.
        Assert.Equal(8, middle.InsideVertices);
        foreach (Finger other in new[] { Finger.Thumb, Finger.Index, Finger.Ring, Finger.Pinky })
        {
            Assert.Equal(0, contacts[other].Depth, 12);
            Assert.Equal(0, contacts[other].PalmCrossings);
        }
    }

    [Fact]
    public void The_flat_hand_touches_nothing()
    {
        var hand = new NeutralHand(new NeutralHandOptions { Sides = [HandSide.Left, HandSide.Right] });
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, hand.Rigs);

        Dictionary<HandSide, Dictionary<Finger, FingerContact>> contacts = fitter.Measure(fitter.Posed(FingerPresetName.Fist, (_, _) => 1.0));

        foreach (FingerContact contact in contacts.Values.SelectMany(side => side.Values))
        {
            Assert.Equal(0, contact.Depth, 12);
            Assert.Equal(0, contact.PalmCrossings);
            Assert.Equal(12, contact.TipTriangles);
        }
    }

    [Fact]
    public void Regions_split_the_hand_by_dominant_bone()
    {
        var hand = new NeutralHand();
        HandRig rig = hand.Rig(HandSide.Right);
        var regions = new HandRegions(hand.Skeleton, hand.Mesh, rig);

        Assert.Equal(8, regions.PalmVertices.Length);
        Assert.Equal(12, regions.PalmTriangles.Length);
        // Upper arm, forearm, palm, and four three-segment fingers plus a three-segment thumb.
        Assert.Equal(8 * (3 + 5 * 3), regions.ArmVertices.Length);
        FingerRegion index = regions.Fingers[Finger.Index];
        Assert.Equal(rig.Fingers[Finger.Index].Distal, index.TipBone);
        Assert.Equal(8, index.TipVertices.Length);
        Assert.Equal(8 * 3, index.FingerVertices.Length);
        Assert.Equal(8 * 2, index.MeasuredVertices.Length);
    }

    [Fact]
    public void Crossing_triangles_intersect()
    {
        Double3 a0 = new(-1, 0, -1), a1 = new(1, 0, -1), a2 = new(0, 0, 1);
        Assert.True(TriangleGeometry.Intersect(a0, a1, a2, new(0, -1, 0), new(0, 1, 0), new(0.2, 1, 0.5)));
        Assert.False(TriangleGeometry.Intersect(a0, a1, a2, new(0, 0.1, 0), new(0, 1, 0), new(0.2, 1, 0.5)));
        Assert.False(TriangleGeometry.Intersect(a0, a1, a2, new(5, -1, 0), new(5, 1, 0), new(5.2, 1, 0.5)));
    }

    [Fact]
    public void Coplanar_triangles_do_not_cross()
    {
        Double3 a0 = new(-1, 0, -1), a1 = new(1, 0, -1), a2 = new(0, 0, 1);
        Assert.False(TriangleGeometry.Intersect(a0, a1, a2, new(-0.5, 0, 0), new(0.5, 0, 0), new(0, 0, -2)));
    }

    [Fact]
    public void The_closest_point_projects_into_the_face_or_clamps_to_its_edge()
    {
        Double3 a = new(0, 0, 0), b = new(1, 0, 0), c = new(0, 1, 0);
        Assert.Equal(new Double3(0.25, 0.25, 0), TriangleGeometry.ClosestPoint(new(0.25, 0.25, 3), a, b, c));
        Assert.Equal(new Double3(0.5, 0, 0), TriangleGeometry.ClosestPoint(new(0.5, -2, 0), a, b, c));
        Assert.Equal(b, TriangleGeometry.ClosestPoint(new(4, -1, 0), a, b, c));
    }

    [Fact]
    public void Winding_number_is_one_inside_a_closed_box_and_zero_outside()
    {
        var hand = new NeutralHand();
        var tree = new TriangleTree(hand.Mesh.RestPositions, hand.Mesh.Triangles, [.. Enumerable.Range(0, hand.Mesh.Triangles.Length / 3)]);
        Double3 insidePalm = new(0.2, 0, NeutralHand.PalmLength / 2);
        Assert.Equal(1, tree.WindingNumber(insidePalm), 9);
        Assert.Equal(0, tree.WindingNumber(insidePalm + new Double3(0, 0.05, 0)), 9);
        (_, double distance) = tree.Nearest(insidePalm + new Double3(0, 0.05, 0));
        Assert.Equal(0.05 - NeutralHand.PalmHalfThickness, distance, 9);
    }

    [Fact]
    public void Skinning_a_rigid_box_moves_it_with_its_bone()
    {
        var hand = new NeutralHand();
        HandRig rig = hand.Rig(HandSide.Right);
        int proximal = rig.Fingers[Finger.Middle].Proximal!.Value;
        var pose = new Dictionary<int, DoubleQ> { [proximal] = DoubleQ.AxisAngleRadians(Double3.Right, Math.PI / 2) };
        Double3[] posed = hand.Mesh.Pose(hand.Skeleton.WorldMatrices(pose));
        Double4x4 bone = hand.Skeleton.WorldMatrices(pose)[proximal];
        Double3 knuckle = bone.Translation();

        for (int vertex = 0; vertex < posed.Length; vertex++)
        {
            if (hand.Mesh.DominantBone[vertex] != proximal)
                continue;
            Double3 rest = hand.Mesh.RestPositions[vertex] - knuckle;
            Double3 expected = knuckle + new Double3(rest.X, -rest.Z, rest.Y);
            Assert.True((posed[vertex] - expected).Magnitude() < Tolerance, $"vertex {vertex}: {posed[vertex]} against {expected}");
        }
    }

    internal static Dictionary<int, DoubleQ> FoldMiddleUnderPalm(HandRig rig)
    {
        FingerChain middle = rig.Fingers[Finger.Middle];
        DoubleQ quarterDown = DoubleQ.AxisAngleRadians(Double3.Right, Math.PI / 2);
        return new Dictionary<int, DoubleQ>
        {
            [middle.Proximal!.Value] = quarterDown,
            [middle.Intermediate!.Value] = quarterDown,
        };
    }
}
