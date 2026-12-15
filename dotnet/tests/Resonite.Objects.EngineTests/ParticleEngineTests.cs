#if ENGINE
using System.Reflection;
using System.Text.Json.Nodes;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.PhotonDust;
using Resonite.Objects.Particles;
using Resonite.Objects.Tests;
using Resonite.Objects.Text;

namespace Resonite.Objects.EngineTests;

/// <summary>Each preset loaded offline, where nothing renders, so how an effect looks is a live check.</summary>
[Collection(OfflineEngineCollection.Name)]
public class ParticleEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    private const int SimulatedFrames = 60;
    private readonly OfflineEngine _engine = fixture.Engine;

    public static TheoryData<string> Presets() => ParticleFixtures.PresetNames();

    [Fact]
    public void Every_particle_catalog_component_member_and_enum_is_the_engines()
    {
        var catalog = JsonNode.Parse(File.ReadAllText(ParticleFixtures.CatalogPath))!.AsObject();
        Assert.Equal(Array.Empty<string>(), CatalogReads.Differences(catalog).ToArray());
        Assert.True(catalog["components"]!.AsObject().Count > 100, "the catalog lost its PhotonDust components");
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void The_engine_builds_each_preset_as_its_record_says(string preset) => WithPreset(preset, (result, root, package, record) =>
    {
        var comparison = RecordComparison.Compare(record, root);
        Assert.True(comparison.Differences.Count == 0, string.Join("\n", comparison.Differences));
        GltfEngineReads.AssertAssetsInPackage(root, package);
    });

    [Theory]
    [MemberData(nameof(Presets))]
    public void The_engine_wires_each_preset_and_holds_every_value_it_sets(string preset) => WithPreset(preset, (result, root, _, _) =>
    {
        var effect = result.Written;
        var system = root.GetComponent<ParticleSystem>();
        var style = Assert.IsType<ParticleStyle>(system.Style.Target);
        Assert.Same(root, style.Slot);
        var renderer = (Component)style.Renderer.Target;
        Assert.Equal(effect.Renderer.Type, renderer.GetType().Name);
        var modules = style.Modules.Select(module => (Component)module).ToList();
        Assert.Equal(effect.Modules.Select(module => module.Type), modules.Select(module => module.GetType().Name));

        var differences = new List<string>();
        Hold(effect.System, system, "ParticleSystem", differences);
        Hold(effect.Style, style, "ParticleStyle", differences);
        Hold(effect.Renderer.Members, renderer, effect.Renderer.Type, differences);
        for (int index = 0; index < modules.Count; index++)
            Hold(effect.Modules[index].Members, modules[index], $"module {index + 1} {effect.Modules[index].Type}", differences);
        foreach (var placement in effect.Emitters)
        {
            var emitter = Assert.Single(root.FindChild(ParticleEffectText.EmittersSlot).FindChild(placement.SlotName).GetComponents<ParticleEmitter>());
            Assert.Same(system, emitter.System.Target);
            Assert.Equal(placement.Emitter.Type, emitter.GetType().Name);
            Hold(placement.Emitter.Members, emitter, $"emitter {placement.SlotName}", differences);
        }
        foreach (var part in effect.Parts)
        {
            var component = Assert.Single(root.FindChild(ParticleEffectText.AssetsSlot).FindChild(part.Name).Components);
            Assert.Equal(part.Component.Type, component.GetType().Name);
            // the package importer rewrites a packdb URL, and AssertAssetsInPackage proves it lands on the asset
            Hold(part.Component.Members.Where(member => member.Name != ParticleEffectWriter.UrlMember), component, $"part {part.Name}", differences);
        }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    });

    [Theory]
    [MemberData(nameof(Presets))]
    public void No_preset_sets_a_member_to_the_value_a_new_component_has(string preset) => WithPreset(preset, (result, root, _, _) =>
    {
        var restated = new List<string>();
        var system = root.GetComponent<ParticleSystem>();
        var style = system.Style.Target;
        Restated(result.Written.System, system, restated);
        Restated(result.Written.Style, style, restated);
        Restated(result.Written.Renderer.Members, (Component)style.Renderer.Target, restated);
        foreach (var (module, index) in style.Modules.Select((module, index) => ((Component)module, index)))
            Restated(result.Written.Modules[index].Members, module, restated);
        foreach (var placement in result.Written.Emitters)
            Restated(placement.Emitter.Members, root.FindChild(ParticleEffectText.EmittersSlot).FindChild(placement.SlotName).GetComponent<ParticleEmitter>(), restated);
        foreach (var part in result.Written.Parts)
            Restated(part.Component.Members, root.FindChild(ParticleEffectText.AssetsSlot).FindChild(part.Name).Components.Single(), restated);
        Assert.True(restated.Count == 0, "members set to the engine's default:\n" + string.Join("\n", restated));
    });

    [Theory]
    [MemberData(nameof(Presets))]
    public void Each_preset_emits_particles_offline(string preset) => WithPreset(preset, (result, root, _, _) =>
    {
        var system = root.GetComponent<ParticleSystem>();
        ParticleSystemMetadata metadata = null!;
        _engine.Modify(() =>
        {
            metadata = root.AttachComponent<ParticleSystemMetadata>();
            metadata.System.Target = system;
        });
        _engine.Frames(SimulatedFrames);
        int count = metadata.ParticleCount.Value;
        double peak = ParticleRules.PeakParticles(result.Written)!.Value;
        Assert.True(count > 0, $"{preset}: no particles after {SimulatedFrames} frames");
        Assert.True(count <= Math.Ceiling(peak) + 1, $"{preset}: {count} particles, more than the {peak} the rules allow for");
    });

    [Fact]
    public void The_rules_name_the_modules_the_engine_runs_once_and_the_dependencies_it_declares()
    {
        var moduleTypes = typeof(ParticleSystem).Assembly.GetTypes()
            .Where(type => type.Namespace == "FrooxEngine.PhotonDust" && !type.IsAbstract && NativeModule(type) is not null)
            .ToDictionary(type => type.Name, type => (PhotonDust.ParticleModule)Activator.CreateInstance(NativeModule(type)!)!);
        Assert.True(moduleTypes.Count > 60, $"found only {moduleTypes.Count} module types");

        var single = moduleTypes.Where(pair => !pair.Value.AllowMultipleInstances).Select(pair => pair.Key).Order();
        Assert.Equal(ParticleRules.SingleInstance.Order(), single);

        var needsPosition = moduleTypes.Where(pair => pair.Value.InitDependencyModule == typeof(PhotonDust.PositionSimulatorModule)).Select(pair => pair.Key).ToList();
        var needsRotation = moduleTypes.Where(pair => pair.Value.InitDependencyModule == typeof(PhotonDust.RotationSimulatorModule)).Select(pair => pair.Key).ToList();
        Assert.Subset(ParticleRules.NeedPositionSimulator.ToHashSet(), needsPosition.ToHashSet());
        Assert.Subset(ParticleRules.NeedRotationSimulator.ToHashSet(), needsRotation.ToHashSet());
        // the rest gate their whole SimulateChunk on the simulator, which only a base class module can reach
        Assert.All(ParticleRules.NeedPositionSimulator.Except(needsPosition), name => Assert.IsAssignableFrom<PhotonDust.PositionModuleBase>(moduleTypes[name]));
        Assert.All(ParticleRules.NeedRotationSimulator.Except(needsRotation), name => Assert.IsAssignableFrom<PhotonDust.RotationModuleBase>(moduleTypes[name]));
    }

    [Fact]
    public void The_defaults_the_capacity_rule_assumes_are_a_new_components()
    {
        Assert.Equal(ParticleRules.DefaultMaxParticleCount, GltfEngineReads.New<ParticleSystem>(_engine).MaxParticleCount.Value);
        Assert.Equal(ParticleRules.DefaultRate, GltfEngineReads.New<SphereEmitter>(_engine).Rate.Value);
        Assert.Equal(ParticleRules.DefaultLifetimeConstant, GltfEngineReads.New<LifetimeConstantInitializer>(_engine).Value.Value);
        Assert.Equal(ParticleRules.DefaultLifetimeRangeMax, GltfEngineReads.New<LifetimeRangeInitializer>(_engine).MaxValue.Value);
        Assert.Equal(ParticleRules.DefaultLifetime, GltfEngineReads.New<LifetimeRangeInitializer>(_engine).MinValue.Value);
        // every emitter leaves the lifetime to the system, which starts it at DefaultLifetime
        var emitters = typeof(PhotonDust.ParticleEmitter).Assembly.GetTypes().Where(type => !type.IsAbstract && typeof(PhotonDust.ParticleEmitter).IsAssignableFrom(type)).ToList();
        Assert.NotEmpty(emitters);
        Assert.All(emitters, type => Assert.False(((PhotonDust.ParticleEmitter)Activator.CreateInstance(type)!).InitializesLifetimes, type.Name));
    }

    private static Type? NativeModule(Type component)
    {
        for (Type? type = component; type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ParticleSystemModule<>))
                return type.GetGenericArguments()[0];
        return null;
    }

    // Each member's value as the model's literal, the reference members by the part they land on.
    private static void Hold(IEnumerable<ParticleMember> members, Component component, string where, List<string> differences)
    {
        foreach (var member in members)
        {
            string? held = Literal(component.GetSyncMember(member.Name));
            if (held != member.Value.Text)
                differences.Add($"{where}.{member.Name}: the engine holds {held ?? "nothing it can write"}, the preset {member.Value.Text}");
        }
    }

    private void Restated(IEnumerable<ParticleMember> members, Component component, List<string> restated)
    {
        Component fresh = null!;
        _engine.Modify(() => fresh = _engine.World.RootSlot.AddSlot("Default Probe").AttachComponent(component.GetType()));
        try
        {
            foreach (var member in members)
            {
                if (Literal(fresh.GetSyncMember(member.Name)) == Literal(component.GetSyncMember(member.Name)))
                    restated.Add($"{component.GetType().Name}.{member.Name} = {member.Value.Text}");
            }
        }
        finally
        {
            _engine.Modify(fresh.Slot.Destroy);
        }
    }

    private static string? Literal(ISyncMember member) => member switch
    {
        ISyncRef reference => reference.Target switch
        {
            null => "null",
            Component target => "@" + ParticleNames.Id(target.Slot.Name),
            var other => $"a {other.GetType().Name}",
        },
        IField field => Value(field.BoxedValue),
        _ => null,
    };

    private static string? Value(object? value) => value switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        int whole => whole.ToString(System.Globalization.CultureInfo.InvariantCulture),
        float number => RcodeText.Float(number),
        float2 vector => $"float2({RcodeText.Float(vector.x)}, {RcodeText.Float(vector.y)})",
        float3 vector => $"float3({RcodeText.Float(vector.x)}, {RcodeText.Float(vector.y)}, {RcodeText.Float(vector.z)})",
        int2 vector => $"int2({vector.x}, {vector.y})",
        colorX color => $"colorX({RcodeText.Float(color.r)}, {RcodeText.Float(color.g)}, {RcodeText.Float(color.b)}, {RcodeText.Float(color.a)}, {color.profile})",
        Uri url => RcodeText.String(url.ToString()),
        Enum named => named.ToString().Replace(", ", " | ", StringComparison.Ordinal),
        _ => null,
    };

    private void WithPreset(string preset, Action<ParticleWriteResult, Slot, string, Resonite.Assets.DataTrees.DataTreeDictionary> check)
    {
        ParticleFixtures.WithPackage(ParticlePresets.All[preset](), (result, package) =>
        {
            var record = ParticleFixtures.MainTree(package);
            int swallowedBefore = _engine.SwallowedExceptions.Count;
            int refusedBefore = _engine.RefusedDownloads.Count;
            Slot root = _engine.LoadPackage(package);
            try
            {
                _engine.Frames(SettleFrames);
                check(result, root, package, record);
                Assert.Equal(Array.Empty<string>(), _engine.SwallowedExceptions.Skip(swallowedBefore).ToArray());
                Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
            }
            finally
            {
                _engine.Remove(root);
                _engine.Frame();
            }
        });
    }
}
#endif
