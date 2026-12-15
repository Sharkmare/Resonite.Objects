using System.Text;
using Resonite.Objects.Text;

namespace Resonite.Objects.Particles;

/// <summary>A particle effect as Resonite Code, laid out as ParticleSystemHelper.SetupParticleSystem does.</summary>
public static class ParticleEffectText
{
    public const string ObjectId = "effect";
    public const string SystemId = "particle_system";
    public const string StyleId = "particle_style";
    public const string RendererId = "particle_renderer";
    public const string InitializersSlot = "Initializers";
    public const string SimulatorsSlot = "Simulators";
    public const string ModulesSlot = "Other Modules";
    public const string EmittersSlot = "Emitters";
    public const string AssetsSlot = "Assets";

    public static string ModuleId(int index) => $"module_{index + 1}";

    public static string EmitterId(int index) => $"emitter_{index + 1}";

    /// <summary>The slot a module goes under: initializers set a particle at birth, simulators and forces move it.</summary>
    public static string ModuleSlot(string type) =>
        type.EndsWith("Initializer", StringComparison.Ordinal) ? InitializersSlot
        : type.EndsWith("Module", StringComparison.Ordinal) && type.Contains("Simulator", StringComparison.Ordinal)
          || type.EndsWith("Force", StringComparison.Ordinal) || type.EndsWith("Drag", StringComparison.Ordinal) ? SimulatorsSlot
        : ModulesSlot;

    public static string Write(ParticleEffect effect)
    {
        var text = new StringBuilder();
        text.AppendLine($"object {RcodeText.String(effect.Name)} as {ObjectId} {{");
        text.AppendLine($"  ParticleSystem as {SystemId}{Members([$"Style = @{StyleId}", .. Assignments(effect.System)])}");
        var modules = $"Modules = [{string.Join(", ", effect.Modules.Select((_, index) => "@" + ModuleId(index)))}]";
        text.AppendLine($"  ParticleStyle as {StyleId}{Members([$"Renderer = @{RendererId}", modules, .. Assignments(effect.Style)])}");
        text.AppendLine($"  {effect.Renderer.Type} as {RendererId}{Members(Assignments(effect.Renderer.Members))}");

        foreach (string slot in new[] { InitializersSlot, SimulatorsSlot, ModulesSlot })
        {
            var lines = effect.Modules.Select((module, index) => (module, index)).Where(entry => ModuleSlot(entry.module.Type) == slot)
                .Select(entry => $"{entry.module.Type} as {ModuleId(entry.index)}{Members(Assignments(entry.module.Members))}").ToList();
            Slot(text, slot, lines);
        }

        if (effect.Emitters.Count > 0)
        {
            text.AppendLine($"  slot {EmittersSlot} {{");
            for (int index = 0; index < effect.Emitters.Count; index++)
            {
                var placement = effect.Emitters[index];
                var emitter = $"{placement.Emitter.Type} as {EmitterId(index)}{Members([$"System = @{SystemId}", .. Assignments(placement.Emitter.Members)])}";
                text.AppendLine($"    slot {RcodeText.String(placement.SlotName)} {{");
                foreach (var property in Assignments(placement.SlotProperties))
                    text.AppendLine($"      {property}");
                text.AppendLine($"      {emitter}");
                text.AppendLine("    }");
            }
            text.AppendLine("  }");
        }

        if (effect.Parts.Count > 0)
        {
            text.AppendLine($"  slot {AssetsSlot} {{");
            foreach (var part in effect.Parts)
                text.AppendLine($"    slot {RcodeText.String(part.Name)} {{ {part.Component.Type} as {ParticleNames.Id(part.Name)}{Members(Assignments(part.Component.Members))} }}");
            text.AppendLine("  }");
        }

        text.AppendLine("}");
        return text.ToString();
    }

    private static void Slot(StringBuilder text, string name, List<string> lines)
    {
        if (lines.Count == 0)
            return;
        text.AppendLine($"  slot {RcodeText.Name(name)} {{");
        foreach (string line in lines)
            text.AppendLine($"    {line}");
        text.AppendLine("  }");
    }

    private static IEnumerable<string> Assignments(IEnumerable<ParticleMember> members) => members.Select(member => $"{member.Name} = {member.Value.Text}");

    private static string Members(IEnumerable<string> assignments)
    {
        var list = assignments.ToList();
        return list.Count == 0 ? "" : $" {{ {string.Join("; ", list)} }}";
    }
}
