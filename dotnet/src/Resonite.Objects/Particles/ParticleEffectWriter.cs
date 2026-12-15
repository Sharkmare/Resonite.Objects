using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Particles;

/// <summary>What was written: the Resonite Code, the effect with images as package URLs, check and warnings.</summary>
public sealed record ParticleWriteResult(string Text, ParticleEffect Written, CheckResult Check, IReadOnlyList<ParticleRuleFinding> Warnings);

/// <summary>Writes a particle effect as a package or BRSON record once ParticleRules and the checker pass.</summary>
public static class ParticleEffectWriter
{
    public const string UrlMember = "URL";

    public static ParticleWriteResult Write(ParticleEffect effect, string path, Catalog catalog, SaveProfile profile)
    {
        if (ParticleRules.Refusals(effect) is { Count: > 0 } refusals)
            throw new ParticleEffectException(refusals);
        var format = ObjectSaver.FormatFor(path);
        var images = effect.Parts.Where(part => part.Image is not null).ToList();
        if (format == SaveFormat.Brson && images.Count > 0)
            throw new ObjectSaveException($"a BRSON record holds no assets, and {string.Join(", ", images.Select(part => part.Name))} carry an image; save the effect as a {ObjectSaver.PackageExtension}");

        var written = effect with
        {
            Parts = [.. effect.Parts.Select(part => part.Image is null ? part
                : part with { Component = part.Component.With(UrlMember, ParticleValue.String(PackageLayout.AssetUrl(PackageLayout.Signature(part.Image)))), Image = null })],
        };
        string text = ParticleEffectText.Write(written);
        var outcome = ObjectSaver.Build(text, catalog, profile);
        if (outcome.Check.HasErrors)
            throw new ObjectSaveException("the particle effect does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);

        if (format == SaveFormat.Brson)
            ObjectSaver.Write(outcome.Tree!, effect.Name, path);
        else
        {
            using var package = ResonitePackageWriter.Create(path);
            foreach (var part in images)
                package.WriteAsset(part.Image);
            package.WriteMainObject(outcome.Tree!, effect.Name);
        }
        return new ParticleWriteResult(text, written, outcome.Check, ParticleRules.Warnings(effect));
    }
}
