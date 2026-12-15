using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>A button whose ColorDrivers[0].NormalColor is driven, a member of a list element.</summary>
public static class ListMemberFixtures
{
    public const string ObjectName = "Tab";
    public const string BackgroundName = "Background";

    // The flash drives HighlightColor, unset in the text, so its reference resolves to an id-only member.
    public const string Text = """
        object Tab as tab {
          Button as button {
            ColorDrivers = [{ ColorDrive = @tint.Tint; NormalColor = colorX(0.2, 0.2, 0.2, 1, sRGB) }, { PressColor = colorX(1, 1, 1, 1, sRGB) }]
          }
          RectTransform { }
          BooleanValueDriver<colorX> as look {
            State = true
            TrueValue = colorX(0, 1, 0, 1, sRGB)
            FalseValue = colorX(0.5, 0.5, 0.5, 1, sRGB)
            TargetField = @button.ColorDrivers[0].NormalColor
          }
          BooleanValueDriver<colorX> as flash {
            State = false
            TrueValue = colorX(1, 1, 0, 1, sRGB)
            FalseValue = colorX(0, 0, 1, 1, sRGB)
            TargetField = @button.ColorDrivers[0].HighlightColor
          }
          slot Background {
            Image as tint { }
            RectTransform { }
          }
        }
        """;

    public static SaveOutcome Save(string? text = null) =>
        ObjectSaver.Build(text ?? Text, UixFixtures.Catalog, SaveTestSupport.Profile, ObjectName);
}
