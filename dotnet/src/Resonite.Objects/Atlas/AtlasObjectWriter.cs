using System.Globalization;
using System.Text;
using Resonite.Assets.Animations;
using Resonite.Assets.Packages;
using Resonite.Assets.Textures;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;
using Resonite.Objects.Text;

namespace Resonite.Objects.Atlas;

public enum AtlasForm
{
    /// <summary>A quad with an UnlitMaterial, whose TextureScale and TextureOffset the animator drives.</summary>
    World,

    /// <summary>A RawImage on a UI_UnlitMaterial, since RawImage.UVRect is a Rect the animator cannot drive.</summary>
    Ui,
}

public enum AtlasTiming
{
    /// <summary>A Panner1D over world time drives the frame, so every client agrees with nothing to start.</summary>
    Always,

    /// <summary>An Animator plays an AnimX clip into the frame, saved stopped, for playback that is controlled.</summary>
    Clip,
}

public sealed class AtlasObjectOptions
{
    public AtlasForm Form { get; init; } = AtlasForm.World;

    public AtlasTiming Timing { get; init; } = AtlasTiming.Always;

    /// <summary>The picture height, with the width following the frame aspect.</summary>
    public float Height { get; init; } = 1f;

    public string? ObjectName { get; init; }

    public int MaxSide { get; init; } = AnimationAtlas.EngineMaxSide;
}

/// <summary>The object as Resonite Code, its check and the atlas it was written from.</summary>
public sealed record AtlasObjectResult(string Text, CheckResult Check, AnimationAtlas Atlas);

public sealed class AtlasObjectException(string message) : Exception(message);

/// <summary>Writes an animated image as one object: the atlas texture, its grid, the animator and the timing.</summary>
public static class AtlasObjectWriter
{
    private const string UiCanvasName = "Canvas";

    public static AnimatedImage ReadAnimation(string imagePath)
    {
        byte[] file = File.ReadAllBytes(imagePath);
        AnimatedImage? animation = file switch
        {
            _ when PngFormat.IsPng(file) => PngFormat.ReadAnimated(file).Animation,
            _ when GifFormat.IsGif(file) => GifFormat.Read(file).Animation,
            _ when WebPFormat.IsWebP(file) => WebPFormat.Read(file).Animation,
            _ => throw new AtlasObjectException($"{Path.GetFileName(imagePath)} is not a PNG, GIF or WebP file"),
        };
        return animation is { Frames.Count: > 1 } ? animation : throw new AtlasObjectException($"{Path.GetFileName(imagePath)} holds one frame, so there is nothing to animate");
    }

    public static AtlasObjectResult Write(string imagePath, string packagePath, Catalog catalog, SaveProfile profile, AtlasObjectOptions? options = null)
    {
        options ??= new AtlasObjectOptions();
        if (!float.IsFinite(options.Height) || options.Height <= 0f)
            throw new AtlasObjectException("the height is a positive number");
        AnimationAtlas atlas;
        try
        {
            atlas = AnimationAtlas.Pack(ReadAnimation(imagePath), options.MaxSide);
        }
        catch (AtlasTooLargeException tooLarge)
        {
            throw new AtlasObjectException(tooLarge.Message);
        }

        using var package = ResonitePackageWriter.Create(packagePath);
        string textureUrl = PackageLayout.AssetUrl(package.WriteAsset(PngFormat.Write(atlas.Image)));
        string? clipUrl = options.Timing == AtlasTiming.Clip
            ? PackageLayout.AssetUrl(package.WriteAsset(AnimXFormat.ToArray(atlas.AnimXClip("Frames", "Frame"))))
            : null;
        string objectName = options.ObjectName ?? Path.GetFileNameWithoutExtension(imagePath);
        string text = Text(objectName, atlas, textureUrl, clipUrl, options);

        var outcome = ObjectSaver.Build(text, catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the object written from the animated image does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
        package.WriteMainObject(outcome.Tree!, objectName);
        return new AtlasObjectResult(text, outcome.Check, atlas);
    }

    private static string Text(string objectName, AnimationAtlas atlas, string textureUrl, string? clipUrl, AtlasObjectOptions options)
    {
        float width = options.Height * atlas.FrameWidth / atlas.FrameHeight;
        string material = options.Form == AtlasForm.World ? "material" : "ui_material";
        var text = new StringBuilder();
        text.AppendLine($"object {RcodeText.String(objectName)} {{");
        text.AppendLine(options.Form == AtlasForm.World ? WorldPicture(width, options.Height) : UiPicture(width, options.Height));
        text.AppendLine("  slot Assets {");
        text.AppendLine("    slot Texture { " + $"StaticTexture2D as texture {{ URL = {RcodeText.String(textureUrl)}; Uncompressed = true; MipMaps = false; WrapModeU = Clamp; WrapModeV = Clamp }}" + " }");
        text.AppendLine("    slot Material { " + MaterialLine(options.Form, atlas) + " }");
        text.AppendLine("    slot Animation {");
        text.AppendLine($"      AtlasInfo as atlas {{ GridSize = int2({Number(atlas.Columns)}, {Number(atlas.Rows)}); GridFrames = {Number(atlas.FrameCount)} }}");
        text.AppendLine($"      UVAtlasAnimator as animator {{ ScaleField = @{material}.TextureScale; OffsetField = @{material}.TextureOffset; AtlasInfo = @atlas }}");
        foreach (string line in TimingLines(atlas, clipUrl))
            text.AppendLine("      " + line);
        text.AppendLine("    }");
        text.AppendLine("  }");
        text.AppendLine("}");
        return text.ToString();
    }

    private static string WorldPicture(float width, float height) =>
        $"  slot Picture {{ MeshRenderer {{ Mesh = @quad; Materials = [@material] }} }}\n  slot Quad {{ QuadMesh as quad {{ Size = float2({Float(width)}, {Float(height)}) }} }}";

    private static string UiPicture(float width, float height) =>
        $"  slot {UiCanvasName} {{\n    Canvas {{ Size = float2({Float(width)}, {Float(height)}) }}\n    slot Picture {{ RawImage {{ Material = @ui_material; Texture = @texture }} }}\n  }}";

    private static string MaterialLine(AtlasForm form, AnimationAtlas atlas)
    {
        string blend = atlas.Image.Layout is PixelLayout.Rgba or PixelLayout.GrayAlpha ? "Alpha" : "Opaque";
        return form == AtlasForm.World
            ? $"UnlitMaterial as material {{ Texture = @texture; BlendMode = {blend} }}"
            : $"UI_UnlitMaterial as ui_material {{ Texture = @texture; BlendMode = {blend} }}";
    }

    private static IEnumerable<string> TimingLines(AnimationAtlas atlas, string? clipUrl)
    {
        if (clipUrl is not null)
        {
            yield return $"StaticAnimationProvider as clip {{ URL = {RcodeText.String(clipUrl)} }}";
            yield return "Animator as player { Clip = @clip; Fields = [@animator.Frame] }";
            yield break;
        }
        string points = string.Join(", ", atlas.GradientSteps().Select(step => $"{{ Position = {Float(step.Position)}; Value = {Number(step.Frame)} }}"));
        yield return $"ValueGradientDriver<int> as timeline {{ Target = @animator.Frame; Interpolate = false; Points = [{points}] }}";
        yield return $"Panner1D as clock {{ _target = @timeline.Progress; _speed = 1; _repeat = {Float((float)atlas.Timing.Total.Seconds)} }}";
    }

    private static string Float(float value) => RcodeText.Float(value) ?? throw new AtlasObjectException($"{value} is not a finite number");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
