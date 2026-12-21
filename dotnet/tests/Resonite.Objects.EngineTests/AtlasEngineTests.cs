#if ENGINE
using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;
using Resonite.Assets.Textures;
using Resonite.Objects.Atlas;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>An animated image saved as an atlas object shows the frame its timing says, at each clip time.</summary>
[Collection(OfflineEngineCollection.Name)]
public class AtlasEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 4;
    private const float Tolerance = 1e-6f;
    private static readonly TimeSpan ClipLoadTimeout = TimeSpan.FromSeconds(30);
    private readonly OfflineEngine _engine = fixture.Engine;

    public static TheoryData<string> Images() => [.. AtlasFixtures.Images];

    [Theory]
    [MemberData(nameof(Images))]
    public void The_always_playing_clock_shows_each_frame_over_its_own_delay(string image) =>
        Run(image, new AtlasObjectOptions(), (root, atlas, source) =>
        {
            var clock = root.GetComponentInChildren<Panner1D>();
            _engine.Modify(() => clock.Speed = 0f);
            foreach (double seconds in ShownMiddles(atlas))
            {
                _engine.Modify(() => clock.Position = (float)seconds);
                _engine.Frames(SettleFrames);
                AssertShows(root, atlas, source, FrameAt(atlas, seconds), seconds);
            }
        });

    [Theory]
    [MemberData(nameof(Images))]
    public void The_clip_shows_each_frame_over_its_own_delay(string image) =>
        Run(image, new AtlasObjectOptions { Timing = AtlasTiming.Clip }, (root, atlas, source) =>
        {
            var player = root.GetComponentInChildren<Animator>();
            Assert.True(_engine.FramesUntil(() => player.Clip.IsAssetAvailable && player.ClipLength > 0, ClipLoadTimeout), "the clip did not load");
            foreach (double seconds in ShownMiddles(atlas))
            {
                _engine.Modify(() =>
                {
                    player.Loop = false;
                    player.Position = (float)seconds;
                });
                _engine.Frames(SettleFrames);
                AssertShows(root, atlas, source, FrameAt(atlas, seconds), seconds);
            }
        });

    [Fact]
    public void The_ui_form_drives_its_ui_material()
    {
        string image = AtlasFixtures.Images[0];
        Run(image, new AtlasObjectOptions { Form = AtlasForm.Ui }, (root, atlas, source) =>
        {
            var clock = root.GetComponentInChildren<Panner1D>();
            Assert.IsType<UI_UnlitMaterial>(root.GetComponentInChildren<RawImage>().Material.Target);
            _engine.Modify(() => clock.Speed = 0f);
            double seconds = ShownMiddles(atlas).Last();
            _engine.Modify(() => clock.Position = (float)seconds);
            _engine.Frames(SettleFrames);
            AssertShows(root, atlas, source, FrameAt(atlas, seconds), seconds);
        });
    }

    private static IEnumerable<double> ShownMiddles(AnimationAtlas atlas) =>
        atlas.Timing.Frames.Where(frame => frame.Delay.Numerator != 0).Select(frame => frame.Start.Seconds + frame.Delay.Seconds / 2);

    // The frame whose delay holds the time, counted from the image's own timing and not from the object.
    private static int FrameAt(AnimationAtlas atlas, double seconds) =>
        atlas.Timing.Frames.Where(frame => frame.Delay.Numerator != 0).Last(frame => frame.Start.Seconds <= seconds).Index;

    private static void AssertShows(Slot root, AnimationAtlas atlas, AnimatedImage source, int frame, double seconds)
    {
        var region = MathX.AtlasElementUV(new int2(atlas.Columns, atlas.Rows), frame);
        var unlit = root.GetComponentInChildren<UnlitMaterial>();
        var ui = root.GetComponentInChildren<UI_UnlitMaterial>();
        (float2 scale, float2 offset) = unlit is not null ? (unlit.TextureScale.Value, unlit.TextureOffset.Value) : (ui!.TextureScale.Value, ui.TextureOffset.Value);
        Assert.True(MathX.Distance(region.Size, scale) <= Tolerance && MathX.Distance(region.Min, offset) <= Tolerance,
            $"at {seconds:0.####} s frame {frame} is cell {region.Min} of size {region.Size}, the material holds offset {offset} and scale {scale}");
        Assert.Equal(source.Frames[frame].Canvas.Samples, CropCell(atlas, offset, scale));
    }

    // The atlas pixels the material selects, with v counted from the bottom.
    private static byte[] CropCell(AnimationAtlas atlas, float2 offset, float2 scale)
    {
        PixelImage image = atlas.Image;
        int left = (int)MathX.Round(offset.x * image.Width), top = (int)MathX.Round((1f - offset.y - scale.y) * image.Height);
        int width = atlas.FrameWidth, height = atlas.FrameHeight, bytesPerPixel = image.Stride / image.Width;
        var cell = new byte[width * height * bytesPerPixel];
        for (int row = 0; row < height; row++)
            Array.Copy(image.Samples, (top + row) * image.Stride + left * bytesPerPixel, cell, row * width * bytesPerPixel, width * bytesPerPixel);
        return cell;
    }

    private void Run(string image, AtlasObjectOptions options, Action<Slot, AnimationAtlas, AnimatedImage> check)
    {
        var (result, package) = AtlasFixtures.Write(image, Profile, options);
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.ImportPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            check(root, result.Atlas, AtlasObjectWriter.ReadAnimation(AtlasFixtures.PathOf(image)));
            Assert.Equal(Array.Empty<string>(), _engine.SwallowedExceptions.Skip(swallowedBefore).ToArray());
            Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }
}
#endif
