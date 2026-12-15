using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixWriterTests
{
    private static string Spec(string children, string canvasProps = "{}", string top = "") =>
        $$"""{ {{top}} "spec": { "type": "canvas", "props": {{canvasProps}}, "children": [ {{children}} ] } }""";

    private static UixSpecException Refused(string json) => Assert.Throws<UixSpecException>(() => UixWriter.Write(UixSpec.Parse(json)));

    [Theory]
    [InlineData("""{ "type": "text", "props": { "contents": "x" } }""", "unknown prop 'contents' for 'text'")]
    [InlineData("""{ "type": "text", "colour": "red" }""", "unknown element key 'colour'")]
    [InlineData("""{ "type": "text", "style": { "fontColour": "red" } }""", "unknown style key 'fontColour'")]
    [InlineData("""{ "type": "button" }""", "type 'button' is not written yet")]
    [InlineData("""{ "type": "text", "action": {} }""", "'action' is not written yet")]
    [InlineData("""{ "type": "text", "children": [] }""", "a text holds no children")]
    [InlineData("""{ "type": "canvas" }""", "'canvas' is only valid as the spec root")]
    [InlineData("""{ "type": "label" }""", "unknown type 'label'")]
    [InlineData("""{ "type": "text", "id": "a" }, { "type": "text", "id": "a" }""", "duplicate element id 'a'")]
    [InlineData("""{ "type": "text", "id": "two words" }""", "element id 'two words' must be a Resonite Code identifier")]
    [InlineData("""{ "type": "text", "style": "missing" }""", "style 'missing' is not defined in styles")]
    [InlineData("""{ "type": "rawImage", "props": { "uvRect": [0, 0, 1, 1] } }""", "props.uvRect is a Rect, which Resonite.Code does not write yet")]
    [InlineData("""{ "type": "text", "style": { "buttonSprite": "resdb:///a.png" } }""", "style.buttonSprite is not written yet")]
    public void A_spec_the_writer_cannot_follow_is_refused_by_name(string children, string expected)
    {
        var refused = Refused(Spec(children));
        Assert.Contains(refused.Problems, problem => problem.Contains(expected));
    }

    [Fact]
    public void A_key_that_belongs_to_a_live_build_is_refused()
    {
        var refused = Refused(Spec("", top: "\"parentId\": \"ID1\","));
        Assert.Contains("'parentId' belongs to a live build", refused.Problems.Single());
    }

    [Fact]
    public void A_saved_UI_starts_at_a_canvas()
    {
        var refused = Refused("""{ "spec": { "type": "vstack" } }""");
        Assert.Contains(refused.Problems, problem => problem.Contains("a saved UI starts at a canvas"));
    }

    [Fact]
    public void Every_problem_in_a_spec_is_reported_at_once()
    {
        var refused = Refused(Spec("""{ "type": "text", "props": { "size": 1 } }, { "type": "slider" }, { "type": "panel", "style": { "colour": 1 } }"""));
        Assert.Equal(3, refused.Problems.Count);
    }

    [Theory]
    [InlineData("""{ "type": "image", "props": { "url": "ID12AB00" } }""", "'ID12AB00' is not an absolute URL")]
    [InlineData("""{ "type": "image", "props": { "sprite": { "url": "resdb:///a.png", "tint": 1 } } }""", "unknown sprite key 'tint'")]
    [InlineData("""{ "type": "rawImage", "props": { "filterMode": "Point" } }""", "there is no url")]
    [InlineData("""{ "type": "text", "props": { "color": "#ggg" } }""", "bad hex colour '#ggg'")]
    [InlineData("""{ "type": "text", "props": { "color": "teal" } }""", "unknown colour 'teal'")]
    [InlineData("""{ "type": "text", "props": { "align": "Middle" } }""", "unknown alignment")]
    [InlineData("""{ "type": "scroll", "props": { "fit": "sideways" } }""", "'sideways'; valid: vertical, horizontal, both, none")]
    public void A_value_the_writer_cannot_read_is_refused_by_name(string children, string expected)
    {
        var refused = Refused(Spec(children));
        Assert.Contains(expected, refused.Problems.Single());
    }

    [Fact]
    public void The_backstop_is_made_only_when_the_spec_asks_for_it()
    {
        Assert.DoesNotContain("Backstop", UixWriter.Write(UixSpec.Parse(Spec(""))));
        Assert.Contains("slot Backstop", UixWriter.Write(UixSpec.Parse(Spec("", """{ "backstop": true }"""))));
    }

    // Text.OnAttach points every text at the world's default font and text material; the object holds one copy of each.
    [Fact]
    public void Texts_share_one_default_font_and_material_in_the_holder()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "text" }, { "type": "text" }""")));
        Assert.Matches($"slot \"?{UixWriter.AssetHolderName}\"? ", text);
        Assert.Equal(1, Count(text, "UI_TextUnlitMaterial as"));
        Assert.Equal(1, Count(text, "FontChain as"));
        Assert.Equal(UixWriter.DefaultFontUrls.Length, Count(text, "StaticFont as"));
        foreach (string url in UixWriter.DefaultFontUrls)
            Assert.Contains(url, text);
    }

    [Fact]
    public void A_text_with_its_own_font_does_not_bring_the_default_font()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "text", "props": { "font": "resdb:///own.ttf" } }""")));
        Assert.Equal(1, Count(text, "StaticFont as"));
        Assert.DoesNotContain(UixWriter.DefaultFontUrls[0], text);
    }

    [Fact]
    public void Without_fallback_fonts_the_default_chain_is_Poppins_alone()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("{ \"type\": \"text\" }", """{ "fallbackFonts": false }""")));
        Assert.Equal(1, Count(text, "StaticFont as"));
        Assert.Contains(UixWriter.DefaultFontUrls[0], text);
    }

    // color32 widens a byte by 0.003921569, so 0x80 is 0.5019608 and not 128/255 written to more places.
    [Fact]
    public void A_hex_colour_is_the_bytes_the_engine_widens()
    {
        Assert.True(UixValues.TryHex("#ff000080", out var color));
        Assert.Equal(new UiColor(1, 0, 0, 0.5019608f), color);
        Assert.True(UixValues.TryHex("#f08", out var shortColor));
        Assert.Equal(UiColor.FromBytes(255, 0, 136, 255), shortColor);
    }

    [Fact]
    public void The_panel_spec_saves_through_the_checker()
    {
        var result = UixFixtures.Save(UixFixtures.Panel());
        Assert.False(result.Check.HasErrors, string.Join("\n", result.Check.Findings));
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;
}
