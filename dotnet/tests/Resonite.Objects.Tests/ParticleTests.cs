using System.Buffers.Binary;
using System.IO.Compression;
using Resonite.Objects.Particles;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using static Resonite.Objects.Particles.ParticleValue;

namespace Resonite.Objects.Tests;

public class ParticleTests
{
    public static TheoryData<string> Presets() => ParticleFixtures.PresetNames();

    [Theory]
    [MemberData(nameof(Presets))]
    public void Each_preset_reads_back_from_its_package_as_the_effect_written(string preset)
    {
        ParticleFixtures.WithPackage(ParticlePresets.All[preset](), (result, path) =>
        {
            string recordText = RecordReader.Read(ParticleFixtures.MainTree(path), ParticleFixtures.Catalog);
            var readBack = ParticleEffectReader.FromText(recordText, ParticleFixtures.Catalog);
            Assert.Equal(result.Text, ParticleEffectText.Write(readBack));
        });
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void Each_preset_passes_every_rule_and_puts_its_sprite_in_the_package(string preset)
    {
        var effect = ParticlePresets.All[preset]();
        Assert.Empty(ParticleRules.Refusals(effect));
        Assert.Empty(ParticleRules.Warnings(effect));
        ParticleFixtures.WithPackage(effect, (result, path) =>
        {
            using var package = Resonite.Assets.Packages.ResonitePackage.Open(path);
            var sprite = result.Written.Part(ParticlePresets.Sprite)!;
            string url = sprite.Component.Member(ParticleEffectWriter.UrlMember)!.Text.Trim('"');
            string signature = Resonite.Assets.Packages.PackageLayout.SignatureFromUrl(url)!;
            Assert.True(package.HasAsset(signature), $"{url} is not an asset of the package");
            Assert.Equal(SoftDotSprite.Png(), package.ReadAsset(signature));
        });
    }

    [Fact]
    public void The_text_puts_each_part_where_the_engine_helper_does()
    {
        string text = ParticleEffectText.Write(ParticlePresets.Trails());
        Assert.Contains("slot Initializers {\n    LifetimeRangeInitializer as module_1", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("slot Simulators {\n    PositionSimulatorModule as module_6\n    GravityForce as module_7", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("ParticleTrailsModule as module_8 { Material = @part_trail_material", text, StringComparison.Ordinal);
        Assert.Contains("slot \"Comet Source\" {", text, StringComparison.Ordinal);
        Assert.Contains("SphereEmitter as emitter_1 { System = @particle_system;", text, StringComparison.Ordinal);
        Assert.Contains("ParticleStyle as particle_style { Renderer = @particle_renderer; Modules = [@module_1, @module_2, @module_3, @module_4, @module_5, @module_6, @module_7, @module_8, @module_9] }", text, StringComparison.Ordinal);
    }

    // Each rule: the preset passes it, and one change that breaks it is refused under the rule's id.
    [Fact]
    public void A_speed_initializer_without_the_position_simulator_is_refused() =>
        Refused(ParticlePresets.Fire().WithModules(modules => modules.Where(module => module.Type != ParticleRules.PositionSimulator)), ParticleRules.NeedsPositionSimulator, "SpeedRangeInitializer");

    [Fact]
    public void A_force_without_the_position_simulator_is_refused() =>
        Refused(ParticlePresets.Smoke().WithModules(modules => modules.Where(module => module.Type is not (ParticleRules.PositionSimulator or "SpeedRangeInitializer"))), ParticleRules.NeedsPositionSimulator, "LinearForce");

    [Fact]
    public void An_angular_initializer_without_the_rotation_simulator_is_refused()
    {
        var spinning = ParticlePresets.Magic().WithModules(modules => [.. modules, new ParticleComponent("AngularVelocityRangeInitializer")]);
        Refused(spinning, ParticleRules.NeedsRotationSimulator, "AngularVelocityRangeInitializer");
        Assert.Empty(ParticleRules.Refusals(spinning.WithModules(modules => [.. modules, new ParticleComponent(ParticleRules.RotationSimulator)])));
    }

    [Fact]
    public void A_second_position_simulator_is_refused() =>
        Refused(ParticlePresets.Fire().WithModules(modules => [.. modules, new ParticleComponent(ParticleRules.PositionSimulator)]), ParticleRules.SingleInstanceTwice, ParticleRules.PositionSimulator);

    [Fact]
    public void A_renderer_without_a_material_is_refused() =>
        Refused(ParticlePresets.Dust() with { Renderer = ParticlePresets.Dust().Renderer.Without("Material") }, ParticleRules.DrawsWithoutMaterial, "BillboardParticleRenderer");

    [Fact]
    public void A_trails_module_without_a_material_is_refused() =>
        Refused(ParticlePresets.Trails().WithModules(modules => modules.Select(module => module.Type == "ParticleTrailsModule" ? module.Without("Material") : module)), ParticleRules.DrawsWithoutMaterial, "ParticleTrailsModule");

    [Fact]
    public void A_reference_to_a_part_the_effect_lacks_is_refused() =>
        Refused(ParticlePresets.Fire() with { Renderer = ParticlePresets.Fire().Renderer.With("Material", PartReference("Nowhere")) }, ParticleRules.MissingPart, "Nowhere");

    [Fact]
    public void A_cycling_sheet_with_a_random_offset_is_refused()
    {
        var sheet = new ParticleComponent("TextureSheetAnimator", ("TileGridSize", Int2(4, 4)), ("StartWithRandomOffset", Bool(true)));
        Refused(ParticlePresets.Smoke().WithModules(modules => [.. modules, sheet]), ParticleRules.SheetOffsetOverruns, "TextureSheetAnimator");
        Assert.Empty(ParticleRules.Refusals(ParticlePresets.Smoke().WithModules(modules => [.. modules, sheet.With("AnimationCycleCount", Float(0))])));
    }

    [Fact]
    public void An_emitter_with_no_rate_and_no_burst_is_refused()
    {
        var fire = ParticlePresets.Fire();
        var silent = fire with { Emitters = [fire.Emitters[0] with { Emitter = fire.Emitters[0].Emitter.With("Rate", Float(0)) }] };
        Refused(silent, ParticleRules.EmitsNothing, "Flame Base");
        Assert.Empty(ParticleRules.Refusals(silent with { Emitters = [silent.Emitters[0] with { Emitter = silent.Emitters[0].Emitter.With("BurstOnActivatedMax", Float(20)) }] }));
        Refused(fire with { Emitters = [] }, ParticleRules.EmitsNothing, "no emitter");
    }

    [Fact]
    public void A_capacity_below_what_the_emitters_keep_alive_is_refused()
    {
        // fire: 140 a second, each living at most 1.2 s, so 168 at once
        var fire = ParticlePresets.Fire();
        Assert.Equal(168, ParticleRules.PeakParticles(fire)!.Value, precision: 3);
        Refused(fire with { System = [new("MaxParticleCount", Int(167))] }, ParticleRules.CapacityShort, "168");
        Assert.Empty(ParticleRules.Refusals(fire with { System = [new("MaxParticleCount", Int(168))] }));
    }

    [Fact]
    public void Lifetime_modules_multiply_and_an_unset_bound_keeps_the_engine_default()
    {
        var effect = ParticlePresets.Fire().WithModules(modules =>
            [.. modules, new ParticleComponent("LifetimeConstantInitializer"), new ParticleComponent("LifetimeRangeInitializer", ("MinValue", Float(0.5f)))]);
        // 140 a second, each living at most 1.2 * 5 (a constant's default) * 5 (a range's default maximum) s
        Assert.Equal(140 * 1.2 * 5 * 5, ParticleRules.PeakParticles(effect)!.Value, precision: 2);
        Assert.Contains(ParticleRules.Warnings(effect), warning => warning.Rule == ParticleRules.InitializersMultiply && warning.Message.Contains("LifetimeRangeInitializer", StringComparison.Ordinal));
    }

    [Fact]
    public void A_refused_effect_writes_no_file()
    {
        string path = SaveTestSupport.TempPath(ObjectSaver.PackageExtension);
        var broken = ParticlePresets.Fire().WithModules(modules => modules.Where(module => module.Type != ParticleRules.PositionSimulator));
        Assert.Throws<ParticleEffectException>(() => ParticleEffectWriter.Write(broken, path, ParticleFixtures.Catalog, SaveTestSupport.Profile));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_brson_record_refuses_an_image_and_saves_an_effect_without_one()
    {
        string path = SaveTestSupport.TempPath(ObjectSaver.BrsonExtension);
        var exception = Assert.Throws<ObjectSaveException>(() => ParticleEffectWriter.Write(ParticlePresets.Fire(), path, ParticleFixtures.Catalog, SaveTestSupport.Profile));
        Assert.Contains(ParticlePresets.Sprite, exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(path));

        var fire = ParticlePresets.Fire();
        var plain = fire with { Parts = [new ParticlePart(ParticlePresets.ParticleMaterial, fire.Part(ParticlePresets.ParticleMaterial)!.Component.Without("Texture"))] };
        try
        {
            var result = ParticleEffectWriter.Write(plain, path, ParticleFixtures.Catalog, SaveTestSupport.Profile);
            var readBack = ParticleEffectReader.FromText(RecordReader.Read(Resonite.Assets.DataTrees.DataTreeFile.Read(path), ParticleFixtures.Catalog), ParticleFixtures.Catalog);
            Assert.Equal(result.Text, ParticleEffectText.Write(readBack));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_reader_refuses_an_object_with_two_systems_or_a_system_without_a_style()
    {
        string two = ParticleEffectText.Write(ParticlePresets.Fire()).Replace("  slot Emitters {", "  slot Second { ParticleSystem }\n  slot Emitters {", StringComparison.Ordinal);
        Assert.Contains("2 ParticleSystem", Assert.Throws<ParticleReadException>(() => ParticleEffectReader.FromText(two, ParticleFixtures.Catalog)).Message, StringComparison.Ordinal);

        string styleless = ParticleEffectText.Write(ParticlePresets.Fire()).Replace("Style = @particle_style", "MaxParticleCount = 50", StringComparison.Ordinal);
        Assert.Contains("no Style", Assert.Throws<ParticleReadException>(() => ParticleEffectReader.FromText(styleless, ParticleFixtures.Catalog)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_reader_finds_the_wiring_wherever_the_components_sit()
    {
        // the layout ParticleSystemHelper makes with singleSlot: all on one slot, the material beside it
        const string text = """
            object "One Slot" {
              ParticleSystem as system { Style = @style }
              ParticleStyle as style { Renderer = @renderer; Modules = [@position] }
              BillboardParticleRenderer as renderer { Material = @material }
              PositionSimulatorModule as position
              SphereEmitter { System = @system; Rate = 25 }
              slot Material { UnlitMaterial as material { BlendMode = Additive } }
            }
            """;
        var effect = ParticleEffectReader.FromText(text, ParticleFixtures.Catalog);
        Assert.Equal("BillboardParticleRenderer", effect.Renderer.Type);
        Assert.Equal([ParticleRules.PositionSimulator], effect.Modules.Select(module => module.Type));
        Assert.Equal("One Slot", effect.Emitters.Single().SlotName);
        Assert.Equal("25", effect.Emitters.Single().Emitter.Member("Rate")!.Text);
        Assert.Equal("Material", effect.Parts.Single().Name);
        Assert.Equal("@part_material", effect.Renderer.Member("Material")!.Text);
    }

    [Fact]
    public void A_value_reads_back_as_the_literal_the_record_reader_writes()
    {
        const string text = """
            object "Values" {
              ParticleSystem as system { Style = @style }
              ParticleStyle as style { Renderer = @renderer }
              BillboardParticleRenderer as renderer
              slot Emitter { Rotation = euler(0, 90, 0); ConeEmitter { System = @system; Rate = 12.50; Direction = float3(0, 1.0, -0.0) } }
            }
            """;
        var placement = ParticleEffectReader.FromText(text, ParticleFixtures.Catalog).Emitters.Single();
        Assert.Equal("12.5", placement.Emitter.Member("Rate")!.Text);
        Assert.Equal("float3(0, 1, -0.0)", placement.Emitter.Member("Direction")!.Text);
        Assert.StartsWith("floatQ(", placement.SlotProperties.Single().Value.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_soft_dot_is_a_png_whose_alpha_falls_from_the_centre_to_nothing_at_the_edge()
    {
        byte[] png = SoftDotSprite.Png(16);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        var chunks = Chunks(png);
        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(chunk => chunk.Type));
        foreach (var chunk in chunks)
            Assert.Equal(chunk.Crc, Resonite.Assets.Binary.Crc32.Compute([.. System.Text.Encoding.ASCII.GetBytes(chunk.Type), .. chunk.Data]));
        // the CRC of an empty IEND chunk, as every PNG ends
        Assert.Equal(0xAE426082u, chunks[2].Crc);
        Assert.Equal(16, BinaryPrimitives.ReadInt32BigEndian(chunks[0].Data));

        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress))
            zlib.CopyTo(inflated);
        byte[] rows = inflated.ToArray();
        const int stride = 1 + 16 * 4;
        Assert.Equal(16 * stride, rows.Length);
        byte AlphaAt(int row, int column) => rows[row * stride + 1 + column * 4 + 3];
        Assert.True(AlphaAt(7, 7) > 240, $"centre alpha {AlphaAt(7, 7)}");
        Assert.Equal(0, AlphaAt(0, 0));
        Assert.True(AlphaAt(7, 15) <= 1, $"edge alpha {AlphaAt(7, 15)}");
        for (int column = 8; column < 15; column++)
            Assert.True(AlphaAt(7, column) >= AlphaAt(7, column + 1), $"alpha rises at column {column + 1}");
        Assert.All(Enumerable.Range(0, 16), row => Assert.Equal(255, rows[row * stride + 1]));
    }

    private static List<(string Type, byte[] Data, uint Crc)> Chunks(byte[] png)
    {
        var chunks = new List<(string, byte[], uint)>();
        for (int at = 8; at < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            byte[] data = png[(at + 8)..(at + 8 + length)];
            chunks.Add((type, data, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length))));
            at += 12 + length;
        }
        return chunks;
    }

    private static void Refused(ParticleEffect effect, string rule, string mentioning)
    {
        var refusals = ParticleRules.Refusals(effect);
        Assert.Contains(refusals, refusal => refusal.Rule == rule && refusal.Message.Contains(mentioning, StringComparison.Ordinal));
    }
}
