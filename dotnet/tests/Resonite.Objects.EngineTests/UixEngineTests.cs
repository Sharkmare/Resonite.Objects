#if ENGINE
using System.Reflection;
using System.Text.Json.Nodes;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using Resonite.Objects.Uix;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;

namespace Resonite.Objects.EngineTests;

/// <summary>A UI saved from its spec is the UI the engine's own UIBuilder makes from it, and the engine lays it out as the spec says.</summary>
[Collection(OfflineEngineCollection.Name)]
public class UixEngineTests(OfflineEngineFixture fixture)
{
    // Saved before any update runs: a driven field (the canvas collider's size, a billboard's rotation) holds what its
    // driver last wrote, which depends on when a copy was made, not on what was written.
    private const int SavedBeforeUpdates = 0;
    private const int LayoutFrames = 5;
    private const float Tolerance = 0.01f;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void The_panel_saved_from_its_spec_saves_as_the_panel_UIBuilder_makes()
    {
        var document = UixFixtures.Panel();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    [Fact]
    public void The_rows_saved_from_their_spec_save_as_the_rows_UIBuilder_makes()
    {
        var document = UixFixtures.Rows();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    // The control: a spec that differs in one spacing is a different UI.
    [Fact]
    public void A_panel_with_another_spacing_is_a_different_UI()
    {
        var engineBuilt = EngineBuilt(UixFixtures.Panel());
        var changed = UixFixtures.Parse(File.ReadAllText(UixFixtures.PanelPath).Replace("\"spacing\": 10", "\"spacing\": 11"));
        Assert.NotEmpty(RecordEquality.Differences(engineBuilt, Written(changed)));
    }

    // Loaded and laid out, each row is inset by the stack's padding on its own side, its preferred height, one spacing apart.
    [Fact]
    public void The_rows_lay_out_at_the_sizes_the_spec_gives()
    {
        var rows = Loaded(UixFixtures.Save(UixFixtures.Rows()), LayoutFrames, UixLayout.RowRects);
        float width = UixFixtures.RowsCanvasWidth - UixFixtures.RowsPaddingLeft - UixFixtures.RowsPaddingRight;
        Assert.Equal(UixFixtures.RowHeights.Length, rows.Count);
        for (int index = 0; index < rows.Count; index++)
        {
            Assert.True(Math.Abs(rows[index].Width - width) < Tolerance, $"row {index} is {rows[index].Width} wide");
            Assert.True(Math.Abs(rows[index].Left - UixFixtures.RowsPaddingLeft) < Tolerance, $"row {index} starts {rows[index].Left} from the left");
            Assert.True(Math.Abs(rows[index].Height - UixFixtures.RowHeights[index]) < Tolerance, $"row {index} is {rows[index].Height} high");
            if (index > 0)
            {
                float gap = rows[index - 1].Bottom - rows[index].Top;
                Assert.True(Math.Abs(gap - UixFixtures.RowsSpacing) < Tolerance, $"rows {index - 1} and {index} are {gap} apart");
            }
        }
        // A local rect is measured from its parent's bottom left corner, and the stack fills the canvas.
        float topGap = UixFixtures.RowsCanvasHeight - rows[0].Top;
        Assert.True(Math.Abs(topGap - UixFixtures.RowsPaddingTop) < Tolerance, $"the first row starts {topGap} below the top");
    }

#if FONTS
    // A text of the loaded object lays out with its own font chain exactly as a text UIBuilder makes with the world's default font.
    [Fact]
    public void The_loaded_text_has_its_own_font_and_lays_out_as_the_world_default()
    {
        string package = Path.Combine(Path.GetTempPath(), $"uix_font_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(UixFixtures.Save(UixFixtures.Rows()).Tree, UixFixtures.Rows().Name, package);
        Slot? loaded = null, reference = null;
        try
        {
            loaded = _engine.LoadPackage(package);
            _engine.Modify(() => reference = UixFonts.ReferenceText(_engine.World, UixFonts.Sample));
            var text = loaded.GetComponentInChildren<FrooxEngine.UIX.Text>();
            _engine.Modify(() => text.Content.Value = UixFonts.Sample);
            UixFonts.Serve(_engine, UixFonts.Directory);
            _engine.Frames(LayoutFrames);

            Assert.NotNull(text.Font.Target);
            Assert.True(((Component)text.Font.Target).Slot.IsChildOf(loaded), "the text's font is not part of the object");
            Assert.DoesNotContain(_engine.World.RootSlot.Children, slot => slot.Name.EndsWith(" - Assets", StringComparison.Ordinal));
            float own = UixFonts.Advance(text), engineDefault = UixFonts.Advance(reference!.GetComponentInChildren<FrooxEngine.UIX.Text>());
            Assert.True(own > 0f, "the loaded text measured to nothing");
            Assert.True(Math.Abs(own - engineDefault) < Tolerance, $"the loaded text advances {own}, the world default {engineDefault}");
        }
        finally
        {
            if (loaded is not null)
                _engine.Remove(loaded);
            if (reference is not null)
                _engine.Remove(reference);
            File.Delete(package);
        }
    }
#else
    [Fact(Skip = "RESONITE_FONT_DIR names no folder; unset it to use fixtures/fonts, or point it at a folder of the default fonts, and rebuild.")]
    public void The_loaded_text_has_its_own_font_and_lays_out_as_the_world_default() { }
#endif

    private AssetsTree Written(UixDocument document) => Loaded(UixFixtures.Save(document), SavedBeforeUpdates, Saved);

    private AssetsTree EngineBuilt(UixDocument document)
    {
        Slot? root = null;
        try
        {
            _engine.Modify(() => root = UixEngineTwin.Build(_engine.World, document));
            return Saved(root!);
        }
        finally
        {
            if (root is not null)
                _engine.Remove(root);
        }
    }

    private T Loaded<T>(UixResult result, int frames, Func<Slot, T> observe)
    {
        string package = Path.Combine(Path.GetTempPath(), $"uix_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(result.Tree, "UIX", package);
        Slot? root = null;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Frames(frames);
            return observe(root);
        }
        finally
        {
            if (root is not null)
                _engine.Remove(root);
            File.Delete(package);
        }
    }

    private AssetsTree Saved(Slot root)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"uix_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Modify(() => DataTreeConverter.Save(root.SaveObject(DependencyHandling.BreakAll).Root, saved, DataTreeConverter.Compression.Brotli));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

/// <summary>The default fonts served from local files, and a text's laid-out width as Text.PrepareCompute lays it out.</summary>
internal static class UixFonts
{
    public const string Sample = "Silvally types 0123456789";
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

    // resdb fonts only the cloud serves: each StaticFont whose URL hash names a file here is imported into the LocalDB and pointed at it.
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

internal readonly record struct RowRect(float Left, float Width, float Height, float Top, float Bottom);

internal static class UixLayout
{
    // The rows are the stack's children, in order; spec ids name them only in the text.
    public static List<RowRect> RowRects(Slot root) => root.GetComponentInChildren<VerticalLayout>().Slot.Children
        .Select(slot => slot.GetComponent<RectTransform>().LocalComputeRect)
        .Select(rect => new RowRect(rect.xmin, rect.width, rect.height, rect.ymax, rect.ymin))
        .ToList();
}

// The writer's two choices are stated here in engine terms: the backstop only when asked, the text assets in the holder.
/// <summary>A UI spec built with the engine's own UIBuilder, element by element as buildUIX builds it.</summary>
internal static class UixEngineTwin
{
    private static readonly MethodInfo InitializeDefaultFont = typeof(TextRenderHelper).GetMethod("InitializeDefaultFont", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("TextRenderHelper has no InitializeDefaultFont");

    public static Slot Build(World world, UixDocument document) => new Builder(world, document).Run();

    private sealed class Builder(World world, UixDocument document)
    {
        private readonly Dictionary<string, FontChain> _fonts = new(StringComparer.Ordinal);
        private Slot _canvas = null!;
        private Slot? _holder;
        private FontChain? _defaultFont;
        private bool _fallbackFonts = true;
        private UI_TextUnlitMaterial? _material;

        public Slot Run()
        {
            var spec = document.Root;
            var size = spec.Prop("size") is { } sizeNode ? F2(UixValues.Float2(sizeNode, "")) : new float2(UixWriter.DefaultCanvasWidth, UixWriter.DefaultCanvasHeight);
            float scale = spec.Prop("scale") is { } scaleNode ? UixValues.Number(scaleNode, "") : UixWriter.DefaultCanvasScale;
            _canvas = world.RootSlot.AddSlot(document.Name);
            var ui = new UIBuilder(_canvas, size.x, size.y, scale);
            if (document.RadiantStyle)
                RadiantUI_Constants.SetupDefaultStyle(ui);
            ui.Style.MinHeight = UixWriter.DefaultMinHeight;
            if (spec.Style is { } style)
                Style(ui, style);

            if (spec.Prop("fallbackFonts") is { } fallback)
                _fallbackFonts = UixValues.Bool(fallback, "");
            bool grabbable = spec.Prop("grabbable") is { } grab && UixValues.Bool(grab, "");
            if (spec.Prop("collider") is { } collider ? UixValues.Bool(collider, "") : grabbable)
                _canvas.AttachComponent<BoxCollider>().Size.Value = new float3(size.x, size.y, UixWriter.CanvasColliderDepth);
            if (grabbable)
                _canvas.AttachComponent<Grabbable>().Scalable.Value = true;
            if (spec.Prop("billboard") is { } billboard && UixValues.Bool(billboard, ""))
            {
                var look = _canvas.AttachComponent<LookAtUser>();
                look.TargetAtLocalUser.Value = true;
                look.Invert.Value = true;
            }
            if (spec.Prop("backstop") is { } backstop && backstop.GetValueKind() != System.Text.Json.JsonValueKind.False)
                Backstop(backstop, size);
            if (spec.Prop("title") is { } title)
            {
                float height = spec.Prop("titleHeight") is { } heightNode ? UixValues.Number(heightNode, "") : UixWriter.DefaultTitleHeight;
                ui.HorizontalHeader(height, out var header, out var content);
                ui.NestInto(header);
                ui.Panel(RadiantUI_Constants.HEADER);
                FinishText(ui.Text((LocaleString)UixValues.String(title, "")));
                ui.NestOut();
                ui.NestOut();
                ui.NestInto(content);
            }

            foreach (var child in spec.Children)
                Element(ui, child);
            return _canvas;
        }

        private void Backstop(JsonNode backstop, float2 size)
        {
            var color = UixWriter.DefaultBackstopColor;
            float depth = UixWriter.DefaultBackstopDepth;
            if (backstop is JsonObject settings)
            {
                if (settings["color"] is { } colorNode)
                    color = UixValues.Color(colorNode, "");
                if (settings["depth"] is { } depthNode)
                    depth = UixValues.Number(depthNode, "");
            }
            else if (backstop.GetValueKind() != System.Text.Json.JsonValueKind.True)
            {
                color = UixValues.Color(backstop, "");
            }
            var back = _canvas.AddSlot("Backstop");
            back.LocalPosition = new float3(0f, 0f, depth * 0.5f + 0.5f);
            var mesh = back.AttachComponent<BoxMesh>();
            mesh.Size.Value = new float3(size.x, size.y, depth);
            var material = back.AttachComponent<PBS_Metallic>();
            material.AlbedoColor.Value = X(color);
            material.Metallic.Value = 0f;
            material.Smoothness.Value = UixWriter.BackstopSmoothness;
            var renderer = back.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Materials.Add(material);
        }

        private void Element(UIBuilder ui, UixElement element)
        {
            ui.PushStyle();
            var before = new[] { ui.Style.MinWidth, ui.Style.MinHeight, ui.Style.PreferredWidth, ui.Style.PreferredHeight, ui.Style.FlexibleWidth, ui.Style.FlexibleHeight };
            if (element.Style is { } style)
                Style(ui, style);
            if (UixSpec.IsContainer(element.Type))
            {
                var outerRoot = ui.Root;
                Finish(element, Container(ui, element));
                (ui.Style.MinWidth, ui.Style.MinHeight, ui.Style.PreferredWidth, ui.Style.PreferredHeight, ui.Style.FlexibleWidth, ui.Style.FlexibleHeight) =
                    (before[0], before[1], before[2], before[3], before[4], before[5]);
                foreach (var child in element.Children)
                    Element(ui, child);
                while (!ui.IsAtRoot && ui.Root != outerRoot)
                    ui.NestOut();
            }
            else
            {
                Finish(element, Leaf(ui, element));
            }
            ui.PopStyle();
        }

        private Slot Container(UIBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "panel":
                {
                    var image = ui.Panel(element.Prop("color") is { } color ? Color(color) : RadiantUI_Constants.BG_COLOR);
                    if (element.Prop("sprite") is { } sprite)
                    {
                        image.Sprite.Target = Sprite(sprite, image.Slot);
                        image.NineSliceSizing.Value = NineSlice(element);
                    }
                    return image.Slot;
                }
                case "overlay":
                    return ui.OverlappingLayout(Pad(element).Top, Pad(element).Right, Pad(element).Bottom, Pad(element).Left, ChildAlignment(element)).Slot;
                case "vstack" or "hstack":
                {
                    float spacing = element.Prop("spacing") is { } spacingNode ? UixValues.Number(spacingNode, "") : 0f;
                    var padding = Pad(element);
                    HorizontalOrVertical layout = element.Type == "vstack"
                        ? new(ui.VerticalLayout(spacing, padding.Top, padding.Right, padding.Bottom, padding.Left, ChildAlignment(element)))
                        : new(ui.HorizontalLayout(spacing, padding.Top, padding.Right, padding.Bottom, padding.Left, ChildAlignment(element)));
                    if (element.Prop("forceExpandWidth") is { } width)
                        layout.ForceExpandWidth.Value = UixValues.Bool(width, "");
                    if (element.Prop("forceExpandHeight") is { } height)
                        layout.ForceExpandHeight.Value = UixValues.Bool(height, "");
                    return layout.Slot;
                }
                case "grid":
                {
                    var cell = element.Prop("cellSize") is { } cellNode ? F2(UixValues.Float2(cellNode, "")) : new float2(64f, 64f);
                    var spacing = element.Prop("spacing") is { } spacingNode ? F2(UixValues.Float2(spacingNode, "")) : float2.Zero;
                    return ui.GridLayout(in cell, in spacing, ChildAlignment(element) ?? Alignment.MiddleCenter).Slot;
                }
                case "scroll":
                {
                    string fit = element.Prop("fit") is { } fitNode ? UixValues.String(fitNode, "").ToLowerInvariant() : "vertical";
                    var scroll = ui.ScrollArea(element.Prop("alignment") is { } align ? Align(align) : null);
                    if (fit != "none")
                    {
                        var fitter = ui.Root.AttachComponent<ContentSizeFitter>();
                        fitter.VerticalFit.Value = fit is "vertical" or "both" ? SizeFit.PreferredSize : SizeFit.Disabled;
                        fitter.HorizontalFit.Value = fit is "horizontal" or "both" ? SizeFit.PreferredSize : SizeFit.Disabled;
                    }
                    if (element.Prop("lockIn") is not { } lockIn || UixValues.Bool(lockIn, ""))
                        ui.Style.RequireLockInToPress = true;
                    return scroll.Slot.Parent;
                }
                default:
                    throw new InvalidOperationException(element.Type);
            }
        }

        private Slot Leaf(UIBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "spacer":
                {
                    var rect = ui.Spacer(element.Prop("size") is { } sizeNode ? UixValues.Number(sizeNode, "") : UixWriter.DefaultSpacerSize);
                    if (ui.Style.FlexibleWidth >= 0f || ui.Style.FlexibleHeight >= 0f)
                    {
                        var layoutElement = rect.Slot.GetComponent<LayoutElement>() ?? rect.Slot.AttachComponent<LayoutElement>();
                        if (ui.Style.FlexibleWidth >= 0f)
                            layoutElement.FlexibleWidth.Value = ui.Style.FlexibleWidth;
                        if (ui.Style.FlexibleHeight >= 0f)
                            layoutElement.FlexibleHeight.Value = ui.Style.FlexibleHeight;
                    }
                    return rect.Slot;
                }
                case "text":
                {
                    string content = element.Prop("content") is { } contentNode ? UixValues.String(contentNode, "") : "";
                    bool autoSize = element.Prop("autoSize") is { } autoNode && UixValues.Bool(autoNode, "");
                    var text = element.Prop("fontSize") is { } sizeNode
                        ? ui.Text((LocaleString)content, UixValues.Number(sizeNode, ""), bestFit: autoSize)
                        : ui.Text((LocaleString)content, bestFit: !element.Has("autoSize") || autoSize);
                    if (element.Prop("align") is { } align)
                        text.Align = Align(align);
                    if (element.Prop("color") is { } color)
                        text.Color.Value = Color(color);
                    if (element.Prop("richText") is { } rich)
                        text.ParseRichText.Value = UixValues.Bool(rich, "");
                    if (element.Prop("nullContent") is { } nullContent)
                        text.NullContent.Value = UixValues.String(nullContent, "");
                    if (element.Prop("font") is { } font)
                        text.Font.Target = Font(UixValues.String(font, ""));
                    FinishText(text);
                    return text.Slot;
                }
                case "image":
                {
                    var color = element.Prop("color") is { } colorNode ? Color(colorNode) : colorX.White;
                    var image = element.Prop("url") is { } url ? ui.Image(new Uri(UixValues.String(url, "")), color) : ui.Image(in color);
                    if (element.Prop("preserveAspect") is { } preserve)
                        image.PreserveAspect.Value = UixValues.Bool(preserve, "");
                    if (element.Prop("sprite") is { } sprite)
                    {
                        image.Sprite.Target = Sprite(sprite, image.Slot);
                        image.NineSliceSizing.Value = NineSlice(element);
                    }
                    else if (element.Has("nineSlice"))
                    {
                        image.NineSliceSizing.Value = NineSlice(element);
                    }
                    if (element.Prop("interactionTarget") is { } target)
                        image.InteractionTarget.Value = UixValues.Bool(target, "");
                    if (element.Prop("flipHorizontal") is { } flipHorizontal)
                        image.FlipHorizontally.Value = UixValues.Bool(flipHorizontal, "");
                    if (element.Prop("flipVertical") is { } flipVertical)
                        image.FlipVertically.Value = UixValues.Bool(flipVertical, "");
                    return image.Slot;
                }
                case "rawImage":
                {
                    var color = element.Prop("color") is { } colorNode ? Color(colorNode) : colorX.White;
                    bool preserve = element.Prop("preserveAspect") is { } preserveNode && UixValues.Bool(preserveNode, "");
                    var raw = ui.RawImage(null!, color, preserve);
                    raw.Tint.Value = color;
                    if (element.Prop("url") is { } url)
                    {
                        var texture = raw.Slot.AttachComponent<StaticTexture2D>();
                        texture.URL.Value = new Uri(UixValues.String(url, ""));
                        raw.Texture.Target = texture;
                        if (element.Prop("filterMode") is { } filter)
                            texture.FilterMode.Value = Enum.Parse<Renderite.Shared.TextureFilterMode>(UixValues.String(filter, ""), ignoreCase: true);
                    }
                    if (element.Prop("interactionTarget") is { } target)
                        raw.InteractionTarget.Value = UixValues.Bool(target, "");
                    return raw.Slot;
                }
                default:
                    throw new InvalidOperationException(element.Type);
            }
        }

        private void FinishText(FrooxEngine.UIX.Text text)
        {
            if (_material is null)
            {
                _material = Holder().AttachComponent<UI_TextUnlitMaterial>();
                _material.Sidedness.Value = Sidedness.Front;
            }
            text.Material.Target = _material;
            if (text.Font.Target == world.GetDefaultFont())
            {
                if (_defaultFont is null)
                {
                    _defaultFont = Holder().AttachComponent<FontChain>();
                    if (_fallbackFonts)
                        InitializeDefaultFont.Invoke(null, [_defaultFont]);
                    else
                        _defaultFont.MainFont.Target = Holder().AttachFont(OfficialAssets.Graphics.Fonts.Poppins.Poppins_Medium);
                }
                text.Font.Target = _defaultFont;
            }
        }

        private FontChain Font(string url)
        {
            if (_fonts.TryGetValue(url, out var chain))
                return chain;
            var font = Holder().AttachComponent<StaticFont>();
            font.URL.Value = new Uri(url);
            chain = Holder().AttachComponent<FontChain>();
            chain.MainFont.Target = font;
            return _fonts[url] = chain;
        }

        private Slot Holder() => _holder ??= _canvas.AddSlot(UixWriter.AssetHolderName);

        private static IAssetProvider<Sprite> Sprite(JsonNode sprite, Slot holder)
        {
            string url = sprite is JsonObject spec ? UixValues.String(spec["url"], "") : UixValues.String(sprite, "");
            var texture = holder.AttachComponent<StaticTexture2D>();
            texture.URL.Value = new Uri(url);
            var provider = holder.AttachComponent<SpriteProvider>();
            provider.Texture.Target = texture;
            if (sprite is JsonObject settings)
            {
                if (settings["filterMode"] is { } filter)
                    texture.FilterMode.Value = Enum.Parse<Renderite.Shared.TextureFilterMode>(UixValues.String(filter, ""), ignoreCase: true);
                if (settings["borders"] is { } borders)
                {
                    var value = UixValues.Float4(borders, "");
                    provider.Borders.Value = new float4(value.X, value.Y, value.Z, value.W);
                }
                if (settings["scale"] is { } scale)
                    provider.Scale.Value = UixValues.Number(scale, "");
                if (settings["fixedSize"] is { } fixedSize)
                    provider.FixedSize.Value = UixValues.Number(fixedSize, "");
            }
            return provider;
        }

        private void Style(UIBuilder ui, JsonObject style)
        {
            foreach (var (key, value) in style)
            {
                var st = ui.Style;
                switch (key.ToLowerInvariant())
                {
                    case "minwidth": st.MinWidth = UixValues.Number(value, ""); break;
                    case "minheight": st.MinHeight = UixValues.Number(value, ""); break;
                    case "preferredwidth": st.PreferredWidth = UixValues.Number(value, ""); break;
                    case "preferredheight": st.PreferredHeight = UixValues.Number(value, ""); break;
                    case "flexiblewidth": st.FlexibleWidth = UixValues.Number(value, ""); break;
                    case "flexibleheight": st.FlexibleHeight = UixValues.Number(value, ""); break;
                    case "width": st.Width = UixValues.Number(value, ""); break;
                    case "height": st.Height = UixValues.Number(value, ""); break;
                    case "forceexpandwidth": st.ForceExpandWidth = UixValues.Bool(value, ""); break;
                    case "forceexpandheight": st.ForceExpandHeight = UixValues.Bool(value, ""); break;
                    case "textcolor": st.TextColor = Color(value!); break;
                    case "buttoncolor": st.ButtonColor = Color(value!); break;
                    case "sliderfillcolor": st.SliderFillColor = Color(value!); break;
                    case "highlightcolor": st.HighlightColor = Color(value!); break;
                    case "textalignment": st.TextAlignment = Align(value!); break;
                    case "childalignment": st.ChildAlignment = Align(value!); break;
                    case "buttontextalignment": st.ButtonTextAlignment = Align(value!); break;
                    case "textautosizemin": st.TextAutoSizeMin = UixValues.Number(value, ""); break;
                    case "textautosizemax": st.TextAutoSizeMax = UixValues.Number(value, ""); break;
                    case "textlineheight": st.TextLineHeight = UixValues.Number(value, ""); break;
                    case "buttontextpadding": st.ButtonTextPadding = UixValues.Number(value, ""); break;
                    case "buttoniconpadding": st.ButtonIconPadding = UixValues.Number(value, ""); break;
                    case "requirelockin": st.RequireLockInToPress = UixValues.Bool(value, ""); break;
                    case "nineslice": st.NineSliceSizing = Enum.Parse<NineSliceSizing>(UixValues.String(value, ""), ignoreCase: true); break;
                    case "buttonspritecolor": st.ButtonSpriteColor = Color(value!); break;
                    case "font": st.Font = Font(UixValues.String(value, "")); break;
                    default: throw new InvalidOperationException(key);
                }
            }
        }

        private static void Finish(UixElement element, Slot slot)
        {
            if (element.Prop("name") is { } name)
                slot.Name = UixValues.String(name, "");
            if (element.Prop("active") is { } active)
                slot.ActiveSelf = UixValues.Bool(active, "");
            if (slot.GetComponent<RectTransform>() is { } rect)
            {
                if (element.Prop("anchorMin") is { } anchorMin) rect.AnchorMin.Value = F2(UixValues.Float2(anchorMin, ""));
                if (element.Prop("anchorMax") is { } anchorMax) rect.AnchorMax.Value = F2(UixValues.Float2(anchorMax, ""));
                if (element.Prop("offsetMin") is { } offsetMin) rect.OffsetMin.Value = F2(UixValues.Float2(offsetMin, ""));
                if (element.Prop("offsetMax") is { } offsetMax) rect.OffsetMax.Value = F2(UixValues.Float2(offsetMax, ""));
                if (element.Prop("pivot") is { } pivot) rect.Pivot.Value = F2(UixValues.Float2(pivot, ""));
            }
            if (element.Prop("ignoreLayout") is { } ignore && UixValues.Bool(ignore, ""))
                slot.GetComponentOrAttach<IgnoreLayout>();
            if (element.Prop("fitContent") is { } fit)
            {
                string mode = UixValues.String(fit, "").ToLowerInvariant();
                var fitter = slot.GetComponentOrAttach<ContentSizeFitter>();
                fitter.HorizontalFit.Value = mode is "horizontal" or "both" ? SizeFit.PreferredSize : SizeFit.Disabled;
                fitter.VerticalFit.Value = mode is "vertical" or "both" ? SizeFit.PreferredSize : SizeFit.Disabled;
            }
        }

        private static UiPadding Pad(UixElement element) => element.Prop("padding") is { } node ? UixValues.Padding(node, "") : UiPadding.None;

        private static Alignment? ChildAlignment(UixElement element) => element.Prop("childAlignment") is { } node ? Align(node) : null;

        private static NineSliceSizing NineSlice(UixElement element) =>
            element.Prop("nineSlice") is { } node ? Enum.Parse<NineSliceSizing>(UixValues.String(node, ""), ignoreCase: true) : NineSliceSizing.FixedSize;

        private static Alignment Align(JsonNode node) => Enum.Parse<Alignment>(UixValues.String(node, ""), ignoreCase: true);

        // Hex and named colours come from the engine's own parser and RadiantUI_Constants, not from the writer's table.
        private static colorX Color(JsonNode node)
        {
            if (node.GetValueKind() == System.Text.Json.JsonValueKind.String)
            {
                string text = node.GetValue<string>();
                return text.StartsWith('#') ? colorX.FromHexCode(text, colorX.Clear, Renderite.Shared.ColorProfile.sRGB) : Named(text);
            }
            return X(UixValues.Color(node, ""));
        }

        private static colorX Named(string name) => name.ToLowerInvariant() switch
        {
            "background" => RadiantUI_Constants.BG_COLOR,
            "dark" => RadiantUI_Constants.Neutrals.DARK,
            "mid" => RadiantUI_Constants.Neutrals.MID,
            "darklight" => RadiantUI_Constants.Neutrals.DARKLIGHT,
            "midlight" => RadiantUI_Constants.Neutrals.MIDLIGHT,
            "light" => RadiantUI_Constants.Neutrals.LIGHT,
            "disabled" => RadiantUI_Constants.Neutrals.DISABLED,
            "text" => RadiantUI_Constants.TEXT_COLOR,
            "button" => RadiantUI_Constants.BUTTON_COLOR,
            "highlight" => RadiantUI_Constants.HIGHLIGHT_COLOR,
            "header" => RadiantUI_Constants.HEADER,
            "heading" => RadiantUI_Constants.HEADING_COLOR,
            "label" => RadiantUI_Constants.LABEL_COLOR,
            "yellow" => RadiantUI_Constants.Hero.YELLOW,
            "green" => RadiantUI_Constants.Hero.GREEN,
            "red" => RadiantUI_Constants.Hero.RED,
            "purple" => RadiantUI_Constants.Hero.PURPLE,
            "cyan" => RadiantUI_Constants.Hero.CYAN,
            "orange" => RadiantUI_Constants.Hero.ORANGE,
            "white" => colorX.White,
            "black" => colorX.Black,
            "clear" => colorX.Clear,
            _ => throw new InvalidOperationException(name),
        };

        private static colorX X(UiColor color) => new(color.R, color.G, color.B, color.A, Renderite.Shared.ColorProfile.sRGB);

        private static float2 F2(UiFloat2 value) => new(value.X, value.Y);
    }

    // VerticalLayout and HorizontalLayout share their force-expand fields through DirectionalLayout.
    private readonly struct HorizontalOrVertical(DirectionalLayout layout)
    {
        public Sync<bool> ForceExpandWidth => layout.ForceExpandWidth;
        public Sync<bool> ForceExpandHeight => layout.ForceExpandHeight;
        public Slot Slot => layout.Slot;
    }
}
#endif
