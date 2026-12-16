using System.Text.RegularExpressions;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixFragmentTests
{
    private const string Controls = """
        { "stylePreset": "none", "spec": { "type": "canvas", "id": "root", "children": [
            { "type": "panel", "id": "section" },
            { "type": "slider", "id": "gain" },
            { "type": "button", "id": "open", "action": { "kind": "toggleField", "targetId": "#section:slot", "member": "ActiveSelf" } }
        ] } }
        """;

    private static UixDocument Document(string json = Controls) => UixSpec.Parse(json, "fragment");

    private static string Fragment(UixDocument document, string prefix, string indent = "  ") =>
        UixWriter.WriteFragment(document, UixFixtures.Catalog, prefix, indent);

    private static string Host(params string[] fragments) => "object Host {\n" + string.Join("\n", fragments) + "\n}\n";

    private static SaveOutcome Save(string text) => ObjectSaver.Build(text, UixFixtures.Catalog, SaveTestSupport.Profile, "Host");

    [Fact]
    public void A_fragment_is_one_indented_slot_item_with_no_object_wrapper_and_no_trailing_newline()
    {
        string text = Fragment(Document(), "panel_a_", "    ");
        Assert.StartsWith("    slot ", text, StringComparison.Ordinal);
        Assert.EndsWith("    }", text, StringComparison.Ordinal);
        Assert.DoesNotContain("object ", text, StringComparison.Ordinal);
        Assert.All(text.Split('\n'), line => Assert.StartsWith("    ", line, StringComparison.Ordinal));
    }

    [Fact]
    public void A_declared_id_names_the_main_component_and_its_slot_ends_in_slot_the_canvas_root_included()
    {
        string text = Fragment(Document(), "panel_a_");
        Assert.Matches(@"slot ""?\w[^\n]* as root_slot \{", text);
        Assert.Matches(@"Canvas as root\b", text);
        Assert.Matches(@"Slider<float> as gain\b", text);
        Assert.Matches(@"slot [^\n]* as gain_slot \{", text);
        Assert.Matches(@"Button as open\b", text);
        Assert.Matches(@"@section_slot\.Active", text);
    }

    [Fact]
    public void Generated_ids_carry_the_given_prefix_and_count_from_zero_in_each_call()
    {
        string first = Fragment(Document(), "panel_a_"), second = Fragment(Document(), "panel_b_");
        Assert.DoesNotContain("ui_", first, StringComparison.Ordinal);
        string[] generated = [.. Regex.Matches(first, @"as (panel_a_\d+)").Select(match => match.Groups[1].Value)];
        Assert.Equal(first.Replace("panel_a_", "panel_b_"), second);
        Assert.Contains("panel_a_0", generated);
    }

    [Fact]
    public void A_fragment_spliced_into_an_object_builds_and_reads_back_with_its_ids()
    {
        var plain = Document("""{ "stylePreset": "none", "spec": { "type": "canvas", "id": "root", "children": [ { "type": "panel", "id": "section", "children": [ { "type": "text", "id": "title", "props": { "content": "Hello" } } ] } ] } }""");
        string text = Host(Fragment(plain, "panel_a_"));
        var outcome = Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings) + "\n" + text);
        string read = RecordReader.Read(outcome.Tree!, UixFixtures.Catalog);
        Assert.Matches(@"Canvas( as \w+)? \{", read);
        Assert.Contains("Hello", read, StringComparison.Ordinal);
        Assert.Contains("slot Assets {", read, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fragment_with_controls_and_a_press_spliced_into_an_object_builds_and_reads_back_to_its_record()
    {
        string text = Host(Fragment(Document(), "panel_a_"));
        var outcome = Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings) + "\n" + text);
        var readBack = RecordEquality.ReadAndSaveAgain(outcome.Tree!, UixFixtures.Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences) + "\n" + readBack.Text);
        Assert.Contains("ColorDrivers = [{ ColorDrive = @", readBack.Text, StringComparison.Ordinal);
    }

    public static TheoryData<string> Fixtures() => [.. Directory.GetFiles(UixFixtures.Directory, "*.json").Select(Path.GetFileNameWithoutExtension).Where(name => name + ".json" != UixVocabulary.FileName).Select(name => name!)];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Every_fixture_UI_saved_as_an_object_reads_back_to_its_record(string name)
    {
        var record = UixFixtures.Save(UixSpec.Read(Path.Combine(UixFixtures.Directory, name + ".json"))).Tree;
        var readBack = RecordEquality.ReadAndSaveAgain(record, UixFixtures.Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences.Take(6)) + "\n" + readBack.Text[..Math.Min(readBack.Text.Length, 1500)]);
    }

    [Fact]
    public void Two_fragments_of_one_spec_collide_on_their_element_ids_which_are_the_objects_to_keep_unique()
    {
        string text = Host(Fragment(Document(), "first_"), Fragment(Document(), "second_"));
        var outcome = Save(text);
        Assert.Contains(outcome.Check.Findings, finding => finding.ToString()!.Contains("gain", StringComparison.Ordinal));
    }

    [Fact]
    public void Two_fragments_of_different_specs_with_different_prefixes_build_together()
    {
        var second = Document("""{ "stylePreset": "none", "spec": { "type": "canvas", "id": "other", "children": [ { "type": "slider", "id": "volume" }, { "type": "checkbox", "id": "muted" } ] } }""");
        string text = Host(Fragment(Document(), "first_"), Fragment(second, "second_"));
        var outcome = Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings) + "\n" + text);
    }

    [Fact]
    public void An_element_id_on_the_given_prefix_is_refused()
    {
        var refused = Assert.Throws<UixSpecException>(() => Fragment(Document(), "gain"));
        Assert.Contains(refused.Problems, problem => problem.Contains("must not start with gain"));
    }

    [Fact]
    public void The_reader_refuses_an_element_id_ending_in_slot_and_no_longer_one_starting_ui()
    {
        var refused = Assert.Throws<UixSpecException>(() => UixSpec.Parse("""{ "spec": { "type": "canvas", "children": [ { "type": "panel", "id": "a_slot" } ] } }"""));
        Assert.Contains(refused.Problems, problem => problem.Contains("not ending in _slot"));
        var parsed = UixSpec.Parse("""{ "spec": { "type": "canvas", "children": [ { "type": "panel", "id": "ui_a" } ] } }""");
        Assert.Contains("ui_", Assert.Throws<UixSpecException>(() => UixWriter.Write(parsed)).Problems.Single(), StringComparison.Ordinal);
        Assert.Contains("ui_a", UixWriter.WriteFragment(parsed, null, "first_", "") , StringComparison.Ordinal);
    }

    [Fact]
    public void A_press_needs_a_catalog_in_a_fragment_as_it_does_in_Write()
    {
        var refused = Assert.Throws<UixSpecException>(() => UixWriter.WriteFragment(Document(), null, "panel_a_", ""));
        Assert.Contains(refused.Problems, problem => problem.Contains("pass one"));
    }
}
