using System.Text.RegularExpressions;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixPressTests
{
    private static string Spec(string children) =>
        $$"""{ "stylePreset": "none", "spec": { "type": "canvas", "children": [ {{children}} ] } }""";

    private static string Written(string children) => UixWriter.Write(UixSpec.Parse(Spec(children)), UixFixtures.Catalog);

    private static UixSpecException Refused(string children) =>
        Assert.Throws<UixSpecException>(() => UixWriter.Write(UixSpec.Parse(Spec(children)), UixFixtures.Catalog));

    [Theory]
    [InlineData("text")]
    [InlineData("slider")]
    [InlineData("panel")]
    [InlineData("textField")]
    public void A_press_on_anything_but_a_button_or_checkbox_is_refused(string type)
    {
        var refused = Assert.Throws<UixSpecException>(() => UixSpec.Parse(Spec($$"""{ "type": "{{type}}", "action": { "kind": "toggleField" } }""")));
        Assert.Contains(refused.Problems, problem => problem.Contains($"a {type} takes no action"));
    }

    [Theory]
    [InlineData("\"toggleField\"")]
    [InlineData("[]")]
    [InlineData("[1]")]
    public void An_action_that_is_not_an_object_or_an_array_of_objects_is_refused(string action)
    {
        var refused = Assert.Throws<UixSpecException>(() => UixSpec.Parse(Spec($$"""{ "type": "button", "action": {{action}} }""")));
        Assert.Contains(refused.Problems, problem => problem.Contains("'action' is an object"));
    }

    [Fact]
    public void The_reader_keeps_the_action_for_the_writer_and_leaves_its_kinds_to_PressActions()
    {
        var button = UixSpec.Parse(Spec("""{ "type": "button", "action": { "kind": "nonsense" } }""")).Root.Children.Single();
        Assert.Equal("nonsense", button.Actions!["kind"]!.GetValue<string>());
    }

    [Fact]
    public void A_toggle_writes_ButtonToggle_on_the_buttons_slot_aimed_at_the_slots_active_field()
    {
        string text = Written("""
            { "type": "panel", "id": "section" },
            { "type": "button", "id": "open", "action": { "kind": "toggleField", "targetId": "#section:slot", "member": "ActiveSelf" } }
            """);
        Assert.Matches(@"ButtonToggle \{ TargetValue = @\w+\.Active \}", text);
        string slotId = Regex.Match(text, @"TargetValue = @(\w+)\.Active").Groups[1].Value;
        Assert.Matches($@"slot [^\n]* as {slotId} \{{", text);
    }

    [Fact]
    public void A_set_writes_ButtonValueSet_typed_by_the_targets_field()
    {
        string text = Written("""
            { "type": "slider", "id": "gain" },
            { "type": "button", "action": { "kind": "setValue", "targetId": "#gain", "member": "Value", "value": 0.5 } }
            """);
        Assert.Matches(@"ButtonValueSet<float> \{ TargetValue = @\w+\.Value; SetValue = 0\.5 \}", text);
    }

    [Fact]
    public void An_array_of_actions_writes_one_component_each_in_order()
    {
        string text = Written("""
            { "type": "checkbox", "id": "mute" },
            { "type": "button", "action": [
                { "kind": "setValue", "targetId": "#mute", "member": "State", "value": true },
                { "kind": "dynamicImpulse", "tag": "Closed" } ] }
            """);
        Assert.True(text.IndexOf("ButtonValueSet<bool>", StringComparison.Ordinal) is var set and > 0 && text.IndexOf("ButtonDynamicImpulseTrigger", StringComparison.Ordinal) > set);
    }

    [Fact]
    public void A_target_declared_after_the_button_resolves_because_the_presses_attach_last()
    {
        string text = Written("""
            { "type": "button", "action": { "kind": "toggleField", "targetId": "#later:slot", "member": "ActiveSelf" } },
            { "type": "panel", "id": "later" }
            """);
        Assert.Contains("ButtonToggle", text);
    }

    [Fact]
    public void A_checkbox_takes_a_press_too()
    {
        Assert.Contains("ButtonDynamicImpulseTrigger", Written("""{ "type": "checkbox", "action": { "kind": "dynamicImpulse", "tag": "Changed" } }"""));
    }

    [Fact]
    public void A_press_in_each_copy_of_a_repeat_names_that_copys_target()
    {
        string text = Written("""
            { "type": "repeat", "props": { "count": 2 }, "children": [ { "type": "panel", "children": [
                { "type": "slider", "id": "gain{i}" },
                { "type": "button", "action": { "kind": "setValue", "targetId": "#gain{i}", "member": "Value", "value": 1 } } ] } ] }
            """);
        Assert.Equal(2, Regex.Matches(text, "ButtonValueSet<float>").Count);
        Assert.Equal(2, Regex.Matches(text, @"TargetValue = @(\w+)\.Value").Select(match => match.Groups[1].Value).Distinct().Count());
    }

    [Theory]
    [InlineData("""{ "kind": "toggleField", "targetId": "#nobody:slot", "member": "ActiveSelf" }""", "no element has id 'nobody'")]
    [InlineData("""{ "kind": "toggleField", "targetId": "nobody", "member": "Active" }""", "must be \"#id\"")]
    [InlineData("""{ "kind": "toggleField", "targetId": "#box" }""", "not a field; add 'member'")]
    [InlineData("""{ "kind": "toggleField", "targetId": "#box:slot", "member": "Position" }""", "is not one a press writes")]
    [InlineData("""{ "kind": "toggleField", "targetId": "#box", "member": "Tint.Value" }""", "is a path")]
    [InlineData("""{ "kind": "toggleField", "targetId": "#box", "member": "NoSuchField" }""", "has no value field 'NoSuchField'")]
    [InlineData("""{ "kind": "toggleField", "targetId": "#box", "member": "Tint" }""", "needs a bool field")]
    [InlineData("""{ "kind": "teleport" }""", "unknown kind 'teleport'")]
    public void A_press_that_cannot_be_written_is_refused_naming_the_element_and_why(string action, string reason)
    {
        var refused = Refused($$"""{ "type": "panel", "id": "box" }, { "type": "button", "id": "go", "action": {{action}} }""");
        Assert.Contains(refused.Problems, problem => problem.Contains("element 'go'") && problem.Contains(reason));
    }

    [Fact]
    public void A_press_needs_a_catalog_to_be_written_against()
    {
        var document = UixSpec.Parse(Spec("""{ "type": "button", "id": "go", "action": { "kind": "dynamicImpulse", "tag": "A" } }"""));
        var refused = Assert.Throws<UixSpecException>(() => UixWriter.Write(document));
        Assert.Contains("pass one", refused.Problems.Single());
    }

    [Fact]
    public void A_spec_without_a_press_writes_the_same_text_with_or_without_a_catalog()
    {
        var document = UixFixtures.Controls();
        Assert.Equal(UixWriter.Write(document), UixWriter.Write(document, UixFixtures.Catalog));
    }

    [Fact]
    public void The_written_press_checks_against_the_catalog()
    {
        var document = UixSpec.Parse(Spec("""
            { "type": "panel", "id": "section" },
            { "type": "slider", "id": "gain" },
            { "type": "button", "action": [
                { "kind": "toggleField", "targetId": "#section:slot", "member": "ActiveSelf" },
                { "kind": "setValue", "targetId": "#gain", "member": "Value", "value": 0.25 },
                { "kind": "cycleValue", "targetId": "#gain", "member": "Value", "values": [0, 0.5, 1] },
                { "kind": "dynamicImpulse", "tag": "Opened", "target": "#section:slot" } ] }
            """));
        Assert.False(UixFixtures.Save(document).Check.HasErrors);
    }
}
