using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Cli;

public static class Program
{
    public const int Saved = 0;
    public const int FoundErrors = 1;
    public const int Misuse = 2;
    public const string CatalogVariable = "RESONITE_CODE_CATALOG";

    private const string Usage = """
        usage:
          resonite-objects save FILE.rcode --out OUT(.resonitepackage|.brson) --profile PROFILE.json
                                [--catalog CATALOG.json] [--object NAME]

        save   checks the file and saves its object (or the one --object names) as a ResonitePackage or a
               BRSON record. PROFILE.json is the engine version and feature flags the record is written for;
               the catalog is --catalog or the file RESONITE_CODE_CATALOG names. Exit 0: saved; 1: the file
               has errors or holds what version 1 cannot save; 2: misuse.
        """;

    public static int Main(string[] arguments) => Run(arguments, Console.Out, Console.Error);

    public static int Run(string[] arguments, TextWriter output, TextWriter errors)
    {
        if (arguments.Length == 0 || arguments[0] is "-h" or "--help")
        {
            (arguments.Length == 0 ? errors : output).WriteLine(Usage);
            return arguments.Length == 0 ? Misuse : Saved;
        }

        try
        {
            if (arguments[0] != "save")
                throw new UsageException($"unknown command {arguments[0]}");
            return RunSave(arguments[1..], output);
        }
        catch (UsageException exception)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            errors.WriteLine(Usage);
            return Misuse;
        }
        catch (ObjectSaveException exception)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            return FoundErrors;
        }
        catch (Exception exception) when (exception is CatalogException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            return Misuse;
        }
    }

    private static int RunSave(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, objectName = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--object": objectName = Value(arguments, ref index); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("save takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("save needs a file, --out and --profile");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");
        try
        {
            ObjectSaver.FormatFor(outPath);
        }
        catch (ObjectSaveException exception)
        {
            throw new UsageException(exception.Message);
        }

        var catalog = Catalog.Load(catalogPath);
        var profile = SaveProfile.Load(profilePath);
        var text = new System.Text.UTF8Encoding(false, true).GetString(File.ReadAllBytes(source));
        var outcome = ObjectSaver.Build(text, catalog, profile, objectName);
        foreach (var finding in outcome.Check.Findings)
            output.WriteLine($"{source}:{finding}");
        if (outcome.Tree is null)
            return FoundErrors;

        var name = objectName ?? outcome.Check.Objects[0].Declaration.Name;
        ObjectSaver.Write(outcome.Tree, name, outPath);
        output.WriteLine($"saved {name} to {outPath}");
        return Saved;
    }

    private static string Value(string[] arguments, ref int index)
    {
        if (index + 1 >= arguments.Length)
            throw new UsageException($"{arguments[index]} takes a value");
        return arguments[++index];
    }

    private sealed class UsageException(string message) : Exception(message);
}
