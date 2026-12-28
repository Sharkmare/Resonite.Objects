#if ENGINE
using System.Reflection;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;

namespace Resonite.Objects.EngineTests;

/// <summary>The default fonts served from local files, and a text's width as Text.PrepareCompute lays it out.</summary>
internal static class UixFonts
{
    public const string Sample = "Resonite types 0123456789";
    private const float SampleSize = 32f;
    private const int FontLoadMaxFrames = 2000;
    private const int FontLoadSleepMilliseconds = 5;

    public static string Directory => typeof(UixFonts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "FontDir").Value!;

    public static Slot ReferenceText(World world, string content)
    {
        var canvas = world.RootSlot.AddSlot("Reference Text");
        var ui = new UIBuilder(canvas, 800f, 600f, 0.001f);
        ui.Text((LocaleString)content, SampleSize, bestFit: false);
        return canvas;
    }

    // Only the cloud serves resdb fonts, so each StaticFont with a local file is pointed at the LocalDB.
    public static void Serve(OfflineEngine engine, string directory)
    {
        var filesByHash = System.IO.Directory.EnumerateFiles(directory)
            .Where(file => file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(file => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))));
        var served = new List<(StaticFont Font, Uri Local)>();
        foreach (var font in engine.World.RootSlot.GetComponentsInChildren<StaticFont>())
            if (font.URL.Value is { } url && filesByHash.TryGetValue(Path.GetFileNameWithoutExtension(url.AbsolutePath.TrimStart('/')), out string? file))
                served.Add((font, engine.Engine.LocalDB.ImportLocalAssetAsync(file, FrooxEngine.Store.LocalDB.ImportLocation.Copy).GetAwaiter().GetResult()));
        engine.Modify(() => served.ForEach(entry => entry.Font.URL.Value = entry.Local));
        for (int frame = 0; frame < FontLoadMaxFrames && served.Any(entry => entry.Font.Asset?.Data == null); frame++)
        {
            engine.Frame();
            Thread.Sleep(FontLoadSleepMilliseconds);
        }
        Assert.All(served, entry => Assert.True(entry.Font.Asset?.Data != null, $"{entry.Font.URL.Value} did not load"));
    }

    public static float Advance(FrooxEngine.UIX.Text text)
    {
        using var manager = new TextRenderManager();
        manager.FontAssetSet = text.Font.Asset?.Sets ?? throw new InvalidOperationException("the text's font has no asset");
        manager.String = text.Content.Value;
        manager.Size = SampleSize;
        manager.PrepareCycle();
        manager.MarkFontChanged();
        manager.Preprocess();
        manager.RunLayout(out _);
        return manager.CurrentRenderTree?.LastLayoutWidth ?? 0f;
    }
}
#endif
