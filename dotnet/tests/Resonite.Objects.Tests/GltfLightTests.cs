using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public class GltfLightTests
{
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static readonly string[] EveryLoss = [.. GltfLightText.LossNames];

    [Fact]
    public void A_spot_light_is_a_Light_on_a_child_turned_to_face_the_nodes_minus_z()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject
        {
            ["name"] = "Lamp", ["type"] = "spot", ["color"] = new JsonArray(1, 0.5, 0.25), ["intensity"] = 20, ["range"] = 7.5,
            ["spot"] = new JsonObject { ["innerConeAngle"] = 0.25, ["outerConeAngle"] = 0.5 },
        });
        var result = Write(variant, EveryLoss);
        float spotAngle = (float)(2 * 0.5 * 180 / Math.PI);
        Assert.Equal(57.29578f, spotAngle, 0.0001f);
        Assert.Contains($"slot \"Lamp\" {{ Rotation = floatQ(0, 1, 0, 0); Light {{ LightType = Spot; Intensity = 20; Color = colorX(1, 0.5, 0.25, 1, Linear); Range = 7.5; SpotAngle = {spotAngle.ToString("R", CultureInfo.InvariantCulture)} }} }}", result.Text, StringComparison.Ordinal);
        Assert.Contains(result.LightLosses!, loss => loss.Name == GltfLightText.PhotometricIntensity && loss.Count == 1);
        Assert.Contains(result.LightLosses!, loss => loss.Name == GltfLightText.SpotInnerCone && loss.Count == 1);
        Assert.DoesNotContain(result.LightLosses!, loss => loss.Name is GltfLightText.RangeInfinite or GltfLightText.IntensityClamped or GltfLightText.RangeNodeScale);
    }

    [Fact]
    public void A_light_with_its_losses_unaccepted_is_refused_naming_each()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "spot", ["range"] = 3 });
        var refused = Assert.Throws<GltfPackageException>(() => Write(variant));
        Assert.Contains($"{GltfLightText.PhotometricIntensity} (1)", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"{GltfLightText.SpotInnerCone} (1)", refused.Message, StringComparison.Ordinal);
        Assert.Contains("LightLosses", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_point_light_without_a_range_is_refused_until_the_engine_range_is_accepted()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point" });
        var refused = Assert.Throws<GltfPackageException>(() => Write(variant, GltfLightText.PhotometricIntensity));
        Assert.Contains($"{GltfLightText.RangeInfinite} (1)", refused.Message, StringComparison.Ordinal);
        var result = Write(variant, GltfLightText.PhotometricIntensity, GltfLightText.RangeInfinite);
        Assert.Contains("Light { LightType = Point; Intensity = 1; Color = colorX(1, 1, 1, 1, Linear) }", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_directional_light_over_the_renderers_clamp_keeps_its_value_and_names_the_clamp()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "directional", ["intensity"] = 4098, ["color"] = new JsonArray(0.7758222, 0.47932017, 0.2383975) });
        var refused = Assert.Throws<GltfPackageException>(() => Write(variant, GltfLightText.PhotometricIntensity));
        Assert.Contains($"{GltfLightText.IntensityClamped} (1)", refused.Message, StringComparison.Ordinal);
        var result = Write(variant, GltfLightText.PhotometricIntensity, GltfLightText.IntensityClamped);
        Assert.Contains("Light { LightType = Directional; Intensity = 4098; Color = colorX(0.7758222, 0.47932017, 0.2383975, 1, Linear) }", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Normalizing_puts_the_brightest_light_at_1_and_keeps_the_others_ratio_as_the_engine_import_does()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "directional", ["intensity"] = 4098, ["color"] = new JsonArray(0.7758222, 0.47932017, 0.2383975) });
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions { LightLosses = [GltfLightText.PhotometricIntensity], NormalizeLightIntensity = true });
        File.Delete(package);
        Assert.Contains("Light { LightType = Directional; Intensity = 1; Color = colorX(0.7758222, 0.47932017, 0.2383975, 1, Linear) }", result.Text, StringComparison.Ordinal);

        JsonElement[] lights = [.. JsonDocument.Parse("[{\"intensity\": 8}, {\"intensity\": 2}, {}]").RootElement.EnumerateArray()];
        Assert.Equal(0.125f, GltfLightText.NormalizingScale(lights));
        JsonElement[] dim = [.. JsonDocument.Parse("[{\"intensity\": 0.5}, {}]").RootElement.EnumerateArray()];
        Assert.Equal(1f, GltfLightText.NormalizingScale(dim));
    }

    [Fact]
    public void A_range_under_a_scaled_node_is_named_and_one_under_unit_scale_is_not()
    {
        string scaled = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point", ["range"] = 4 }, node => node["scale"] = new JsonArray(2, 2, 2));
        var refused = Assert.Throws<GltfPackageException>(() => Write(scaled, GltfLightText.PhotometricIntensity));
        Assert.Contains($"{GltfLightText.RangeNodeScale} (1)", refused.Message, StringComparison.Ordinal);

        string scaledParent = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point", ["range"] = 4 }, wrapInParent: parent => parent["matrix"] = new JsonArray(0.5, 0, 0, 0, 0, 0.5, 0, 0, 0, 0, 0.5, 0, 0, 0, 0, 1));
        refused = Assert.Throws<GltfPackageException>(() => Write(scaledParent, GltfLightText.PhotometricIntensity));
        Assert.Contains($"{GltfLightText.RangeNodeScale} (1)", refused.Message, StringComparison.Ordinal);

        string unit = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point", ["range"] = 4 }, node => node["scale"] = new JsonArray(1, 1, 1));
        Assert.Contains("Range = 4", Write(unit, GltfLightText.PhotometricIntensity).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lights_are_still_left_out_when_asked()
    {
        string variant = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point" });
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions { LeaveOut = new HashSet<string> { GltfLeaveOut.Lights } });
        File.Delete(package);
        Assert.DoesNotContain("Light {", result.Text, StringComparison.Ordinal);
        Assert.Contains("1 light left out, as asked", result.Warnings);
    }

    [Fact]
    public void A_light_index_or_type_the_file_does_not_define_is_refused()
    {
        string missing = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "point" }, node => node["extensions"]!["KHR_lights_punctual"]!["light"] = 3);
        Assert.Contains("light 3", Assert.Throws<GltfPackageException>(() => Write(missing, EveryLoss)).Message, StringComparison.Ordinal);
        string area = GltfLightFixtures.WithLight(new JsonObject { ["type"] = "area" });
        Assert.Contains("area", Assert.Throws<GltfPackageException>(() => Write(area, EveryLoss)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_light_loss_name_is_refused()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Write(GltfFixtures.PathOf("clean_triangle"), "light-made-up"));
        Assert.Contains(GltfLightText.PhotometricIntensity, refused.Message, StringComparison.Ordinal);
    }

    private static GltfPackageResult Write(string path, params string[] accepted)
    {
        var (result, package) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, new GltfPackageOptions { LightLosses = accepted });
        File.Delete(package);
        return result;
    }
}
