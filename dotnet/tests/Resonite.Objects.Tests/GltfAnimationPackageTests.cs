using Resonite.Code.Catalogs;
using Resonite.Objects.Cli;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>What the glTF package writer makes of a file's animations.</summary>
public class GltfAnimationPackageTests
{
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void An_animation_is_an_asset_and_the_root_animator_binds_a_field_for_every_track_in_order()
    {
        var (result, _) = Write("gltf/animation_step_and_cubic", new GltfPackageOptions());
        Assert.Contains("Animator as animator { Clip = @animation_0; Fields = [@animated_0.Position, @animated_0.Rotation, @animated_1.Position] }", result.Text, StringComparison.Ordinal);
        Assert.Contains("slot \"Curves\" { StaticAnimationProvider as animation_0 { URL = \"packdb:///", result.Text, StringComparison.Ordinal);
        Assert.Contains("slot \"Spline\" as animated_0 {", result.Text, StringComparison.Ordinal);
        Assert.False(result.Check.HasErrors);
    }

    [Fact]
    public void Every_difference_from_the_engines_import_is_a_finding_named_by_id()
    {
        var (result, _) = Write("gltf/animation_step_and_cubic", new GltfPackageOptions());
        foreach (string id in new[] { GltfReportFindings.AnimatorSavedStopped, GltfReportFindings.AnimationStepKept, GltfReportFindings.AnimationCubicSplineKept, GltfReportFindings.AnimationNoPaddingTracks })
            Assert.Single(result.Warnings, warning => warning.StartsWith(id + ":", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith(GltfReportFindings.AnimationMorphWeightsUnbound, StringComparison.Ordinal));
    }

    [Fact]
    public void A_finding_names_only_what_the_file_has()
    {
        var (result, _) = Write("gltf/animation_transforms_linear", new GltfPackageOptions());
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith(GltfReportFindings.AnimationCubicSplineKept, StringComparison.Ordinal));
        var (withoutAnimation, _) = Write("gltf/primitives", new GltfPackageOptions());
        Assert.DoesNotContain("Animator", withoutAnimation.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(withoutAnimation.Warnings, warning => warning.StartsWith("anim", StringComparison.Ordinal));
    }

    [Fact]
    public void A_loss_of_the_converter_is_refused_by_name_until_it_is_accepted()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Write("gltf/animation_lossy", new GltfPackageOptions()));
        Assert.Contains("rotation-linear-nlerp", refused.Message, StringComparison.Ordinal);
        Assert.Contains("AnimationLosses", refused.Message, StringComparison.Ordinal);
        var (result, _) = Write("gltf/animation_lossy", new GltfPackageOptions { AnimationLosses = ["rotation-linear-nlerp", "animation-pointer-channels", "channels-without-node"] });
        Assert.Equal(3, result.AnimationLosses!.Count);
    }

    [Fact]
    public void Subdividing_linear_rotations_keeps_their_motion_instead_of_refusing_it()
    {
        string[] otherLosses = ["animation-pointer-channels", "channels-without-node"];
        var refused = Assert.Throws<GltfPackageException>(() => Write("gltf/animation_lossy", new GltfPackageOptions { AnimationLosses = otherLosses }));
        Assert.Contains("rotation-linear-nlerp", refused.Message, StringComparison.Ordinal);
        Assert.Contains("SubdivideLinearRotations", refused.Message, StringComparison.Ordinal);

        var (result, _) = Write("gltf/animation_lossy", new GltfPackageOptions { AnimationLosses = otherLosses, SubdivideLinearRotations = true });
        Assert.DoesNotContain(result.AnimationLosses!, loss => loss.Name == "rotation-linear-nlerp");
        Assert.Single(result.Warnings, warning => warning.StartsWith(GltfReportFindings.AnimationRotationsSubdivided + ":", StringComparison.Ordinal));
    }

    [Fact]
    public void The_command_line_subdivides_linear_rotations_when_asked()
    {
        string package = Path.Combine(Path.GetTempPath(), $"subdivide_{Guid.NewGuid():N}.resonitepackage");
        string[] common = ["import-gltf", GltfFixtures.PathOf("gltf/animation_lossy"), "--out", package, "--profile", RepositoryPaths.Profile, "--catalog", GltfFixtures.Catalog, "--allow-animation-loss", "animation-pointer-channels,channels-without-node"];
        try
        {
            Assert.Equal(Program.FoundErrors, Program.Run(common, new StringWriter(), new StringWriter()));
            var output = new StringWriter();
            Assert.Equal(Program.Saved, Program.Run([.. common, "--subdivide-linear-rotations"], output, new StringWriter()));
            Assert.Contains(GltfReportFindings.AnimationRotationsSubdivided, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void Morph_weight_tracks_are_refused_until_they_are_left_out_and_then_bind_to_nothing()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Write("gltf/animation_morph_weights", new GltfPackageOptions()));
        Assert.Contains(GltfLeaveOut.MorphWeightTracks, refused.Message, StringComparison.Ordinal);
        var (result, _) = Write("gltf/animation_morph_weights", new GltfPackageOptions { LeaveOut = new HashSet<string> { GltfLeaveOut.MorphWeightTracks } });
        Assert.Contains("Fields = [null, null, null, null]", result.Text, StringComparison.Ordinal);
        Assert.Single(result.Warnings, warning => warning.StartsWith(GltfReportFindings.AnimationMorphWeightsUnbound + ":", StringComparison.Ordinal));
    }

    [Fact]
    public void A_clip_that_is_not_the_first_is_an_asset_the_animator_does_not_play()
    {
        string variant = GltfFixtures.Variant("gltf/animation_step_and_cubic", file =>
        {
            var animations = file["animations"]!.AsArray();
            animations.Add(animations[0]!.DeepClone());
            animations[1]!["name"] = "Second";
        });
        var (result, _) = Write(variant, new GltfPackageOptions(), fromPath: true);
        Assert.Contains("StaticAnimationProvider as animation_1", result.Text, StringComparison.Ordinal);
        Assert.Contains("Clip = @animation_0;", result.Text, StringComparison.Ordinal);
        Assert.Single(result.Warnings, warning => warning.StartsWith(GltfReportFindings.AnimationOnlyFirstPlays + ":", StringComparison.Ordinal));
    }

    private static (GltfPackageResult Result, string Path) Write(string fixtureOrPath, GltfPackageOptions options, bool fromPath = false)
    {
        var (result, package) = GltfFixtures.WriteFile(fromPath ? fixtureOrPath : GltfFixtures.PathOf(fixtureOrPath), GltfCatalog, Profile, options);
        File.Delete(package);
        return (result, package);
    }
}
