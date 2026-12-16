using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixSpliceTests
{
    private static string WithoutGraph(string source) => source[..source.IndexOf("  graph Follow", StringComparison.Ordinal)] + "}\n";

    [Fact]
    public void An_object_with_two_nested_uis_and_a_graph_builds_without_findings()
    {
        var outcome = UixSpliceFixtures.Save(UixSpliceFixtures.Source);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        Assert.NotNull(outcome.Tree);
    }

    [Fact]
    public void The_expanded_text_names_each_ui_by_its_own_prefix_and_leaves_no_ui_block()
    {
        string expanded = UixSplice.Expand(UixSpliceFixtures.Source, UixSpliceFixtures.Catalog);
        Assert.DoesNotContain("canvas {", expanded, StringComparison.Ordinal);
        Assert.Contains("Slider<float> as gain", expanded, StringComparison.Ordinal);
        Assert.Contains("as card_slot {", expanded, StringComparison.Ordinal);
        Assert.Contains("ui1_", expanded, StringComparison.Ordinal);
        Assert.Contains("ui2_", expanded, StringComparison.Ordinal);
    }

    [Fact]
    public void The_built_record_reads_back_to_itself_without_its_graph_which_the_reader_does_not_read()
    {
        var readBack = RecordEquality.ReadAndSaveAgain(UixSpliceFixtures.Save(WithoutGraph(UixSpliceFixtures.Source)).Tree!, UixSpliceFixtures.Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences.Take(6)) + "\n" + readBack.Text);
    }

    [Fact]
    public void A_graph_naming_an_id_no_ui_declares_is_refused_with_the_checkers_finding()
    {
        var outcome = UixSpliceFixtures.Save(UixSpliceFixtures.Source.Replace("@gain.Value", "@missing.Value"));
        Assert.True(outcome.Check.HasErrors);
        Assert.Null(outcome.Tree);
    }

    [Fact]
    public void A_ui_that_does_not_check_is_refused_by_the_save()
    {
        var refused = Assert.Throws<ObjectSaveException>(() => UixSpliceFixtures.Save(UixSpliceFixtures.Source.Replace("canvas {\n        panel as card", "canvas {\n        canvas {\n        }\n        panel as card")));
        Assert.Contains("ui block", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_that_does_not_parse_is_left_to_the_checker_to_report()
    {
        const string Broken = "object A { slot }";
        Assert.Equal(Broken, UixSplice.Expand(Broken, UixSpliceFixtures.Catalog));
        Assert.True(UixSpliceFixtures.Save(Broken).Check.HasErrors);
    }

    [Fact]
    public void A_source_with_no_ui_is_unchanged()
    {
        const string Plain = "object A {\n}\n";
        Assert.Equal(Plain, UixSplice.Expand(Plain, UixSpliceFixtures.Catalog));
    }
}
