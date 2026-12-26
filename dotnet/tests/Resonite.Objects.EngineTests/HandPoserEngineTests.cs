#if ENGINE
using Resonite.Assets.Values;
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using Resonite.Objects.Hands;
using Resonite.Objects.Tests.Hands;
using Finger = Resonite.Objects.Hands.Finger;
using Segment = Resonite.Objects.Hands.Segment;

namespace Resonite.Objects.EngineTests;

/// <summary>The offline hand poser held to the engine's HandPoser and FingerPoseLerp on the neutral hand.</summary>
[Collection(OfflineEngineCollection.Name)]
public class HandPoserEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    // Degrees, as the engine computes in single precision and the model in double.
    private const double RotationTolerance = 0.01;
    private const float PresetTolerance = 1e-6f;
    private readonly OfflineEngine engine = fixture.Engine;

    public static TheoryData<bool, string, string, float> Poses() => new()
    {
        { false, "Fist", "Point", 0f },
        { false, "Fist", "Point", 0.4f },
        { true, "Fist", "Point", 0.4f },
        { true, "Idle", "Fist", 0.75f },
    };

    [Theory]
    [MemberData(nameof(Poses))]
    public void The_offline_poser_drives_each_bone_as_the_engine_does(bool twistRest, string from, string to, float lerp)
    {
        var hand = new NeutralHand(new NeutralHandOptions { Sides = [HandSide.Left, HandSide.Right], TwistRest = twistRest });
        Slot root = null!;
        var slots = new Slot[hand.Skeleton.Bones.Count];
        var posers = new List<(HandRig Rig, HandPoser Poser)>();
        engine.Modify(() =>
        {
            root = engine.World.RootSlot.AddSlot("Neutral Hand");
            for (int bone = 0; bone < slots.Length; bone++)
            {
                SkeletonBone rest = hand.Skeleton.Bones[bone];
                Slot slot = (rest.Parent < 0 ? root : slots[rest.Parent]).AddSlot(rest.Name);
                slot.LocalPosition = ToFloat3(rest.Position);
                slot.LocalRotation = ToFloatQ(rest.Rotation);
                slot.LocalScale = ToFloat3(rest.Scale);
                slots[bone] = slot;
            }
            foreach (HandRig rig in hand.Rigs)
            {
                Slot handSlot = slots[rig.Hand];
                var source = handSlot.AttachComponent<FingerPoseLerp>();
                source.A.Target = Preset(handSlot, from);
                source.B.Target = Preset(handSlot, to);
                source.Lerp.Value = lerp;
                var poser = handSlot.AttachComponent<HandPoser>();
                poser.Side.Value = rig.Side == HandSide.Left ? Chirality.Left : Chirality.Right;
                foreach ((Finger finger, FingerChain chain) in rig.Fingers)
                {
                    HandPoser.Finger target = poser[(FingerType)Enum.Parse(typeof(FingerType), finger.ToString())];
                    foreach ((Segment segment, int bone) in chain.Driven())
                        target[(FingerSegmentType)Enum.Parse(typeof(FingerSegmentType), segment.ToString())].Assign(slots[bone]);
                }
                poser.ComputeCoordinateCompensation();
                poser.PoseSource.Target = source;
                posers.Add((rig, poser));
            }
        });
        try
        {
            engine.Frames(SettleFrames);
            var compared = 0;
            foreach ((HandRig rig, HandPoser poser) in posers)
            {
                var model = new HandPoserModel(hand.Skeleton, rig);
                Assert.True(Close(model.HandForward, poser.HandForward.Value), $"{rig.Side} forward {model.HandForward} against {poser.HandForward.Value}");
                Assert.True(Close(model.HandUp, poser.HandUp.Value), $"{rig.Side} up {model.HandUp} against {poser.HandUp.Value}");
                Assert.Equal(poser.PoseMetacarpals.Value, model.PoseMetacarpals);

                FingerPose pose = FingerPose.Lerp(Resonite.Objects.Hands.FingerPosePresets.Get(Enum.Parse<FingerPresetName>(from), rig.Side),
                    Resonite.Objects.Hands.FingerPosePresets.Get(Enum.Parse<FingerPresetName>(to), rig.Side), lerp);
                foreach ((int bone, DoubleQ expected) in model.Drive(pose))
                {
                    floatQ actual = slots[bone].LocalRotation;
                    double angle = DoubleQ.AngleBetween(expected, new DoubleQ(actual.x, actual.y, actual.z, actual.w));
                    Assert.True(angle < RotationTolerance, $"{hand.Skeleton.Bones[bone].Name}: {angle:F4} degrees from the engine");
                    compared++;
                }
            }
            // Per hand: 3 thumb segments and 3 for each of 4 fingers.
            Assert.Equal(2 * 15, compared);
        }
        finally
        {
            engine.Remove(root);
        }
    }

    [Fact]
    public void The_extracted_presets_are_the_engine_s()
    {
        foreach (FingerPresetName preset in Enum.GetValues<FingerPresetName>())
        {
            StaticFingerPose source = preset switch
            {
                FingerPresetName.Idle => FrooxEngine.FingerPosePresets.Idle,
                FingerPresetName.Fist => FrooxEngine.FingerPosePresets.Fist,
                _ => FrooxEngine.FingerPosePresets.Point,
            };
            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            {
                var positions = new List<float3>();
                var rotations = new List<floatQ>();
                source.GetFingerData(side == HandSide.Left ? Chirality.Left : Chirality.Right, positions, rotations);
                FingerPose ours = Resonite.Objects.Hands.FingerPosePresets.Get(preset, side);
                Assert.Equal(rotations.Count, ours.Rotations.Length);
                for (int joint = 0; joint < rotations.Count; joint++)
                {
                    DoubleQ rotation = ours.Rotations[joint];
                    floatQ engineRotation = rotations[joint];
                    Assert.True(Math.Abs(rotation.X - engineRotation.x) <= PresetTolerance && Math.Abs(rotation.Y - engineRotation.y) <= PresetTolerance
                        && Math.Abs(rotation.Z - engineRotation.z) <= PresetTolerance && Math.Abs(rotation.W - engineRotation.w) <= PresetTolerance,
                        $"{preset} {side} joint {joint}: {rotation} against {engineRotation}");
                    Assert.True(Close(ours.Positions[joint], positions[joint]), $"{preset} {side} joint {joint}: {ours.Positions[joint]} against {positions[joint]}");
                }
            }
        }
    }

    private static FingerPosePreset Preset(Slot slot, string name)
    {
        var preset = slot.AttachComponent<FingerPosePreset>();
        preset.PresetPose.Value = Enum.Parse<FingerPosePreset.Preset>(name);
        return preset;
    }

    private static bool Close(Double3 ours, float3 engine) =>
        Math.Abs(ours.X - engine.x) <= PresetTolerance && Math.Abs(ours.Y - engine.y) <= PresetTolerance && Math.Abs(ours.Z - engine.z) <= PresetTolerance;

    private static float3 ToFloat3(Double3 value) => new((float)value.X, (float)value.Y, (float)value.Z);

    private static floatQ ToFloatQ(DoubleQ value) => new((float)value.X, (float)value.Y, (float)value.Z, (float)value.W);
}
#endif
