using System.Text.Json;

namespace Resonite.Objects.Hands;

/// <summary>Renderite.Shared.Chirality.</summary>
public enum HandSide { Left, Right }

/// <summary>Renderite.Shared.FingerType.</summary>
public enum Finger { Thumb, Index, Middle, Ring, Pinky }

/// <summary>Renderite.Shared.FingerSegmentType.</summary>
public enum Segment { Metacarpal, Proximal, Intermediate, Distal, Tip }

/// <summary>The bones a HandPoser drives for one finger by skeleton index, null where the rig has none; a thumb has no intermediate.</summary>
public sealed record FingerChain(int? Metacarpal, int? Proximal, int? Intermediate, int? Distal)
{
    public int? this[Segment segment] => segment switch
    {
        Segment.Metacarpal => Metacarpal,
        Segment.Proximal => Proximal,
        Segment.Intermediate => Intermediate,
        Segment.Distal => Distal,
        _ => null,
    };

    public IEnumerable<(Segment Segment, int Bone)> Driven()
    {
        foreach (Segment segment in DrivenSegments)
        {
            if (this[segment] is int bone)
                yield return (segment, bone);
        }
    }

    /// <summary>HandPoser.Finger.IsValidFinger: a proximal, and a farthest segment that is not it.</summary>
    public bool IsValid => Proximal is int proximal && Driven().Last().Bone != proximal;

    public static readonly Segment[] DrivenSegments = [Segment.Metacarpal, Segment.Proximal, Segment.Intermediate, Segment.Distal];
}

/// <summary>One hand as a HandPoser sees it: the hand bone and each finger's driven bones.</summary>
public sealed record HandRig(HandSide Side, int Hand, IReadOnlyDictionary<Finger, FingerChain> Fingers)
{
    /// <summary>Hand rigs from the rig JSON the README describes, bone names resolved to skeleton indices.</summary>
    public static IReadOnlyList<HandRig> FromJson(string json, Skeleton skeleton)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        var hands = new List<HandRig>();
        foreach (JsonElement hand in document.RootElement.GetProperty("hands").EnumerateArray())
        {
            HandSide side = Enum.Parse<HandSide>(hand.GetProperty("side").GetString()!);
            var fingers = new Dictionary<Finger, FingerChain>();
            foreach (JsonProperty finger in hand.GetProperty("fingers").EnumerateObject())
            {
                Finger kind = Enum.Parse<Finger>(finger.Name);
                int? Bone(string segment) => finger.Value.TryGetProperty(segment, out JsonElement name) && name.ValueKind == JsonValueKind.String
                    ? skeleton.IndexOf(name.GetString()!) : null;
                if (kind == Finger.Thumb && finger.Value.TryGetProperty(nameof(Segment.Intermediate), out _))
                    throw new ArgumentException("A thumb has no intermediate segment; name its bones Metacarpal, Proximal and Distal.");
                fingers[kind] = new FingerChain(Bone(nameof(Segment.Metacarpal)), Bone(nameof(Segment.Proximal)), Bone(nameof(Segment.Intermediate)), Bone(nameof(Segment.Distal)));
            }
            hands.Add(new HandRig(side, skeleton.IndexOf(hand.GetProperty("hand").GetString()!), fingers));
        }
        return hands;
    }

    public FingerChain? Chain(Finger finger) => Fingers.TryGetValue(finger, out FingerChain? chain) ? chain : null;
}
