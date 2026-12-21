using Resonite.Code.Catalogs;
using Resonite.Objects.Atlas;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

// Animated images Resonite.Assets made for its readers, written as atlas objects.
internal static class AtlasFixtures
{
    public static readonly string[] Images = ["apng/rgb_three_frames.png", "apng/palette_frames.png", "gif/pillow_four_frames.gif", "webp/animation_opaque.webp"];

    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "atlas-catalog.json");

    public static string PathOf(string image) => Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "fixtures", image);

    public static (AtlasObjectResult Result, string Package) Write(string image, SaveProfile profile, AtlasObjectOptions? options = null)
    {
        string package = Path.Combine(Path.GetTempPath(), $"atlas_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        try
        {
            return (AtlasObjectWriter.Write(PathOf(image), package, Resonite.Code.Catalogs.Catalog.Load(Catalog), profile, options), package);
        }
        catch
        {
            File.Delete(package);
            throw;
        }
    }
}
