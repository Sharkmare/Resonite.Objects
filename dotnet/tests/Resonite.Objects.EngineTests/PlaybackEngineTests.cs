#if ENGINE
using Elements.Core;
using FrooxEngine;
using Resonite.Objects.Reading;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;

namespace Resonite.Objects.EngineTests;

/// <summary>An Animator saved with its playback loads in that state: playing ones move with world time, stopped ones hold.</summary>
[Collection(OfflineEngineCollection.Name)]
public class PlaybackEngineTests(OfflineEngineFixture fixture)
{
    private const int SampleFrames = 30;
    private const double FrameSeconds = 1.0 / 60.0;
    private const double Tolerance = 1e-3;
    private const double SavedPosition = 2.0;
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private readonly OfflineEngine _engine = fixture.Engine;

    // The ramp's value is its time, so the driven field is the position the Animator played to.
    [Fact]
    public void An_animator_saved_playing_loads_playing()
    {
        var (first, second, playing) = Imported(PlaybackFixtures.PlayingFromTwo, Sample);
        Assert.True(playing, "the Animator loaded stopped");
        Assert.True(first > SavedPosition, $"the clip stands at {first}, not past the saved {SavedPosition}");
        Assert.Equal(SampleFrames * FrameSeconds, second - first, Tolerance);
    }

    [Fact]
    public void An_animator_saved_stopped_holds_its_position()
    {
        var (first, second, playing) = Imported(PlaybackFixtures.StoppedAtTwo, Sample);
        Assert.False(playing);
        Assert.Equal(SavedPosition, first, Tolerance);
        Assert.Equal(first, second);
    }

    [Fact]
    public void A_written_playback_saves_as_the_playback_the_engine_sets()
    {
        var engineSet = Imported(null, root =>
        {
            _engine.Modify(() => PlaybackProbe.SetStoppedAtTwo(root));
            _engine.Frame();
            return Saved(root);
        });
        var written = Imported(PlaybackFixtures.StoppedAtTwo, Saved);
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(engineSet, written));
    }

    // The control: a playback stopped elsewhere is a different save.
    [Fact]
    public void A_playback_at_another_position_is_a_different_save()
    {
        var engineSet = Imported(null, root =>
        {
            _engine.Modify(() => PlaybackProbe.SetStoppedAtTwo(root));
            _engine.Frame();
            return Saved(root);
        });
        var written = Imported(PlaybackFixtures.StoppedAtTwo.Replace("Position = 2", "Position = 3"), Saved);
        Assert.NotEmpty(RecordEquality.Differences(engineSet, written));
    }

    private (double First, double Second, bool Playing) Sample(object root)
    {
        double first = PlaybackProbe.Driven(root);
        _engine.Frames(SampleFrames);
        return (first, PlaybackProbe.Driven(root), PlaybackProbe.IsPlaying(root));
    }

    private T Imported<T>(string? playback, Func<object, T> observe)
    {
        string package = SaveTestSupport.TempPath(Resonite.Objects.Saving.ObjectSaver.PackageExtension);
        PlaybackFixtures.WritePackage(package, playback);
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        object root = _engine.ImportPackage(package);
        try
        {
            Assert.True(_engine.FramesUntil(() => PlaybackProbe.ClipLoaded(root, PlaybackFixtures.ClipSeconds), ClipLoadTimeout),
                "the Animator's clip did not load from the package");
            _engine.Frame();
            var observed = observe(root);
            Assert.Equal(Array.Empty<string>(), _engine.SwallowedExceptions.Skip(swallowedBefore).ToArray());
            return observed;
        }
        finally
        {
            _engine.Modify(() => PlaybackProbe.Destroy(root));
            _engine.Frame();
            File.Delete(package);
        }
    }

    private AssetsTree Saved(object root)
    {
        string saved = SaveTestSupport.TempPath(".brson");
        try
        {
            _engine.Modify(() => PlaybackProbe.Save(root, saved));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

// Engine types kept out of the test class, which xUnit reflects over before the engine's resolvers run.
internal static class PlaybackProbe
{
    private static Animator Animator(object root) => ((Slot)root).GetComponent<Animator>();

    public static bool ClipLoaded(object root, float seconds) => Animator(root) is { } animator && animator.Clip.IsAssetAvailable && animator.ClipLength == seconds;

    // StoppedAtTwo through Animator's own properties; the position takes only once the clip's length is known.
    public static void SetStoppedAtTwo(object root)
    {
        var animator = Animator(root);
        animator.Loop = true;
        animator.Speed = 0.5f;
        animator.Position = 2f;
    }

    public static double Driven(object root) => ((Slot)root).GetComponent<ValueField<float>>().Value.Value;

    public static bool IsPlaying(object root) => Animator(root).IsPlaying;

    public static void Save(object root, string path) =>
        DataTreeConverter.Save(((Slot)root).SaveObject(DependencyHandling.BreakAll).Root, path, DataTreeConverter.Compression.Brotli);

    public static void Destroy(object root) => ((Slot)root).Destroy();
}
#endif
