using System.Globalization;
using System.Text;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Text;

// Values and names written as Resonite Code, each parsing back to exactly what it was written from.
public static class RcodeText
{
    // A float is read back as a double and narrowed, so the shortest text is kept only when that narrowing lands on
    // the same float; otherwise the double the float widens to is written, which narrows back exactly.
    public static string? Float(float value)
    {
        if (!float.IsFinite(value))
            return null;
        if (value == 0 && float.IsNegative(value))
            return "-0.0";
        string shortest = value.ToString("R", CultureInfo.InvariantCulture);
        return (float)double.Parse(shortest, CultureInfo.InvariantCulture) == value ? shortest : Double((double)value);
    }

    public static string? Double(double value)
    {
        if (!double.IsFinite(value))
            return null;
        // An integer literal is read as a decimal, which has no negative zero; "-0.0" is read as a double.
        return value == 0 && double.IsNegative(value) ? "-0.0" : value.ToString("R", CultureInfo.InvariantCulture);
    }

    public static string String(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (char character in text)
            builder.Append(character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                < ' ' => $"\\u{(int)character:x4}",
                _ => character.ToString(),
            });
        return builder.Append('"').ToString();
    }

    // A slot or object name: bare when it lexes as one identifier, a string otherwise.
    public static string Name(string name) => IsIdentifier(name) ? name : String(name);

    public static bool IsIdentifier(string text) =>
        text.Length > 0 && Lexer.IsIdentifierStart(text[0]) && text.All(Lexer.IsIdentifierPart) && !Lexer.Keywords.Contains(text);
}
