using Resonite.Assets.Binary;
using Resonite.Assets.Packages;

namespace Resonite.Objects.Saving;

internal static class StagedPackage
{
    public static void Write(string path, Action<ResonitePackageWriter> write) =>
        StagedFile.Write(path, staged =>
        {
            using var package = ResonitePackageWriter.Create(staged);
            write(package);
        });

    public static T Write<T>(string path, Func<ResonitePackageWriter, T> write)
    {
        T result = default!;
        Write(path, (ResonitePackageWriter package) => { result = write(package); });
        return result;
    }
}
