namespace Resonite.Objects.Tests;

internal static class FbxFixtures
{
    public static string FixturePath(string name) => Path.Combine(RepositoryPaths.Root, "external", "Resonite.Assets", "fixtures", "fbx", name + ".fbx");

    public static string AnimatedShapePath => Path.Combine(RepositoryPaths.Root, "fixtures", "fbx", "animated_shape.fbx");
}
