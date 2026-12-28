using Resonite.Assets.Textures;
using Resonite.Objects.Atlas;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>What the atlas object writer writes for an animated image.</summary>
public class AtlasObjectTests
{
    public static TheoryData<string> Images() => [.. AtlasFixtures.Images];

    [Theory]
    [MemberData(nameof(Images))]
    public void The_grid_the_frame_count_and_every_frame_start_are_written_from_the_atlas(string image)
    {
        var (result, package) = AtlasFixtures.Write(image, Profile);
        File.Delete(package);
        var atlas = AnimationAtlas.Pack(AtlasObjectWriter.ReadAnimation(AtlasFixtures.PathOf(image)));
        Assert.False(result.Check.HasErrors);
        Assert.Contains($"AtlasInfo as atlas {{ GridSize = int2({atlas.Columns}, {atlas.Rows}); GridFrames = {atlas.FrameCount} }}", result.Text, StringComparison.Ordinal);
        foreach (var step in atlas.GradientSteps())
            Assert.Contains($"Value = {step.Frame} }}", result.Text, StringComparison.Ordinal);
        Assert.Contains("Interpolate = false", result.Text, StringComparison.Ordinal);
        Assert.Contains("_target = @timeline.Progress; _speed = 1; _repeat = ", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_timing_writes_an_animator_over_the_clip_and_no_clock()
    {
        var (result, package) = AtlasFixtures.Write(AtlasFixtures.Images[0], Profile, new AtlasObjectOptions { Timing = AtlasTiming.Clip });
        File.Delete(package);
        Assert.Contains("Animator as player { Clip = @clip; Fields = [@animator.Frame] }", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Panner1D", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ui_form_is_a_raw_image_on_a_ui_material_the_animator_drives()
    {
        var (result, package) = AtlasFixtures.Write(AtlasFixtures.Images[0], Profile, new AtlasObjectOptions { Form = AtlasForm.Ui });
        File.Delete(package);
        Assert.Contains("RawImage { Material = @ui_material;", result.Text, StringComparison.Ordinal);
        Assert.Contains("ScaleField = @ui_material.TextureScale; OffsetField = @ui_material.TextureOffset", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_quad_has_the_aspect_of_a_frame()
    {
        var animation = AtlasObjectWriter.ReadAnimation(AtlasFixtures.PathOf(AtlasFixtures.Images[0]));
        var (result, package) = AtlasFixtures.Write(AtlasFixtures.Images[0], Profile, new AtlasObjectOptions { Height = 2f });
        File.Delete(package);
        string width = (2f * animation.Width / animation.Height).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"Size = float2({width}, 2)", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_still_image_is_refused()
    {
        string still = Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "fixtures", "gif", "one_by_one.gif");
        string package = Path.Combine(Path.GetTempPath(), $"atlas_{Guid.NewGuid():N}.resonitepackage");
        var refused = Assert.Throws<AtlasObjectException>(() => AtlasObjectWriter.Write(still, package, Resonite.Code.Catalogs.Catalog.Load(AtlasFixtures.Catalog), Profile));
        File.Delete(package);
        Assert.Contains("one frame", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Delays_that_do_not_fit_are_refused()
    {
        var refused = Assert.Throws<AtlasObjectException>(() => AtlasFixtures.Write("number_edges/images/apng_delays.png", Profile));
        Assert.Contains("do not fit 64 bits from frame 3", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_is_no_animated_image_format_is_refused()
    {
        string notAnImage = Path.Combine(RepositoryPaths.Root, "README.md");
        var refused = Assert.Throws<AtlasObjectException>(() => AtlasObjectWriter.ReadAnimation(notAnImage));
        Assert.Contains("not a PNG, GIF or WebP", refused.Message, StringComparison.Ordinal);
    }
}
