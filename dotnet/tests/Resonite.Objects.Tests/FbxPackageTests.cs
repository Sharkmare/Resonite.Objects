using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Fbx;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public class FbxPackageTests
{
    private static readonly string[] AnimationLosses = [Resonite.Assets.Fbx.FbxSceneFile.BetweenKeyMotion];

    private static Resonite.Code.Catalogs.Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static FbxPackageOptions Plain { get; } = new() { LeaveOut = new HashSet<string> { FbxLeaveOut.Materials }, AnimationLosses = AnimationLosses };

    [Fact]
    public void Every_model_is_one_slot_holding_its_whole_local_transform()
    {
        var result = Write("scene_animation", Plain);
        Assert.Contains("slot \"Arm\" as model_0 {", result.Text, StringComparison.Ordinal);
        Assert.Contains("slot \"Hand\" as model_1 {", result.Text, StringComparison.Ordinal);
        Assert.Contains("Position = float3(-1, 2, 3)", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("$AssimpFbx$", result.Text, StringComparison.Ordinal);
        Assert.False(result.Check.HasErrors);
    }

    [Fact]
    public void The_animator_binds_a_slot_member_for_every_track_in_order()
    {
        var result = Write("scene_animation", Plain);
        Assert.Contains("Animator as animator { Clip = @animation_0; Fields = [@model_0.Position, @model_0.Rotation, @model_1.Scale, @model_2.Position, @model_2.Rotation] }", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_difference_from_the_engines_import_is_a_finding_named_by_id()
    {
        var result = Write("scene_animation", Plain);
        foreach (string id in new[] { FbxReportFindings.AnimatorSavedStopped, FbxReportFindings.AnimationOnModelSlot, FbxReportFindings.AnimationTracksOnlyThoseAnimated, FbxReportFindings.AnimationInSeconds })
            Assert.Single(result.Warnings, warning => warning.StartsWith(id + ":", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith(FbxReportFindings.AnimationOnlyFirstPlays, StringComparison.Ordinal));
    }

    [Fact]
    public void A_second_stack_is_an_asset_and_the_first_plays()
    {
        var result = Write("scene_two_stacks", Plain);
        Assert.Contains("Clip = @animation_0", result.Text, StringComparison.Ordinal);
        Assert.Contains("StaticAnimationProvider as animation_1", result.Text, StringComparison.Ordinal);
        Assert.Single(result.Warnings, warning => warning.StartsWith(FbxReportFindings.AnimationOnlyFirstPlays + ":", StringComparison.Ordinal));
    }

    [Fact]
    public void A_loss_of_the_converter_is_refused_by_name_until_it_is_accepted()
    {
        var refused = Assert.Throws<FbxPackageException>(() => Write("scene_animation", new FbxPackageOptions { LeaveOut = Plain.LeaveOut }));
        Assert.Contains("fbx-between-key-motion-differs", refused.Message, StringComparison.Ordinal);
        Assert.Contains("AnimationLosses", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Materials_are_refused_until_they_are_left_out()
    {
        var refused = Assert.Throws<FbxPackageException>(() => Write("blender_polygons", new FbxPackageOptions()));
        Assert.Contains(FbxLeaveOut.Materials, refused.Message, StringComparison.Ordinal);
        var result = Write("blender_polygons", new FbxPackageOptions { LeaveOut = Plain.LeaveOut });
        Assert.Contains("MeshRenderer { Mesh = @mesh_", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_skin_binds_the_clusters_joints_as_the_renderers_bones()
    {
        var result = Write("blender_skinned", Plain);
        Assert.Contains("SkinnedMeshRenderer as renderer_", result.Text, StringComparison.Ordinal);
        Assert.Contains("Bones = [@model_", result.Text, StringComparison.Ordinal);
        Assert.Contains("Rig { Bones = [", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mesh_with_blendshapes_lists_a_weight_for_each()
    {
        var result = Write("blender_shape_keys", Plain);
        Assert.Contains("BlendShapeWeights = [0", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_blendshape_track_binds_the_weight_of_its_channel_on_the_renderer()
    {
        var result = FbxPackageWriter.Write(FbxFixtures.AnimatedShapePath, TempPackage(), GltfCatalog, Profile, new FbxPackageOptions { LeaveOut = Plain.LeaveOut });
        Assert.Contains(".BlendShapeWeights[0]", result.Text, StringComparison.Ordinal);
        Assert.Contains("SkinnedMeshRenderer as renderer_", result.Text, StringComparison.Ordinal);
        Assert.False(result.Check.HasErrors);
    }

    [Fact]
    public void A_blendshape_track_for_a_channel_the_mesh_lacks_is_refused()
    {
        var refused = Assert.Throws<FbxPackageException>(() => Write("scene_blendshape", Plain));
        Assert.Contains("blendshape track for channel 1", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_part_the_writer_cannot_leave_out_is_refused_by_name()
    {
        var refused = Assert.Throws<FbxPackageException>(() => Write("scene_animation", new FbxPackageOptions { LeaveOut = new HashSet<string> { "everything" } }));
        Assert.Contains("everything", refused.Message, StringComparison.Ordinal);
    }

    private static string TempPackage() => Path.Combine(Path.GetTempPath(), $"fbx_package_{Guid.NewGuid():N}.resonitepackage");

    private static FbxPackageResult Write(string fixture, FbxPackageOptions options)
    {
        string source = FbxFixtures.FixturePath(fixture);
        string package = Path.Combine(Path.GetTempPath(), $"fbx_package_{Guid.NewGuid():N}.resonitepackage");
        try
        {
            return FbxPackageWriter.Write(source, package, GltfCatalog, Profile, options);
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void The_command_reads_a_spaced_list_as_the_glTF_command_does()
    {
        string package = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.resonitepackage");
        using var output = new StringWriter();
        using var errors = new StringWriter();
        try
        {
            int code = Cli.Program.Run(["import-fbx", FbxFixtures.FixturePath("blender_polygons"), "--out", package, "--profile", RepositoryPaths.Profile,
                "--catalog", GltfFixtures.Catalog, "--leave-out", "materials, cameras-lights"], output, errors);
            Assert.True(code == Cli.Program.Saved, errors.ToString() + output);
        }
        finally
        {
            File.Delete(package);
        }
    }
}
