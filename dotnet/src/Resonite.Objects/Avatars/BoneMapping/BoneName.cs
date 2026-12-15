using System.Globalization;
using System.Text;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>What a node's name says about it: a kind, a side, a number, and whether it reads as a helper bone.</summary>
public sealed record BoneName(
    string Original,
    IReadOnlyList<string> Tokens,
    BoneKind Kind,
    bool KindIsWeak,
    Side? Side,
    int? Number,
    FingerSegment? Segment,
    int? BipedFingerIndex,
    bool IsHelper,
    bool IsEnd)
{
    private static readonly string[] HelperWords =
    {
        "twist", "roll", "helper", "correct", "adjust", "ik", "pole", "target", "ctrl", "control", "hair", "skirt", "tail",
        "ear", "breast", "boob", "wing", "cloth", "coat", "sleeve", "strap", "weapon", "prop", "jiggle", "physbone", "dyn",
        "dynamic", "tongue", "teeth", "tooth", "lid", "lash", "brow", "cheek", "lip", "mouth", "nose", "blink", "tie",
        "ribbon", "bell", "accessory", "acc", "socket", "attach", "holder", "light", "camera", "mesh", "body",
    };

    private static readonly string[] EndWords = { "end", "nub", "top", "tip", "tail" };

    public static BoneName Read(string name)
    {
        List<string> tokens = Tokenize(name);
        string joined = string.Concat(tokens);
        Side? side = ReadSide(name, tokens);
        int? number = LastNumber(name);
        bool isEnd = tokens.Any(token => Array.IndexOf(EndWords, token) >= 0 && token != "tail") || joined.EndsWith("end", StringComparison.Ordinal);
        bool helper = tokens.Any(token => Array.IndexOf(HelperWords, token) >= 0)
            || joined.Contains("twist", StringComparison.Ordinal) || joined.Contains("roll", StringComparison.Ordinal);
        (BoneKind kind, bool weak, FingerSegment? segment, int? bipedFinger) = ReadKind(name, joined, tokens, side);
        return new BoneName(name, tokens, kind, weak, side, number, segment, bipedFinger, helper, isEnd);
    }

    /// <summary>Lower-case words: "mixamorig:LeftUpLeg" reads mixamorig, left, up, leg; "Hand.L" reads hand, l.</summary>
    public static List<string> Tokenize(string name)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        char previous = '\0';
        foreach (char character in name)
        {
            bool boundary = !char.IsLetter(character)
                || (char.IsUpper(character) && char.IsLower(previous))
                || (char.IsLetter(character) && char.IsDigit(previous));
            if (boundary && current.Length > 0)
            {
                tokens.Add(current.ToString().ToLowerInvariant());
                current.Clear();
            }
            if (char.IsLetter(character))
                current.Append(character);
            previous = character;
        }
        if (current.Length > 0)
            tokens.Add(current.ToString().ToLowerInvariant());
        return tokens;
    }

    private static Side? ReadSide(string name, List<string> tokens)
    {
        bool left = name.Contains('左') || tokens.Any(token => token is "l" or "left" or "lft" or "lt");
        bool right = name.Contains('右') || tokens.Any(token => token is "r" or "right" or "rgt" or "rt");
        if (!left && !right)
        {
            // a word welded to the side, as in "lefthand" or "rightupperarm"
            left = tokens.Any(token => token.StartsWith("left", StringComparison.Ordinal));
            right = tokens.Any(token => token.StartsWith("right", StringComparison.Ordinal));
        }
        if (left == right)
            return null;
        return left ? BoneMapping.Side.Left : BoneMapping.Side.Right;
    }

    private static int? LastNumber(string name)
    {
        int end = name.Length - 1;
        while (end >= 0 && !char.IsDigit(name[end]))
            end--;
        if (end < 0)
            return null;
        int start = end;
        while (start > 0 && char.IsDigit(name[start - 1]))
            start--;
        string digits = name.Substring(start, Math.Min(end - start + 1, 6));
        return int.Parse(digits, CultureInfo.InvariantCulture);
    }

    private static bool Has(List<string> tokens, params string[] words) => tokens.Any(token => Array.IndexOf(words, token) >= 0);

    private static (BoneKind, bool, FingerSegment?, int?) ReadKind(string name, string joined, List<string> tokens, Side? side)
    {
        FingerSegment? segment = Has(tokens, "metacarpal", "meta") ? FingerSegment.Metacarpal
            : Has(tokens, "proximal", "prox") ? FingerSegment.Proximal
            : Has(tokens, "intermediate", "inter", "middle2") ? FingerSegment.Intermediate
            : Has(tokens, "distal", "dist") ? FingerSegment.Distal
            : Has(tokens, "tip") ? FingerSegment.Tip
            : null;

        // 3ds Max Biped: "Bip01 L Finger0" is the thumb, "Finger1" the index; the digits after the first are the segment
        int bipedFinger = tokens.IndexOf("finger");
        if (bipedFinger >= 0 && !Has(tokens, "thumb", "index", "middle", "ring", "pinky", "little"))
        {
            if (FingerDigits(name) is { } digits && digits[0] - '0' <= 4)
            {
                int finger = digits[0] - '0';
                return ((BoneKind)((int)BoneKind.Thumb + finger), false, segment, finger);
            }
        }

        if (Has(tokens, "thumb", "thmb", "thum", "pollex"))
            return (BoneKind.Thumb, false, segment, null);
        if (Has(tokens, "index", "point", "pointer", "forefinger", "idx"))
            return (BoneKind.Index, false, segment, null);
        if (Has(tokens, "middle", "mid") && (Has(tokens, "finger", "f") || side is not null && !Has(tokens, "spine", "chest", "neck")))
            return (BoneKind.Middle, false, segment, null);
        if (Has(tokens, "ring"))
            return (BoneKind.Ring, false, segment, null);
        if (Has(tokens, "pinky", "pinkie", "little", "small", "baby"))
            return (BoneKind.Pinky, false, segment, null);

        if (Has(tokens, "eye", "eyes", "eyeball") && !Has(tokens, "brow", "lid", "lash", "blink"))
            return (BoneKind.Eye, false, null, null);
        if (Has(tokens, "jaw", "chin", "mandible"))
            return (BoneKind.Jaw, false, null, null);
        if (Has(tokens, "neck"))
            return (BoneKind.Neck, false, null, null);
        if (Has(tokens, "head") && !Has(tokens, "headtop", "top"))
            return (BoneKind.Head, false, null, null);
        if (Has(tokens, "hips", "pelvis") || (Has(tokens, "hip") && side is null))
            return (BoneKind.Hips, false, null, null);
        if (joined.Contains("upperchest", StringComparison.Ordinal))
            return (BoneKind.UpperChest, false, null, null);
        if (Has(tokens, "chest", "ribcage", "torso", "thorax"))
            return (BoneKind.Chest, false, null, null);
        if (Has(tokens, "spine", "spin", "waist", "abdomen", "back") && side is null)
            return (BoneKind.Spine, false, null, null);
        if (Has(tokens, "shoulder", "clavicle", "collar", "clav", "collarbone"))
            return (BoneKind.Shoulder, false, null, null);
        if (joined.Contains("forearm", StringComparison.Ordinal) || joined.Contains("lowerarm", StringComparison.Ordinal)
            || joined.Contains("lowarm", StringComparison.Ordinal) || Has(tokens, "elbow"))
            return (BoneKind.LowerArm, false, null, null);
        if (joined.Contains("upperarm", StringComparison.Ordinal) || joined.Contains("uparm", StringComparison.Ordinal)
            || Has(tokens, "bicep", "biceps", "humerus"))
            return (BoneKind.UpperArm, false, null, null);
        if (Has(tokens, "arm"))
            return (BoneKind.UpperArm, true, null, null);
        if (Has(tokens, "hand", "wrist", "palm"))
            return (BoneKind.Hand, Has(tokens, "palm"), null, null);
        if (Has(tokens, "thigh", "femur") || joined.Contains("upleg", StringComparison.Ordinal) || joined.Contains("upperleg", StringComparison.Ordinal)
            || (Has(tokens, "hip") && side is not null))
            return (BoneKind.UpperLeg, false, null, null);
        if (Has(tokens, "calf", "shin", "knee", "crus", "tibia") || joined.Contains("lowerleg", StringComparison.Ordinal)
            || joined.Contains("lowleg", StringComparison.Ordinal))
            return (BoneKind.LowerLeg, false, null, null);
        if (Has(tokens, "foot", "ankle", "feet"))
            return (BoneKind.Foot, false, null, null);
        if (Has(tokens, "toe", "toes", "ball", "toebase"))
            return (BoneKind.Toes, false, null, null);
        if (Has(tokens, "leg"))
            return (BoneKind.UpperLeg, true, null, null);
        if (Has(tokens, "finger", "digit"))
            return (BoneKind.None, true, segment, null);
        return (BoneKind.None, false, null, null);
    }

    /// <summary>The digits right after "finger" in the name ("Finger12" gives "12"), or null.</summary>
    private static string? FingerDigits(string name)
    {
        int at = name.IndexOf("finger", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;
        int start = at + "finger".Length;
        int end = start;
        while (end < name.Length && char.IsDigit(name[end]))
            end++;
        return end > start ? name[start..end] : null;
    }
}
