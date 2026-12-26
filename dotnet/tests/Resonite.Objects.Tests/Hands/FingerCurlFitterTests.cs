using Resonite.Assets.Values;
using Resonite.Objects.Cli;
using Resonite.Objects.Hands;

namespace Resonite.Objects.Tests.Hands;

public sealed class FingerCurlFitterTests
{
    [Fact]
    public void Lerp_ends_at_its_two_poses()
    {
        FingerPose fist = FingerPosePresets.Get(FingerPresetName.Fist, HandSide.Right);
        FingerPose flat = FingerPosePresets.FlatHand(HandSide.Right);

        FingerPose atFist = FingerPose.Lerp(fist, flat, 0);
        FingerPose atFlat = FingerPose.Lerp(fist, flat, 1);

        for (int joint = 0; joint < FingerJoints.Count; joint++)
        {
            Assert.True(DoubleQ.AngleBetween(fist.Rotations[joint], atFist.Rotations[joint]) < 1e-4, $"joint {joint} at 0");
            Assert.True(DoubleQ.AngleBetween(flat.Rotations[joint], atFlat.Rotations[joint]) < 1e-4, $"joint {joint} at 1");
        }
    }

    [Fact]
    public void The_flat_hand_is_the_point_preset_with_every_finger_straight_as_the_index()
    {
        FingerPose point = FingerPosePresets.Get(FingerPresetName.Point, HandSide.Left);
        FingerPose flat = FingerPosePresets.FlatHand(HandSide.Left);

        foreach (Segment segment in new[] { Segment.Proximal, Segment.Intermediate, Segment.Distal, Segment.Tip })
        {
            DoubleQ index = point.Rotation(Finger.Index, segment);
            foreach (Finger finger in new[] { Finger.Middle, Finger.Ring, Finger.Pinky })
                Assert.Equal(index, flat.Rotation(finger, segment));
        }
        Assert.Equal(point.Rotation(Finger.Thumb, Segment.Proximal), flat.Rotation(Finger.Thumb, Segment.Proximal));
        Assert.Equal(point.Rotation(Finger.Middle, Segment.Metacarpal), flat.Rotation(Finger.Middle, Segment.Metacarpal));
    }

    [Fact]
    public void Presets_hold_every_joint_of_both_hands()
    {
        foreach (FingerPresetName preset in Enum.GetValues<FingerPresetName>())
        {
            FingerPose left = FingerPosePresets.Get(preset, HandSide.Left);
            FingerPose right = FingerPosePresets.Get(preset, HandSide.Right);
            Assert.Equal(FingerJoints.Count, left.Rotations.Length);
            Assert.Equal(FingerJoints.Count, right.Rotations.Length);
            Assert.NotEqual(left.Positions[0], right.Positions[0]);
        }
    }

    [Fact]
    public void The_fist_closes_the_neutral_fingers_toward_the_palm()
    {
        var hand = new NeutralHand();
        HandRig rig = hand.Rig(HandSide.Right);
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, [rig]);
        Double4x4[] fist = hand.Skeleton.WorldMatrices(fitter.LocalPose(FingerPresetName.Fist, (_, _) => 0));
        Double4x4[] flat = hand.Skeleton.WorldMatrices(fitter.LocalPose(FingerPresetName.Fist, (_, _) => 1));

        foreach (Finger finger in new[] { Finger.Index, Finger.Middle, Finger.Ring, Finger.Pinky })
        {
            int distal = rig.Fingers[finger].Distal!.Value;
            // The flat hand leaves each fingertip in front of the palm, the fist brings it below toward the wrist.
            Assert.True(flat[distal].Translation().Z > NeutralHand.PalmLength, $"{finger} flat at {flat[distal].Translation()}");
            Assert.True(fist[distal].Translation().Y < -NeutralHand.PalmHalfThickness, $"{finger} fist at {fist[distal].Translation()}");
            Assert.True(fist[distal].Translation().Z < flat[distal].Translation().Z, $"{finger} fist at {fist[distal].Translation()}");
        }
    }

    [Fact]
    public void Fingers_that_clear_the_palm_are_fitted_to_the_full_fist()
    {
        var hand = new NeutralHand(new NeutralHandOptions { Sides = [HandSide.Left, HandSide.Right] });
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, hand.Rigs);

        FingerCurlFit fit = fitter.Fit(new FingerCurlOptions());

        Assert.True(fit.Clean);
        Assert.Empty(fit.ControlFailures);
        Assert.Equal(10, fit.Fingers.Count);
        foreach (Finger finger in new[] { Finger.Index, Finger.Middle, Finger.Ring, Finger.Pinky })
            Assert.Equal(0, fit.Limits[finger]);
    }

    [Fact]
    public void Fingers_too_short_for_the_fist_are_held_open_until_they_clear()
    {
        var hand = new NeutralHand(new NeutralHandOptions { ProximalLength = 0.015, FingerHalfWidth = 0.008 });
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, hand.Rigs);
        var options = new FingerCurlOptions();

        FingerCurlFit fit = fitter.Fit(options);

        Assert.True(fit.Clean);
        foreach (FingerFit finger in fit.Fingers.Where(f => f.Finger is Finger.Middle or Finger.Ring))
        {
            Assert.True(finger.Sweep[0].Contact.Depth > options.DepthTolerance, $"{finger.Finger} should sink at the full fist: {finger.Sweep[0].Contact}");
            Assert.True(fit.Limits[finger.Finger] > 0, $"{finger.Finger} limit {fit.Limits[finger.Finger]}");
            Assert.True(FingerCurlFitter.IsClear(finger.AtLimit, finger.Flat, options), $"{finger.Finger} at its limit: {finger.AtLimit}");
        }
        Assert.Contains(fit.LimitPose.Keys, name => name.EndsWith("Middle Proximal", StringComparison.Ordinal));
    }

    [Fact]
    public void Sinking_past_the_depth_tolerance_clips_even_with_no_crossing()
    {
        var options = new FingerCurlOptions();
        var flat = new FingerContact(Finger.Index, 12, 0, 0.0005, null, 1);

        Assert.True(FingerCurlFitter.IsClear(flat with { Depth = 0.0005 + options.DepthTolerance }, flat, options));
        Assert.False(FingerCurlFitter.IsClear(flat with { Depth = 0.0005 + options.DepthTolerance * 1.5 }, flat, options));
        Assert.False(FingerCurlFitter.IsClear(flat with { PalmCrossings = 1 }, flat, options));
        Assert.True(FingerCurlFitter.IsClear(flat with { PalmCrossings = 3 }, flat, options with { CrossingTolerance = 0.25 }));
    }

    [Fact]
    public void Turning_the_bones_rest_frames_leaves_the_fit_unchanged()
    {
        // Coordinate compensation makes a pose independent of each bone's rest frame.
        var options = new NeutralHandOptions { ProximalLength = 0.015, FingerHalfWidth = 0.008 };
        FingerCurlFit straight = Fit(new NeutralHand(options));
        FingerCurlFit twisted = Fit(new NeutralHand(options with { TwistRest = true }));

        Assert.Equal(straight.Limits, twisted.Limits);
        foreach ((FingerFit a, FingerFit b) in straight.Fingers.Zip(twisted.Fingers))
        {
            foreach ((FingerStep stepA, FingerStep stepB) in a.Sweep.Zip(b.Sweep))
            {
                Assert.Equal(stepA.Contact.PalmCrossings, stepB.Contact.PalmCrossings);
                // The presets are single precision, so the compensations agree to float rounding: well under a micron.
                Assert.Equal(stepA.Contact.Depth, stepB.Contact.Depth, 6);
            }
        }

        static FingerCurlFit Fit(NeutralHand hand) => new FingerCurlFitter(hand.Skeleton, hand.Mesh, hand.Rigs).Fit(new FingerCurlOptions());
    }

    [Fact]
    public void A_hand_without_a_pinky_is_fitted_on_the_fingers_it_has()
    {
        // Game rigs often have three fingers and a thumb, the pinky's bones and skin staying with the hand.
        var hand = new NeutralHand(new NeutralHandOptions { ProximalLength = 0.015, FingerHalfWidth = 0.008 });
        HandRig full = hand.Rig(HandSide.Right);
        var rig = full with { Fingers = full.Fingers.Where(entry => entry.Key != Finger.Pinky).ToDictionary() };

        FingerCurlFit fit = new FingerCurlFitter(hand.Skeleton, hand.Mesh, [rig]).Fit(new FingerCurlOptions());

        Assert.DoesNotContain(Finger.Pinky, fit.Limits.Keys);
        Assert.Equal(4, fit.Fingers.Count);
        Assert.True(fit.Limits[Finger.Middle] > 0);
    }

    [Fact]
    public void A_finger_crossing_the_palm_in_the_flat_hand_is_a_control_failure()
    {
        // The index pushed back until its distal segment pokes through the palm's front face.
        var hand = new NeutralHand();
        HandRig rig = hand.Rig(HandSide.Right);
        var bones = hand.Skeleton.Bones.ToList();
        int index = rig.Fingers[Finger.Index].Proximal!.Value;
        bones[index] = bones[index] with { Position = bones[index].Position - new Double3(0, 0, 0.075) };
        var skeleton = new Skeleton(bones);
        var fitter = new FingerCurlFitter(skeleton, MoveSkin(hand.Mesh, hand.Skeleton, skeleton), [rig]);

        FingerCurlFit fit = fitter.Fit(new FingerCurlOptions { Steps = [0, 1] });

        Assert.Contains(fit.ControlFailures, failure => failure.Contains("Index", StringComparison.Ordinal));
    }

    [Fact]
    public void Posed_hands_round_trip_and_count_the_fitter_s_crossings()
    {
        var hand = new NeutralHand(new NeutralHandOptions { ProximalLength = 0.015, FingerHalfWidth = 0.008 });
        HandRig rig = hand.Rig(HandSide.Right);
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, [rig]);
        double[] steps = [0, 0.5, 1];
        string path = Path.Combine(Path.GetTempPath(), $"neutral-hand-{Guid.NewGuid():N}.npz");
        try
        {
            PosedHands.FromFitter(fitter, hand.Mesh, FingerPresetName.Fist, steps).Write(path);
            PosedHands read = PosedHands.Read(path);

            Assert.Equal(steps, read.Steps);
            Dictionary<HandSide, Dictionary<string, int[]>> crossings = read.PalmCrossings(out _);
            for (int step = 0; step < steps.Length; step++)
            {
                Dictionary<Finger, FingerContact> measured = fitter.Measure(fitter.Posed(FingerPresetName.Fist, (_, _) => steps[step]))[HandSide.Right];
                foreach ((Finger finger, FingerContact contact) in measured)
                    Assert.Equal(contact.PalmCrossings, crossings[HandSide.Right][finger.ToString()][step]);
            }

            using var output = new StringWriter();
            using var errors = new StringWriter();
            string report = path + ".json";
            Assert.Equal(Program.Saved, Program.Run(["finger-crossings", path, "--out", report], output, errors));
            Assert.Contains("\"Middle\"", File.ReadAllText(report), StringComparison.Ordinal);
            File.Delete(report);
            Assert.Equal(Program.Misuse, Program.Run(["finger-crossings", path + ".missing"], output, errors));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Numpy_archives_round_trip()
    {
        string path = Path.Combine(Path.GetTempPath(), $"archive-{Guid.NewGuid():N}.npz");
        try
        {
            NumpyArchive.Write(path, new Dictionary<string, NumpyArray>
            {
                ["floats"] = NumpyArray.Of(new[] { 1.5f, -2f, 3.25f, 0f }, 2, 2),
                ["ints"] = NumpyArray.Of(new[] { 7, -8, 9 }, 3),
                ["text"] = NumpyArray.Of("{\"side\": \"Right\"}"),
            });
            Dictionary<string, NumpyArray> read = NumpyArchive.Read(path);

            Assert.Equal([2, 2], read["floats"].Shape);
            Assert.Equal(new[] { 1.5f, -2f, 3.25f, 0f }, (float[])read["floats"].Values);
            Assert.Equal(new[] { 7, -8, 9 }, read["ints"].AsInts());
            Assert.Equal("{\"side\": \"Right\"}", ((string[])read["text"].Values)[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Rebinds a rigid skin to moved bones, each vertex keeping its place relative to its own bone.
    private static SkinnedMesh MoveSkin(SkinnedMesh mesh, Skeleton from, Skeleton to)
    {
        Double4x4[] before = from.WorldMatrices(), after = to.WorldMatrices();
        Double3[] moved = [.. mesh.RestPositions.Select((position, vertex) =>
            after[mesh.DominantBone[vertex]].TransformPoint(before[mesh.DominantBone[vertex]].AffineInverse().TransformPoint(position)))];
        return new SkinnedMesh(moved, mesh.Triangles, mesh.Influences,
            [.. Enumerable.Range(0, to.Bones.Count)], [.. after.Select(matrix => matrix.AffineInverse())]);
    }
}
