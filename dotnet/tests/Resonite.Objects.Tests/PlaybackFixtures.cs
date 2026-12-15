using Resonite.Assets.Animations;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>An Animator playing a ramp clip into a field, the clip's value at each time being that time.</summary>
internal static class PlaybackFixtures
{
    public const string ObjectName = "Playing Ramp";
    public const float ClipSeconds = 10f;
    public const string StoppedAtTwo = "{ Play = false; Loop = true; Position = 2; Speed = 0.5 }";
    public const string PlayingFromTwo = "{ Play = true; Loop = true; Position = 2; Speed = 1 }";

    public static Catalog Catalog { get; } = Catalog.Load(Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "playback-catalog.json"));

    public static string Text(string clipUrl, string? playback) => $$"""
        object "{{ObjectName}}" as ramp {
          ValueField<float> as value
          StaticAnimationProvider as clip { URL = "{{clipUrl}}" }
          Animator as animator { Clip = @clip; Fields = [@value.Value]{{(playback is null ? "" : "; _playback = " + playback)}} }
        }
        """;

    public static SaveOutcome Save(string? playback) => ObjectSaver.Build(Text("packdb:///ramp.animx", playback), Catalog, SaveTestSupport.Profile);

    // The object as a package holding the clip, for the engine to import.
    public static void WritePackage(string path, string? playback)
    {
        using var package = ResonitePackageWriter.Create(path);
        string url = PackageLayout.AssetUrl(package.WriteAsset(AnimXFormat.ToArray(Ramp())));
        var outcome = ObjectSaver.Build(Text(url, playback), Catalog, SaveTestSupport.Profile);
        if (outcome.Check.HasErrors)
            throw new InvalidOperationException(string.Join("\n", outcome.Check.Findings));
        package.WriteMainObject(outcome.Tree!, ObjectName);
    }

    private static Animation Ramp()
    {
        var track = new CurveTrack<float> { Node = "Ramp", Property = "Value", SharedInterpolation = KeyframeInterpolation.Linear };
        track.Insert(0f, 0f);
        track.Insert(ClipSeconds, ClipSeconds);
        var clip = new Animation { Name = "Ramp", GlobalDuration = ClipSeconds };
        clip.Tracks.Add(track);
        return clip;
    }
}
