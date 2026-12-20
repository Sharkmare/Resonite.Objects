using Resonite.Code.Catalogs;
using Resonite.Objects.Cli;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>Material overrides write the named component and refuse what the catalog cannot hold.</summary>
public class GltfMaterialOverrideTests
{
    private const string Fixture = GltfMetallicMapFixtures.Fixture;
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static GltfPackageResult WriteWith(string overrides)
    {
        var (result, package) = GltfFixtures.Write(Fixture, GltfCatalog, Profile);
        File.Delete(package);
        var (overridden, path) = GltfFixtures.WriteFile(GltfFixtures.PathOf(Fixture), GltfCatalog, Profile, new GltfPackageOptions { MaterialOverrides = GltfMaterialOverrides.Parse(overrides) });
        File.Delete(path);
        Assert.Contains("PBS_Metallic as material_0", result.Text, StringComparison.Ordinal);
        return overridden;
    }

    private static List<string> Refusals(string materialJson) =>
        GltfMaterialOverrides.Check(GltfMaterialOverrides.Parse("""{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {"0": """ + materialJson + "}}"), GltfCatalog, materialCount: 1, textureCount: 1);

    [Fact]
    public void An_override_writes_its_component_and_members_in_place_of_the_writers_material()
    {
        string text = WriteWith(GltfMaterialOverrideFixtures.ToonOverride).Text;
        Assert.DoesNotContain("PBS_Metallic", text, StringComparison.Ordinal);
        string line = Assert.Single(text.Split('\n'), line => line.Contains("XiexeToonMaterial as material_0", StringComparison.Ordinal));
        Assert.Contains("Color = colorX(0.25, 0.5, 0.75, 1, Linear)", line, StringComparison.Ordinal);
        Assert.Contains("MainTexture = @texture_0;", line, StringComparison.Ordinal);
        Assert.Contains("MetallicGlossMap = @texture_0_metallic;", line, StringComparison.Ordinal);
        Assert.Contains("OcclusionMap = @texture_0_linear;", line, StringComparison.Ordinal);
        Assert.Contains("Glossiness = 0.375", line, StringComparison.Ordinal);
        Assert.Contains("Outline = Lit", line, StringComparison.Ordinal);
        Assert.Contains("UseVertexColors = true", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Texture_roles_write_the_texture_each_role_samples()
    {
        string[] lines = WriteWith(GltfMaterialOverrideFixtures.ToonOverride).Text.Split('\n');
        string plain = Assert.Single(lines, line => line.Contains("StaticTexture2D as texture_0 {", StringComparison.Ordinal));
        Assert.DoesNotContain("PreferredProfile", plain, StringComparison.Ordinal);
        Assert.Contains("PreferredProfile = Linear", Assert.Single(lines, line => line.Contains("StaticTexture2D as texture_0_linear {", StringComparison.Ordinal)), StringComparison.Ordinal);
        string metallic = Assert.Single(lines, line => line.Contains("StaticTexture2D as texture_0_metallic {", StringComparison.Ordinal));
        Assert.Contains("PreferredProfile = Linear", metallic, StringComparison.Ordinal);
        Assert.DoesNotContain(GltfFixtures.ImageUrl(Fixture, 0), metallic, StringComparison.Ordinal);
    }

    [Fact]
    public void The_green_occlusion_role_writes_the_repacked_copy_pbs_metallic_reads()
    {
        string overrides = """{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {"0": {"type": "PBS_Metallic", "members": {"OcclusionMap": {"texture": 0, "as": "occlusion-green"}}}}}""";
        string[] lines = WriteWith(overrides).Text.Split('\n');
        Assert.Contains("OcclusionMap = @texture_0_occlusion_green", Assert.Single(lines, line => line.Contains("PBS_Metallic as material_0", StringComparison.Ordinal)), StringComparison.Ordinal);
        string texture = Assert.Single(lines, line => line.Contains("StaticTexture2D as texture_0_occlusion_green {", StringComparison.Ordinal));
        Assert.Contains("PreferredProfile = Linear", texture, StringComparison.Ordinal);
        Assert.DoesNotContain(GltfFixtures.ImageUrl(Fixture, 0), texture, StringComparison.Ordinal);
    }

    [Fact]
    public void A_driver_is_written_beside_its_material_driving_the_named_field()
    {
        string text = WriteWith(GltfMaterialOverrideFixtures.ToonOverride).Text;
        Assert.Contains("Panner2D { _target = @material_0.MainTextureOffset; _speed = float2(0.5, -0.25) }", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_material_with_no_override_keeps_the_writers_choice()
    {
        string overrides = """{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {}}""";
        Assert.Contains("PBS_Metallic as material_0", WriteWith(overrides).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"NoSuchMember": 1}}""", "XiexeToonMaterial has no member NoSuchMember")]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"Glossiness": true}}""", "member Glossiness: is a field of float")]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"Outline": "Tinted"}}""", "Tinted is not a value of XiexeToonMaterial.OutlineStyle")]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"MainTexture": {"texture": 3}}}""", "texture 3 is not one of the file's 1")]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"Color": 1}}""", "member Color: is a field of colorX")]
    [InlineData("""{"type": "StaticTexture2D"}""", "StaticTexture2D is not a material component of the catalog")]
    [InlineData("""{"type": "XiexeToonMaterial", "drivers": [{"type": "Panner2D", "drive": "_target", "target": "Glossiness"}]}""", "has no float2 field Glossiness for _target to drive")]
    [InlineData("""{"type": "XiexeToonMaterial", "drivers": [{"type": "Panner2D", "drive": "_speed", "target": "MainTextureOffset"}]}""", "_speed is not a drive member of Panner2D")]
    [InlineData("""{"type": "XiexeToonMaterial", "members": {"MainTextureOffset": {"float2": [0, 0]}}, "drivers": [{"type": "Panner2D", "drive": "_target", "target": "MainTextureOffset"}]}""", "MainTextureOffset is driven, so the override does not also set it")]
    public void What_the_catalogs_engine_cannot_hold_is_refused(string materialJson, string reason) =>
        Assert.Contains(Refusals(materialJson), refusal => refusal.Contains(reason, StringComparison.Ordinal));

    [Fact]
    public void The_example_override_has_nothing_to_refuse() =>
        Assert.Empty(GltfMaterialOverrides.Check(GltfMaterialOverrides.Parse(GltfMaterialOverrideFixtures.ToonOverride), GltfCatalog, materialCount: 1, textureCount: 1));

    [Fact]
    public void An_override_for_a_material_the_file_lacks_is_refused_before_writing()
    {
        string overrides = GltfMaterialOverrideFixtures.ToonOverride.Replace("\"0\": {", "\"4\": {", StringComparison.Ordinal);
        var refused = Assert.Throws<GltfPackageException>(() => GltfFixtures.WriteFile(GltfFixtures.PathOf(Fixture), GltfCatalog, Profile, new GltfPackageOptions { MaterialOverrides = GltfMaterialOverrides.Parse(overrides) }));
        Assert.Contains(refused.Reasons, reason => reason.Contains("material override 4: the file has 1 materials", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"format": "something-else", "formatVersion": 1, "materials": {}}""")]
    [InlineData("""{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {"first": {"type": "XiexeToonMaterial"}}}""")]
    [InlineData("""{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {"0": {"type": "XiexeToonMaterial", "members": {"Color": {"color": [1, 1, 1]}}}}}""")]
    [InlineData("""{"format": "resonite-objects-material-overrides", "formatVersion": 1, "materials": {"0": {"type": "XiexeToonMaterial", "members": {"MainTexture": {"texture": 0, "as": "albedo"}}}}}""")]
    public void A_malformed_override_file_is_refused_as_it_is_read(string json) =>
        Assert.Throws<GltfMaterialOverrideException>(() => GltfMaterialOverrides.Parse(json));

    [Fact]
    public void The_command_line_reads_overrides_from_a_file()
    {
        string overridesPath = Path.Combine(Path.GetTempPath(), $"overrides_{Guid.NewGuid():N}.json");
        string package = Path.Combine(Path.GetTempPath(), $"overrides_{Guid.NewGuid():N}.resonitepackage");
        string textPath = Path.ChangeExtension(package, ".rcode");
        File.WriteAllText(overridesPath, GltfMaterialOverrideFixtures.ToonOverride);
        try
        {
            string[] arguments = ["import-gltf", GltfFixtures.PathOf(Fixture), "--out", package, "--profile", RepositoryPaths.Profile, "--catalog", GltfFixtures.Catalog, "--text", textPath, "--materials", overridesPath];
            Assert.Equal(Program.Saved, Program.Run(arguments, new StringWriter(), new StringWriter()));
            Assert.Contains("XiexeToonMaterial as material_0", File.ReadAllText(textPath), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(overridesPath);
            File.Delete(package);
            File.Delete(textPath);
        }
    }
}
