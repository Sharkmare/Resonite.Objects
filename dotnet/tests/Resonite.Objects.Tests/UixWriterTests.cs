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
    [InlineData("""{ "type": "tabs" }""", "type 'tabs' drives a member inside its buttons' ColorDrivers list")]
    [InlineData("""{ "type": "dropdown" }""", "type 'dropdown' drives a member inside its options' ColorDrivers list")]
    [InlineData("""{ "type": "tabs" }""", "tabs needs props.labels, the tab titles")]
    [InlineData("""{ "type": "tabs", "props": { "labels": ["a", "b"] }, "children": [{ "type": "text" }] }""", "tabs has 2 labels and 1 children")]
    [InlineData("""{ "type": "tabs", "props": { "labels": ["a"], "selected": 1 }, "children": [{ "type": "text" }] }""", "props.selected 1 is outside 0..0")]
    [InlineData("""{ "type": "dropdown" }""", "a dropdown needs props.options")]
    [InlineData("""{ "type": "dropdown", "props": { "options": [] } }""", "a dropdown needs props.options")]
    [InlineData("""{ "type": "dropdown", "props": { "options": [{ "value": 1 }] } }""", "options[0] needs 'label'")]
    [InlineData("""{ "type": "dropdown", "props": { "options": [{ "label": "a", "colour": 1 }] } }""", "options[0] has unknown key 'colour'")]
    [InlineData("""{ "type": "dropdown", "props": { "options": ["a"], "valueType": "colorX" } }""", "props.valueType 'colorX' is not a dropdown type")]
    [InlineData("""{ "type": "button", "action": { "kind": "toggleField" } }""", "action (kind 'toggleField') is a press action, which Resonite.Code writes (RCODE-18)")]
    [InlineData("""{ "type": "button", "action": [{ "kind": "setValue" }, { "kind": "dynamicImpulse" }] }""", "action (kind 'setValue', kind 'dynamicImpulse')")]
    [InlineData("""{ "type": "text", "bind": { "dynvar": "A/B" } }""", "a text takes no bind")]
    [InlineData("""{ "type": "slider", "bind": { "targetId": "ID1A2B00", "member": "Value" } }""", "names a field by RefID in a live world")]
    [InlineData("""{ "type": "slider", "bind": { "dynvar": "A/B/C" } }""", "bind.dynvar 'A/B/C' is not Space/Name")]
    [InlineData("""{ "type": "slider", "bind": { "dynvar": "A/B", "member": "Value" } }""", "bind.dynvar names the field on its own")]
    [InlineData("""{ "type": "slider", "bind": { "target": "#a" } }""", "unknown bind key 'target'")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "bool" } }""", "props.valueType 'bool' is not a slider type")]
    [InlineData("""{ "type": "radio", "props": { "value": 1, "valueType": "int" } }""", "a radio needs 'bind'")]
    [InlineData("""{ "type": "radio", "props": { "valueType": "int" }, "bind": { "dynvar": "A/B" } }""", "a radio needs props.value")]
    [InlineData("""{ "type": "radio", "props": { "value": 1 }, "bind": { "dynvar": "A/B" } }""", "a radio needs props.valueType")]
    [InlineData("""{ "type": "repeat", "id": "rows", "props": { "count": 1 }, "children": [{ "type": "text" }] }""", "a repeat owns no slot")]
    [InlineData("""{ "type": "repeat", "props": { "count": 2001 }, "children": [{ "type": "text" }] }""", "props.count must be 0..2000")]
    [InlineData("""{ "type": "repeat", "props": { "count": 2 }, "children": [] }""", "a repeat needs exactly one child")]
    [InlineData("""{ "type": "repeat", "children": [{ "type": "text" }] }""", "a repeat needs props.count")]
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
        var refused = Refused(Spec("""{ "type": "text", "props": { "size": 1 } }, { "type": "button", "action": { "kind": "toggleField" } }, { "type": "panel", "style": { "colour": 1 } }"""));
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
    [InlineData("""{ "type": "slider", "bind": { "targetId": "#later", "member": "Value" } }, { "type": "text", "id": "later" }""", "no element with id 'later' is built yet")]
    [InlineData("""{ "type": "text", "id": "title" }, { "type": "slider", "bind": { "targetId": "#title" } }""", "names a Text, not a field; add 'member'")]
    [InlineData("""{ "type": "text", "id": "title" }, { "type": "slider", "bind": { "targetId": "#title:parent", "member": "Active" } }""", "only the ':slot' suffix is supported")]
    [InlineData("""{ "type": "radio", "props": { "valueType": "int", "value": 1.5 }, "bind": { "dynvar": "A/B" } }""", "props.value is not an int")]
    [InlineData("""{ "type": "checkbox", "props": { "labelFirst": false } }""", "places a label, and there is no props.label")]
    public void A_value_the_writer_cannot_read_is_refused_by_name(string children, string expected)
    {
        var refused = Refused(Spec(children));
        Assert.Contains(expected, refused.Problems.Single());
    }

    // A dropdown is written only with no style preset until the catalog gap closes.
    [Theory(Skip = "tabs and dropdown wait on a Resonite.Code pin that references a member of a list element (@id.List[N].Member)")]
    [InlineData("""{ "type": "slider", "id": "level" }, { "type": "dropdown", "props": { "valueType": "float", "options": [1] }, "bind": { "targetId": "#level", "member": "Value" } }""", "a dropdown bound to another element needs props.value")]
    [InlineData("""{ "type": "dropdown", "props": { "valueType": "int", "options": [1.5] } }""", "options[0] is not an int")]
    public void A_dropdown_value_the_writer_cannot_read_is_refused_by_name(string children, string expected)
    {
        var refused = Refused(Spec(children, top: "\"stylePreset\": \"none\","));
        Assert.Contains(expected, refused.Problems.Single());
    }

    [Theory]
    [InlineData("button", "")]
    [InlineData("textField", "")]
    public void A_radiant_button_or_text_field_is_refused_naming_the_catalog_gap(string type, string rest)
    {
        var refused = Refused(Spec($$"""{ "type": "{{type}}"{{rest}} }"""));
        Assert.Contains("resonite-code-catalog-keys-enum-types-by-bare-na", refused.Problems.Single());
        UixWriter.Write(UixSpec.Parse(Spec($$"""{ "type": "{{type}}"{{rest}} }""", top: "\"stylePreset\": \"none\",")));
    }

    // Resonite.Code writes the press that chooses a tab or option, so no ButtonValueSet or ButtonToggle.
    [Fact(Skip = "tabs and dropdown wait on a Resonite.Code pin that references a member of a list element (@id.List[N].Member)")]
    public void Tabs_drive_each_button_colour_and_each_page_from_the_selected_index()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""
            { "type": "tabs", "props": { "labels": ["One", "Two"], "selected": 1 }, "children": [{ "type": "text" }, { "type": "text" }] }
            """, top: "\"stylePreset\": \"none\",")));
        Assert.Matches(@"ValueField<int> as ui_\d+ \{ Value = 1 \}", text);
        Assert.Equal(4, Count(text, "ValueEqualityDriver<int>"));
        Assert.Equal(2, Count(text, "BooleanValueDriver<colorX>"));
        Assert.Matches(@"TargetField = @ui_\d+\.ColorDrivers\[0\]\.NormalColor", text);
        Assert.Matches(@"Reference = 1; Target = @ui_\d+\.Active", text);
        Assert.DoesNotContain("ButtonValueSet", text);
    }

    [Fact(Skip = "tabs and dropdown wait on a Resonite.Code pin that references a member of a list element (@id.List[N].Member)")]
    public void A_dropdown_shows_the_bound_value_and_colours_the_option_equal_to_it()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""
            { "type": "dropdown", "props": { "valueType": "int", "options": [{ "label": "One", "value": 1 }, { "label": "Two", "value": 2 }], "value": 2, "open": true }, "bind": { "dynvar": "Mix/Bus" } }
            """, top: "\"stylePreset\": \"none\",")));
        Assert.Matches(@"DynamicValueVariable<int> as ui_\d+ \{ VariableName = ""Mix/Bus""; Value = 2 \}", text);
        Assert.Matches(@"Content = ""Two""[\s\S]*Content = ""One""[\s\S]*Content = ""Two""", text);
        Assert.Equal(2, Count(text, "ValueEqualityDriver<int>"));
        Assert.DoesNotContain("ButtonToggle", text);
        Assert.DoesNotContain("ButtonValueSet", text);
    }

    [Fact(Skip = "tabs and dropdown wait on a Resonite.Code pin that references a member of a list element (@id.List[N].Member)")]
    public void A_closed_dropdown_writes_its_option_list_inactive()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "dropdown", "props": { "options": ["a", "b"] } }""", top: "\"stylePreset\": \"none\",")));
        Assert.Contains("Active = false", text);
        Assert.Matches(@"ValueField<string> as ui_\d+ \{ \}|ValueField<string> as ui_\d+\s", text);
    }

    // A repeat owns no slot: its template is stamped count times with {i}, {i1} and {n} replaced.
    [Fact]
    public void A_repeat_stamps_its_template_with_the_index_the_ordinal_and_the_count()
    {
        var document = UixSpec.Parse(Spec("""{ "type": "vstack", "children": [ { "type": "repeat", "props": { "count": 3, "start": 4 }, "children": [ { "type": "text", "id": "row{i}", "props": { "content": "{i1} of {n}" } } ] } ] }"""));
        var rows = document.Root.Children.Single().Children;
        Assert.Equal(["row4", "row5", "row6"], rows.Select(row => row.Id));
        Assert.Equal(["5 of 3", "6 of 3", "7 of 3"], rows.Select(row => row.Prop("content")!.GetValue<string>()));
    }

    [Fact]
    public void A_named_repeat_variable_leaves_the_default_tokens_alone()
    {
        var document = UixSpec.Parse(Spec("""{ "type": "repeat", "props": { "count": 2, "var": "row" }, "children": [ { "type": "text", "props": { "content": "{row}/{rowN} {i}" } } ] }"""));
        Assert.Equal(["0/2 {i}", "1/2 {i}"], document.Root.Children.Select(row => row.Prop("content")!.GetValue<string>()));
    }

    // Button.OnAttach drives the tint and derives the shades: ColorDriver.SetColors over ColorHSV.
    [Fact]
    public void A_button_drives_its_tint_with_the_shades_the_engine_derives()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "button", "props": { "tint": [0.2, 0.4, 0.6, 1] } }""", top: "\"stylePreset\": \"none\",")));
        var tint = new UiColor(0.2f, 0.4f, 0.6f, 1f);
        var hsv = UiColorHsv.FromRgb(tint);
        Assert.Contains($"NormalColor = {tint.Text}", text);
        Assert.Contains($"HighlightColor = {new UiColorHsv(hsv.H, hsv.S, hsv.V - 0.25f).ToRgb().Text}", text);
        Assert.Contains($"PressColor = {new UiColorHsv(hsv.H, hsv.S + 0.2f, hsv.V - 0.5f).ToRgb().Text}", text);
        Assert.Contains($"DisabledColor = {new UiColor(0.65f, 0.65f, 0.65f, 1f).Text}", text);
        Assert.Matches(@"ColorDrivers = \[\{ ColorDrive = @ui_\d+\.Tint;", text);
    }

    [Fact]
    public void Hsv_round_trips_a_colour_and_keeps_its_hue()
    {
        var color = new UiColor(0.2f, 0.4f, 0.6f, 1f);
        var hsv = UiColorHsv.FromRgb(color);
        Assert.Equal(7f / 12f, hsv.H, 5);
        Assert.Equal(2f / 3f, hsv.S, 5);
        Assert.Equal(0.6f, hsv.V, 5);
        var back = hsv.ToRgb();
        Assert.Equal(color.R, back.R, 5);
        Assert.Equal(color.G, back.G, 5);
        Assert.Equal(color.B, back.B, 5);
    }

    // RadiantUI's sprites are world-shared in the engine, so the object makes its own, once each.
    [Fact]
    public void The_radiant_sprites_are_made_once_in_the_holder()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "slider" }, { "type": "slider" }, { "type": "checkbox" }, { "type": "radio", "props": { "valueType": "int", "value": 1 }, "bind": { "dynvar": "A/B" } }""")));
        foreach (string url in new[] { UixWriter.ButtonSpriteUrl, UixWriter.CircleSpriteUrl, UixWriter.CheckSpriteUrl })
            Assert.Equal(1, Count(text, url));
        Assert.DoesNotContain(UixWriter.TextFieldSpriteUrl, text);
    }

    [Fact]
    public void Without_a_style_preset_only_the_builder_sprites_are_made()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""{ "type": "slider" }, { "type": "checkbox" }, { "type": "button" }, { "type": "textField" }""", top: "\"stylePreset\": \"none\",")));
        Assert.DoesNotContain(UixWriter.ButtonSpriteUrl, text);
        Assert.DoesNotContain(UixWriter.TextFieldSpriteUrl, text);
        Assert.Equal(1, Count(text, UixWriter.CircleSpriteUrl));
        Assert.Equal(1, Count(text, UixWriter.CheckSpriteUrl));
    }

    // A bind is a ValueCopy from control to field, reversed for a progress bar, or the control's target.
    [Fact]
    public void Each_control_binds_the_way_buildUIX_binds_it()
    {
        string text = UixWriter.Write(UixSpec.Parse(Spec("""
            { "type": "text", "id": "title" },
            { "type": "slider", "id": "level", "props": { "valueType": "int", "value": 2.9 }, "bind": { "dynvar": "Mix/Level" } },
            { "type": "progressBar", "bind": { "targetId": "#level", "member": "Value" } },
            { "type": "checkbox", "bind": { "targetId": "#title:slot", "member": "ActiveSelf" } },
            { "type": "textField", "bind": { "targetId": "#title", "member": "Content" } }
            """, top: "\"stylePreset\": \"none\",")));
        Assert.Matches(@"DynamicValueVariable<int> as ui_\d+ \{ VariableName = ""Mix/Level""; Value = 2 \}", text);
        Assert.Matches(@"ValueCopy<int> \{ Source = @ui_\d+\.Value; Target = @ui_\d+\.Value; WriteBack = true \}", text);
        Assert.Matches(@"ValueCopy<float> \{ Source = @ui_\d+\.Value; Target = @ui_\d+\.Progress; WriteBack = false \}", text);
        Assert.Matches(@"TargetState = @title\.Active", text);
        Assert.Matches(@"ValueCopy<string> \{ Source = @ui_\d+\.Content; Target = @ui_\d+\.Content; WriteBack = true \}", text);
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

    [Fact]
    public void The_control_specs_save_through_the_checker()
    {
        foreach (var document in new[] { UixFixtures.Controls(), UixFixtures.ControlsPlain() })
        {
            var result = UixFixtures.Save(document);
            Assert.False(result.Check.HasErrors, string.Join("\n", result.Check.Findings));
        }
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;
}
