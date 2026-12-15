using Resonite.Assets.DataTrees;

namespace Resonite.Objects.Tests;

/// <summary>A SyncPlayback in the shape SyncPlayback.InternalSave gives it.</summary>
public class PlaybackRecordWriterTests
{
    private static DataTreeDictionary Playback(string playback)
    {
        var outcome = PlaybackFixtures.Save(playback);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        var animator = SaveTestSupport.ComponentData(SaveTestSupport.Object(outcome.Tree!)).Single(component => component.Children.ContainsKey("_playback"));
        return SaveTestSupport.FieldData(animator, "_playback").Dict();
    }

    private static object? Value(DataTreeDictionary playback, string part) => ((DataTreeValue)playback[part]).Value;

    [Fact]
    public void A_playback_saves_its_parts_with_the_position_as_raw_position()
    {
        var playback = Playback(PlaybackFixtures.StoppedAtTwo);
        Assert.Equal(["Play", "Loop", "RawPosition", "Speed", "MaxError", "MaxDeviation"], playback.Children.Keys);
        Assert.Equal(false, Value(playback, "Play"));
        Assert.Equal(true, Value(playback, "Loop"));
        Assert.Equal(2.0, Value(playback, "RawPosition"));
        Assert.Equal(0.5, Value(playback, "Speed"));
        Assert.Equal(5.0, Value(playback, "MaxError"));
        Assert.Equal(5.0, Value(playback, "MaxDeviation"));
    }

    // InternalLoad reads Play, Loop, RawPosition and Speed with no default, so the parts left out are still written.
    [Fact]
    public void A_part_left_out_is_written_as_a_new_playback_holds_it()
    {
        var playback = Playback("{ Play = true }");
        Assert.Equal(true, Value(playback, "Play"));
        Assert.Equal(false, Value(playback, "Loop"));
        Assert.Equal(0.0, Value(playback, "RawPosition"));
        Assert.Equal(1.0, Value(playback, "Speed"));
    }
}
