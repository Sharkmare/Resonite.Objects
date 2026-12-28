namespace Resonite.Objects.Import;

internal static class UnknownNames
{
    public static string? Message(IEnumerable<string> given, IEnumerable<string> known, string between)
    {
        var unknown = given.Where(name => !known.Contains(name)).ToList();
        return unknown.Count == 0 ? null : $"{string.Join(", ", unknown)} {between} {string.Join(", ", known)}";
    }
}
