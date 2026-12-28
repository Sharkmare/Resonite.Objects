using Resonite.Objects.Saving;
using static Resonite.Objects.Cli.Program;

namespace Resonite.Objects.Cli;

internal static class CommandLine
{
    // option takes the command's own options and returns false for any other.
    public static List<string> Read(string[] arguments, Func<string, Func<string>, bool> option, string? oneFileMessage = null)
    {
        var files = new List<string>();
        for (var index = 0; index < arguments.Length; index++)
        {
            string argument = arguments[index];
            if (option(argument, () => Value(arguments, ref index)))
                continue;
            if (argument.StartsWith("--", StringComparison.Ordinal))
                throw new UsageException($"unknown option {argument}");
            if (oneFileMessage is not null && files.Count > 0)
                throw new UsageException(oneFileMessage);
            files.Add(argument);
        }
        return files;
    }

    public static string CatalogPath(string? chosen)
    {
        string? path = chosen ?? Environment.GetEnvironmentVariable(CatalogVariable);
        return string.IsNullOrEmpty(path) ? throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}") : path;
    }

    public static SaveFormat Format(string path)
    {
        try
        {
            return ObjectSaver.FormatFor(path);
        }
        catch (ObjectSaveException exception)
        {
            throw new UsageException(exception.Message);
        }
    }

    public static string[] Names(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string Value(string[] arguments, ref int index)
    {
        if (index + 1 >= arguments.Length)
            throw new UsageException($"{arguments[index]} takes a value");
        return arguments[++index];
    }
}

// The file and the options the writing commands share.
internal sealed record WriteArguments(string? Source, string? Out, string? Profile, string? Catalog, string? Text)
{
    public static WriteArguments Read(string[] arguments, string oneFileMessage, Func<string, Func<string>, bool>? option = null, bool takesText = true)
    {
        string? outPath = null, profile = null, catalog = null, text = null;
        List<string> files = CommandLine.Read(arguments, (argument, value) =>
        {
            switch (argument)
            {
                case "--out": outPath = value(); return true;
                case "--profile": profile = value(); return true;
                case "--catalog": catalog = value(); return true;
                case "--text" when takesText: text = value(); return true;
                default: return option?.Invoke(argument, value) ?? false;
            }
        }, oneFileMessage);
        return new WriteArguments(files.FirstOrDefault(), outPath, profile, catalog, text);
    }

    public (string Source, string Out, string Profile) Required(string message) =>
        Source is { } source && Out is { } outPath && Profile is { } profile ? (source, outPath, profile) : throw new UsageException(message);

    public void Report(TextWriter output, string writtenText, string subject, IEnumerable<string> warnings, string wrote)
    {
        foreach (string warning in warnings)
            output.WriteLine($"{subject}: warning: {warning}");
        if (Text is not null)
            File.WriteAllText(Text, writtenText);
        output.WriteLine(wrote);
    }
}
