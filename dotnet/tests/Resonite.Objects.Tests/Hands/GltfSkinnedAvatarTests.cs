using Resonite.Assets.Values;
using System.Text.Json.Nodes;
using Resonite.Objects.Cli;
using Resonite.Objects.Hands;

namespace Resonite.Objects.Tests.Hands;

public sealed class GltfSkinnedAvatarTests
{
    private const double Micrometre = 1e-6;
    private static readonly NeutralHandOptions ShortFingers = new() { ProximalLength = 0.015, FingerHalfWidth = 0.008, TwistRest = true };

    [Fact]
    public void A_written_hand_imports_as_the_same_skeleton_and_skin()
    {
        var hand = new NeutralHand(ShortFingers);
        string path = NeutralHandGltf.Write(hand);
        try
        {
            SkinnedAvatar avatar = GltfSkinnedAvatar.Load(path);

            foreach (SkeletonBone bone in hand.Skeleton.Bones)
            {
                SkeletonBone imported = avatar.Skeleton.Bones[avatar.Skeleton.IndexOf(bone.Name)];
                Assert.True((imported.Position - bone.Position).Magnitude() < Micrometre, $"{bone.Name} at {imported.Position}, written {bone.Position}");
                Assert.True(DoubleQ.AngleBetween(imported.Rotation, bone.Rotation) < 1e-4, $"{bone.Name} turned {imported.Rotation}, written {bone.Rotation}");
            }
            Assert.Equal(hand.Mesh.VertexCount, avatar.Mesh.VertexCount);
            Assert.Equal(hand.Mesh.Triangles.Length, avatar.Mesh.Triangles.Length);
            Assert.Empty(avatar.BlendShapeWeights);
            // The import may reorder vertices, so each written vertex must land on some imported vertex.
            foreach (Double3 written in hand.Mesh.RestPositions)
                Assert.Contains(avatar.Mesh.RestPositions, imported => (imported - written).Magnitude() < Micrometre);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Blend_shapes_apply_at_the_file_s_default_weight_unless_named()
    {
        var hand = new NeutralHand(ShortFingers);
        HandRig rig = hand.Rig(HandSide.Right);
        // Lowers the palm's skin 1 cm, the whole of every palm vertex.
        Double3[] lower = [.. Enumerable.Range(0, hand.Mesh.VertexCount)
            .Select(vertex => hand.Mesh.DominantBone[vertex] == rig.Hand ? new Double3(0, -0.01, 0) : Double3.Zero)];
        Double3[] none = new Double3[hand.Mesh.VertexCount];
        string path = NeutralHandGltf.Write(hand, [new("Lower Palm", lower), new("Unused", none)], [0.5, 0]);
        try
        {
            double PalmTop(SkinnedAvatar avatar) => Enumerable.Range(0, avatar.Mesh.VertexCount)
                .Where(vertex => avatar.Skeleton.Bones[avatar.Mesh.DominantBone[vertex]].Name == hand.Skeleton.Bones[rig.Hand].Name)
                .Max(vertex => avatar.Mesh.RestPositions[vertex].Y);

            SkinnedAvatar byDefault = GltfSkinnedAvatar.Load(path);
            Assert.Equal(NeutralHand.PalmHalfThickness - 0.005, PalmTop(byDefault), 6);
            Assert.Equal(new Dictionary<string, double> { ["Lower Palm"] = 0.5 }, byDefault.BlendShapeWeights);

            SkinnedAvatar named = GltfSkinnedAvatar.Load(path, null, new Dictionary<string, double> { ["Lower Palm"] = 1 });
            Assert.Equal(NeutralHand.PalmHalfThickness - 0.01, PalmTop(named), 6);

            SkinnedAvatar off = GltfSkinnedAvatar.Load(path, null, new Dictionary<string, double> { ["Lower Palm"] = 0 });
            Assert.Equal(NeutralHand.PalmHalfThickness, PalmTop(off), 6);
            Assert.Empty(off.BlendShapeWeights);

            Assert.Throws<ArgumentException>(() => GltfSkinnedAvatar.Load(path, null, new Dictionary<string, double> { ["Missing"] = 1 }));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_command_fits_a_written_hand_as_the_library_does()
    {
        var hand = new NeutralHand(ShortFingers with { Sides = [HandSide.Left, HandSide.Right] });
        FingerCurlFit expected = new FingerCurlFitter(hand.Skeleton, hand.Mesh, hand.Rigs).Fit(new FingerCurlOptions());
        string glb = NeutralHandGltf.Write(hand);
        string rig = Path.ChangeExtension(glb, ".rig.json");
        string report = Path.ChangeExtension(glb, ".report.json");
        string posed = Path.ChangeExtension(glb, ".npz");
        try
        {
            File.WriteAllText(rig, RigJson(hand));
            using var output = new StringWriter();
            using var errors = new StringWriter();

            int exit = Program.Run(["finger-curls", glb, "--rig", rig, "--out", report, "--posed", posed, "--blendshape", "Nothing=1"], output, errors);
            Assert.Equal(Program.Misuse, exit);

            exit = Program.Run(["finger-curls", glb, "--rig", rig, "--out", report, "--posed", posed], output, errors);
            Assert.Equal(expected.Clean && expected.ControlFailures.Count == 0 ? Program.Saved : Program.FoundErrors, exit);
            JsonNode written = JsonNode.Parse(File.ReadAllText(report))!;
            foreach ((Finger finger, double limit) in expected.Limits)
                Assert.Equal(limit, (double)written["limits"]![finger.ToString()]!, 9);
            Assert.True((double)written["limits"]!["Middle"]! > 0);
            Assert.Equal(new FingerCurlOptions().Steps.Count, PosedHands.Read(posed).Steps.Length);

            Assert.Equal(Program.Misuse, Program.Run(["finger-curls", glb], output, errors));
        }
        finally
        {
            foreach (string file in new[] { glb, rig, report, posed })
                File.Delete(file);
        }
    }

    private static string RigJson(NeutralHand hand)
    {
        string Name(int bone) => hand.Skeleton.Bones[bone].Name;
        var hands = new JsonArray();
        foreach (HandRig rig in hand.Rigs)
        {
            var fingers = new JsonObject();
            foreach ((Finger finger, FingerChain chain) in rig.Fingers)
            {
                var segments = new JsonObject();
                foreach ((Segment segment, int bone) in chain.Driven())
                    segments[segment.ToString()] = Name(bone);
                fingers[finger.ToString()] = segments;
            }
            hands.Add(new JsonObject { ["side"] = rig.Side.ToString(), ["hand"] = Name(rig.Hand), ["fingers"] = fingers });
        }
        return new JsonObject { ["hands"] = hands }.ToJsonString();
    }
}
