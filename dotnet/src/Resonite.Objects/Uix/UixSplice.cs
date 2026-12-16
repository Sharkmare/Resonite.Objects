using Resonite.Code.Catalogs;
using Resonite.Code.Ui;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Uix;

/// <summary>Replaces the ui blocks nested in an object text by the slots the UIX writer makes of them.</summary>
public static class UixSplice
{
    public static string Expand(string source, Catalog catalog)
    {
        try
        {
            return UiSplice.Expand(source, (ui, prefix, indent) =>
                UixWriter.WriteFragment(UixSpec.Parse(ui.Spec, $"ui {ui.Name}"), catalog, prefix, indent));
        }
        catch (Resonite.Code.Syntax.SyntaxException)
        {
            return source;   // the checker reports the syntax error with its position
        }
        catch (UiSpliceException refusal)
        {
            throw new ObjectSaveException("a ui block in the object does not check:\n" + refusal.Message);
        }
        catch (UixSpecException refusal)
        {
            throw new ObjectSaveException($"a ui block in the object cannot be written{(refusal.SpecSource is null ? "" : " (" + refusal.SpecSource + ")")}:\n" + string.Join("\n", refusal.Problems));
        }
    }
}
