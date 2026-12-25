using Resonite.Assets.Animations;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;

namespace Resonite.Objects.AnimationLayers;

public sealed record LayerStackResult(string Text, CheckResult Check);

public static class LayerStackPackageWriter
{
    public static LayerStackResult Write(LayerStack stack, string packagePath, Catalog catalog, SaveProfile profile)
    {
        LayerPlan.Resolve(stack);
        return StagedPackage.Write(packagePath, package =>
        {
            var urls = new Dictionary<Animation, string>(ReferenceEqualityComparer.Instance);
            string ClipUrl(Animation clip)
            {
                if (!urls.TryGetValue(clip, out string? url))
                    urls[clip] = url = PackageLayout.AssetUrl(package.WriteAsset(AnimXFormat.ToArray(clip)));
                return url;
            }

            string text = LayerStackText.Write(stack, ClipUrl);
            var outcome = ObjectSaver.Build(text, catalog, profile);
            if (outcome.Check.HasErrors)
                throw new ObjectSaveException("the object written from the layer stack does not check:\n" + string.Join("\n", outcome.Check.Findings) + "\n" + text);
            package.WriteMainObject(outcome.Tree!, stack.Name);
            return new LayerStackResult(text, outcome.Check);
        });
    }
}
