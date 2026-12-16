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

/// <summary>A UI saved from its spec is the one the engine's UIBuilder makes, laid out as the spec says.</summary>
[Collection(OfflineEngineCollection.Name)]
public class UixEngineTests(OfflineEngineFixture fixture)
{
    // A driven field holds its driver's last write, which depends on timing, so both save unupdated.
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

    [Fact]
    public void The_controls_saved_from_their_spec_save_as_the_controls_UIBuilder_makes()
    {
        var document = UixFixtures.Controls();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    [Fact]
    public void The_plain_controls_saved_from_their_spec_save_as_the_controls_UIBuilder_makes()
    {
        var document = UixFixtures.ControlsPlain();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    // The bar is bound to the slider and the slider to a dynvar, so a slider write must reach both.
    [Fact]
    public void A_value_written_to_the_loaded_slider_reaches_the_controls_bound_to_it()
    {
        const float Written = 1.5f;
        Loaded(UixFixtures.Save(UixFixtures.Controls()), LayoutFrames, root =>
        {
            var slider = root.GetComponentsInChildren<Slider<float>>().Single(candidate => candidate.Slot.GetComponent<DynamicValueVariable<float>>() is not null);
            var variable = slider.Slot.GetComponent<DynamicValueVariable<float>>();
            var bar = root.GetComponentInChildren<FrooxEngine.UIX.ProgressBar>();
            Assert.Equal(UixFixtures.ControlsVolume, bar.Progress.Value);
            _engine.Modify(() => slider.Value.Value = Written);
            _engine.Frames(LayoutFrames);
            Assert.Equal(Written, bar.Progress.Value);
            Assert.Equal(Written, variable.Value.Value);
            return true;
        });
    }

    [Fact]
    public void The_radiant_tabs_saved_from_their_spec_save_as_buildUIX_makes_them_without_their_actions()
    {
        var document = UixFixtures.TabsRadiant();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    [Fact]
    public void The_tabs_and_dropdowns_saved_from_their_spec_save_as_buildUIX_makes_them_without_their_actions()
    {
        var document = UixFixtures.Tabs();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    // Button.RunPressed is what an accepted press runs, as the press itself needs a user's pointer.
    private static void Press(FrooxEngine.UIX.Button button)
    {
        var run = typeof(FrooxEngine.UIX.Button).GetMethod("RunPressed", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Button has no RunPressed");
        var point = float3.Zero;
        run.Invoke(button, [new ButtonEventData(button, in point, float2.Zero, float2.Zero)]);
    }

    [Fact]
    public void Pressing_a_saved_button_changes_the_field_its_press_action_names()
    {
        var document = UixFixtures.Parse("""
            { "stylePreset": "none", "spec": { "type": "canvas", "children": [
              { "type": "panel", "id": "section" },
              { "type": "slider", "id": "gain" },
              { "type": "button", "id": "hide", "action": { "kind": "toggleField", "targetId": "#section:slot", "member": "ActiveSelf" } },
              { "type": "button", "id": "loud", "action": { "kind": "setValue", "targetId": "#gain", "member": "Value", "value": 0.75 } } ] } }
            """);
        Loaded(UixFixtures.Save(document), LayoutFrames, root =>
        {
            var section = root.GetComponentsInChildren<FrooxEngine.UIX.Image>().Select(image => image.Slot).First(slot => slot.GetComponent<ButtonToggle>() is null && slot.GetComponent<Slider<float>>() is null);
            var gain = root.GetComponentInChildren<Slider<float>>();
            var buttons = root.GetComponentsInChildren<FrooxEngine.UIX.Button>().ToList();
            var hide = buttons.Single(button => button.Slot.GetComponent<ButtonToggle>() is not null);
            var loud = buttons.Single(button => button.Slot.GetComponent<ButtonValueSet<float>>() is not null);
            Assert.True(section.ActiveSelf);
            Assert.NotEqual(0.75f, gain.Value.Value);
            _engine.Modify(() => Press(hide));
            _engine.Modify(() => Press(loud));
            _engine.Frames(LayoutFrames);
            Assert.False(section.ActiveSelf);
            Assert.Equal(0.75f, gain.Value.Value);
            _engine.Modify(() => Press(hide));
            _engine.Frames(LayoutFrames);
            Assert.True(section.ActiveSelf);
            return true;
        });
    }

    // The tabs open on page 1, and choosing tab 0 shows page 0 alone and colours only tab 0 chosen.
    [Fact]
    public void Selecting_a_tab_on_the_loaded_object_shows_its_page_and_colours_its_button()
    {
        Loaded(UixFixtures.Save(UixFixtures.Tabs()), LayoutFrames, root =>
        {
            var host = root.GetComponentsInChildren<OverlappingLayout>().Single(layout => layout.Slot.Parent.GetComponent<ValueField<int>>() is not null).Slot;
            var tabs = host.Parent.GetComponent<ValueField<int>>();
            var buttons = tabs.Slot.GetComponentsInChildren<FrooxEngine.UIX.Button>().Where(button => button.Slot.Parent.Parent == tabs.Slot).ToList();
            Assert.Equal([false, true, false], Enumerable.Range(0, host.ChildrenCount).Select(index => host[index].ActiveSelf));
            _engine.Modify(() => tabs.Value.Value = 0);
            _engine.Frames(LayoutFrames);
            Assert.Equal([true, false, false], Enumerable.Range(0, host.ChildrenCount).Select(index => host[index].ActiveSelf));
            Assert.Equal(RadiantUI_Constants.HIGHLIGHT_COLOR, buttons[0].ColorDrivers[0].NormalColor.Value);
            Assert.Equal(RadiantUI_Constants.BUTTON_COLOR, buttons[1].ColorDrivers[0].NormalColor.Value);
            Assert.True(buttons[0].ColorDrivers[0].NormalColor.IsDriven);
            return true;
        });
    }

    [Fact]
    public void The_radiant_buttons_saved_from_their_spec_save_as_the_buttons_UIBuilder_makes()
    {
        var document = UixFixtures.Buttons();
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

    // Loaded and laid out, rows are inset by the stack's padding, at preferred height, one spacing apart.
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
    // A loaded text lays out with its own font chain exactly as a UIBuilder text with the default font.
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

/// <summary>The default fonts served from local files, and a text's width as Text.PrepareCompute lays it out.</summary>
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

internal readonly record struct RowRect(float Left, float Width, float Height, float Top, float Bottom);

internal static class UixLayout
{
    // The rows are the stack's children in order, as spec ids name them only in the text.
    public static List<RowRect> RowRects(Slot root) => root.GetComponentInChildren<VerticalLayout>().Slot.Children
        .Select(slot => slot.GetComponent<RectTransform>().LocalComputeRect)
        .Select(rect => new RowRect(rect.xmin, rect.width, rect.height, rect.ymax, rect.ymin))
        .ToList();
}

// In engine terms: a backstop only when asked, and the text assets in the holder, as the writer does.
/// <summary>A UI spec built with the engine's own UIBuilder, element by element as buildUIX builds it.</summary>
internal static class UixEngineTwin
{
    private static readonly MethodInfo InitializeDefaultFont = typeof(TextRenderHelper).GetMethod("InitializeDefaultFont", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("TextRenderHelper has no InitializeDefaultFont");
    private static readonly FieldInfo CircleSpriteField = typeof(UIBuilder).GetField("_circleSprite", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("UIBuilder has no _circleSprite");
    private static readonly FieldInfo CheckSpriteField = typeof(UIBuilder).GetField("_checkSprite", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("UIBuilder has no _checkSprite");
    private static readonly MethodInfo ValueRadioMethod = typeof(UIBuilder).GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .First(method => method.Name == "ValueRadio" && method.IsGenericMethodDefinition && method.GetParameters().Length == 2);

    public static Slot Build(World world, UixDocument document) => new Builder(world, document).Run();

    private sealed class Builder(World world, UixDocument document)
    {
        private readonly Dictionary<string, FontChain> _fonts = new(StringComparer.Ordinal);
        private Slot _canvas = null!;
        private Slot? _holder;
        private FontChain? _defaultFont;
        private bool _fallbackFonts = true;
        private UI_TextUnlitMaterial? _material;
        private readonly Dictionary<string, SpriteProvider> _sprites = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (Slot Slot, Component Main)> _built = new(StringComparer.Ordinal);
        private Component? _main;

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
            if (element.Type == "tabs")
            {
                LocalizeSprites(ui, "button");
                Tabs(ui, element, before);
            }
            else if (UixSpec.IsContainer(element.Type))
            {
                var outerRoot = ui.Root;
                var slot = Container(ui, element);
                Finish(element, slot);
                Register(element, slot, MainOf(element.Type, slot));
                (ui.Style.MinWidth, ui.Style.MinHeight, ui.Style.PreferredWidth, ui.Style.PreferredHeight, ui.Style.FlexibleWidth, ui.Style.FlexibleHeight) =
                    (before[0], before[1], before[2], before[3], before[4], before[5]);
                foreach (var child in element.Children)
                    Element(ui, child);
                while (!ui.IsAtRoot && ui.Root != outerRoot)
                    ui.NestOut();
            }
            else
            {
                LocalizeSprites(ui, element.Type == "dropdown" ? "button" : element.Type);
                var textsBefore = _canvas.GetComponentsInChildren<FrooxEngine.UIX.Text>().ToHashSet();
                _main = null;
                var slot = Leaf(ui, element);
                if (element.Type is not "text")
                    foreach (var text in _canvas.GetComponentsInChildren<FrooxEngine.UIX.Text>().Where(text => !textsBefore.Contains(text)))
                        FinishText(text);
                Finish(element, slot);
                Register(element, slot, _main ?? MainOf(element.Type, slot));
            }
            ui.PopStyle();
        }

        private void Register(UixElement element, Slot slot, Component main)
        {
            if (element.Id is not null)
                _built[element.Id] = (slot, main);
        }

        private static Component MainOf(string type, Slot slot) => type switch
        {
            "panel" or "image" => slot.GetComponent<Image>(),
            "overlay" => slot.GetComponent<OverlappingLayout>(),
            "vstack" => slot.GetComponent<VerticalLayout>(),
            "hstack" => slot.GetComponent<HorizontalLayout>(),
            "grid" => slot.GetComponent<GridLayout>(),
            "scroll" => slot.FindChild("Content").GetComponent<ScrollRect>(),
            "spacer" => slot.GetComponent<RectTransform>(),
            "text" => slot.GetComponent<FrooxEngine.UIX.Text>(),
            "rawImage" => slot.GetComponent<RawImage>(),
            _ => throw new InvalidOperationException(type),
        };

        // The writer's own copies of the engine's world-shared sprites, made before a control reads them.
        private void LocalizeSprites(UIBuilder ui, string type)
        {
            if (type is "button" or "checkbox" or "slider" && ui.Style.ButtonSprite is Component { } button && !button.Slot.IsChildOf(_canvas))
                ui.Style.ButtonSprite = LocalSprite(UixWriter.ButtonSpriteUrl, uncompressed: false, filter: null, radiant: true);
            if (type is "textField" && ui.Style.TextFieldSprite is Component { } field && !field.Slot.IsChildOf(_canvas))
                ui.Style.TextFieldSprite = LocalSprite(UixWriter.TextFieldSpriteUrl, uncompressed: false, filter: Renderite.Shared.TextureFilterMode.Anisotropic, radiant: true);
            if (type is "slider" or "radio" && CircleSpriteField.GetValue(ui) is null)
                CircleSpriteField.SetValue(ui, LocalSprite(UixWriter.CircleSpriteUrl, uncompressed: true, filter: null, radiant: false));
            if (type is "checkbox" && CheckSpriteField.GetValue(ui) is null)
                CheckSpriteField.SetValue(ui, LocalSprite(UixWriter.CheckSpriteUrl, uncompressed: true, filter: null, radiant: false));
        }

        private SpriteProvider LocalSprite(string url, bool uncompressed, Renderite.Shared.TextureFilterMode? filter, bool radiant)
        {
            if (_sprites.TryGetValue(url, out var made))
                return made;
            var provider = Holder().AttachComponent<SpriteProvider>();
            var texture = Holder().AttachTexture(new Uri(url), getExisting: true, uncompressed, directLoad: false, evenNull: false, Renderite.Shared.TextureWrapMode.Clamp);
            if (filter is { } mode)
                texture.FilterMode.Value = mode;
            provider.Texture.Target = texture;
            if (radiant)
            {
                provider.Borders.Value = float4.One * UixWriter.RadiantSpriteBorder;
                provider.FixedSize.Value = UixWriter.RadiantSpriteFixedSize;
            }
            return _sprites[url] = provider;
        }

        // As UIXBuildHandler's button, an icon goes on a slot made first and its tint is written after.
        private Slot Button(UIBuilder ui, UixElement element)
        {
            string label = element.Prop("label") is { } labelNode ? UixValues.String(labelNode, "") : "";
            colorX? tint = element.Prop("tint") is { } tintNode ? Color(tintNode) : null;
            FrooxEngine.UIX.Button button;
            if (element.Prop("icon") is { } iconNode)
            {
                var iconTint = element.Prop("iconTint") is { } iconTintNode ? Color(iconTintNode) : colorX.White;
                float split = element.Prop("textSplit") is { } splitNode ? UixValues.Number(splitNode, "") : 0.33333f;
                var slot = ui.Empty("Button");
                var rect = slot.GetComponentOrAttach<RectTransform>();
                var sprite = Sprite(iconNode, slot);
                ui.ForceNext = rect;
                button = label.Length == 0 ? ui.Button(sprite, tint, iconTint) : ui.Button(sprite, iconTint, (LocaleString)label, split);
                if (tint.HasValue)
                    button.Slot.GetComponent<Image>().Tint.Value = tint.Value;
            }
            else
            {
                button = ui.Button((LocaleString)label, tint);
            }
            if (element.Prop("labelColor") is { } labelColor && button.Slot.GetComponentInChildren<FrooxEngine.UIX.Text>() is { } text)
                text.Color.Value = Color(labelColor);
            if (element.Prop("colors") is JsonObject colors)
            {
                var driver = button.ColorDrivers[0];
                button.BaseColor.Value = colorX.White;
                foreach (var (key, value) in colors)
                {
                    var color = Color(value!);
                    switch (key.ToLowerInvariant())
                    {
                        case "normal": driver.NormalColor.Value = color; break;
                        case "highlight": driver.HighlightColor.Value = color; break;
                        case "press": driver.PressColor.Value = color; break;
                        case "disabled": driver.DisabledColor.Value = color; break;
                    }
                }
            }
            _main = button;
            return button.Slot;
        }

        private Slot Slider(UIBuilder ui, UixElement element)
        {
            string valueType = element.Prop("valueType") is { } typeNode ? UixValues.String(typeNode, "") : "float";
            float height = element.Prop("height") is { } heightNode ? UixValues.Number(heightNode, "") : UixWriter.DefaultControlHeight;
            double min = element.Prop("min") is { } minNode ? minNode.GetValue<double>() : 0.0;
            double max = element.Prop("max") is { } maxNode ? maxNode.GetValue<double>() : 1.0;
            double value = element.Prop("value") is { } valueNode ? valueNode.GetValue<double>() : min;
            bool integers = element.Prop("integers") is { } integersNode && UixValues.Bool(integersNode, "");
            (Component slider, IField valueField) = valueType switch
            {
                "float" => ui.Slider<float>(height, (float)value, (float)min, (float)max, integers) is var s ? ((Component)s, (IField)s.Value) : default,
                "double" => ui.Slider<double>(height, value, min, max, integers) is var s ? (s, s.Value) : default,
                "int" => ui.Slider<int>(height, (int)value, (int)min, (int)max, integers) is var s ? (s, s.Value) : default,
                _ => ui.Slider<long>(height, (long)value, (long)min, (long)max, integers) is var s ? (s, s.Value) : default,
            };
            if (element.Bind is not null)
                ValueCopy(slider.Slot, valueField, BindField(element, slider.Slot, valueField.ValueType, valueField.BoxedValue), writeBack: true);
            _main = slider;
            return slider.Slot;
        }

        private Slot Checkbox(UIBuilder ui, UixElement element)
        {
            bool state = element.Prop("state") is { } stateNode && UixValues.Bool(stateNode, "");
            var checkbox = element.Prop("label") is { } labelNode
                ? ui.Checkbox((LocaleString)UixValues.String(labelNode, ""), state, element.Prop("labelFirst") is not { } first || UixValues.Bool(first, ""))
                : ui.Checkbox(state);
            if (element.Bind is not null)
                checkbox.TargetState.Target = (IField<bool>)BindField(element, checkbox.Slot, typeof(bool), state);
            _main = checkbox;
            return checkbox.Slot;
        }

        private Slot TextField(UIBuilder ui, UixElement element)
        {
            string text = element.Prop("text") is { } textNode ? UixValues.String(textNode, "") : "";
            LocaleString prompt = element.Prop("prompt") is { } promptNode ? (LocaleString)UixValues.String(promptNode, "") : default;
            bool richText = element.Prop("richText") is { } richNode && UixValues.Bool(richNode, "");
            var textField = ui.TextField(text, undo: false, null!, richText, prompt);
            if (element.Prop("password") is { } password && UixValues.Bool(password, ""))
                textField.Text.MaskPattern.Value = "*";
            if (element.Bind is not null)
                ValueCopy(textField.Slot, textField.Text.Content, BindField(element, textField.Slot, typeof(string), text), writeBack: true);
            _main = textField;
            return textField.Slot;
        }

        private Slot ProgressBar(UIBuilder ui, UixElement element)
        {
            float height = element.Prop("height") is { } heightNode ? UixValues.Number(heightNode, "") : UixWriter.DefaultControlHeight;
            float value = element.Prop("value") is { } valueNode ? UixValues.Number(valueNode, "") : 0f;
            var color = element.Prop("color") is { } colorNode ? Color(colorNode) : RadiantUI_Constants.Neutrals.DARK;
            var fillColor = element.Prop("fillColor") is { } fillNode ? Color(fillNode) : RadiantUI_Constants.HIGHLIGHT_COLOR;
            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            var background = ui.Panel(color);
            ui.PopStyle();
            var fill = ui.Image(fillColor);
            fill.InteractionTarget.Value = false;
            fill.RectTransform.AnchorMin.Value = float2.Zero;
            fill.RectTransform.AnchorMax.Value = new float2(MathX.Clamp01(value), 1f);
            fill.RectTransform.OffsetMin.Value = float2.Zero;
            fill.RectTransform.OffsetMax.Value = float2.Zero;
            var bar = background.Slot.AttachComponent<FrooxEngine.UIX.ProgressBar>();
            bar.AnchorMin.Target = fill.RectTransform.AnchorMin;
            bar.AnchorMax.Target = fill.RectTransform.AnchorMax;
            if (element.Prop("power") is { } power)
                bar.Power.Value = UixValues.Number(power, "");
            bar.Progress.Value = value;
            ui.NestOut();
            if (element.Bind is not null)
                ValueCopy(background.Slot, BindField(element, background.Slot, typeof(float), value), bar.Progress, writeBack: false);
            _main = bar;
            return background.Slot;
        }

        private Slot Radio(UIBuilder ui, UixElement element)
        {
            var type = ValueType(UixValues.String(element.Prop("valueType"), ""));
            string? label = element.Prop("label") is { } labelNode ? UixValues.String(labelNode, "") : null;
            var slot = ui.Empty("Radio");
            var rect = slot.GetComponentOrAttach<RectTransform>();
            var field = BindField(element, slot, type, null);
            var node = element.Prop("value")!;
            object option = type == typeof(bool) ? node.GetValue<bool>() : type == typeof(string) ? node.GetValue<string>()
                : type == typeof(int) ? (object)node.GetValue<int>() : type == typeof(long) ? (object)node.GetValue<long>()
                : type == typeof(float) ? (object)node.GetValue<float>() : node.GetValue<double>();
            float size = MathX.Max(ui.Style.MinHeight, ui.Style.PreferredHeight);
            if (size <= 0f)
                size = UixWriter.DefaultControlHeight;
            if (label is not null)
                ui.NestInto(slot);
            else
                ui.ForceNext = rect;
            var radio = (Component)ValueRadioMethod.MakeGenericMethod(type).Invoke(ui, [field, option])!;
            if (label is not null)
            {
                var strip = radio.Slot.Parent == slot ? radio.Slot : radio.Slot.Parent;
                var stripRect = strip.GetComponentOrAttach<RectTransform>();
                stripRect.AnchorMin.Value = float2.Zero;
                stripRect.AnchorMax.Value = new float2(0f, 1f);
                stripRect.OffsetMin.Value = float2.Zero;
                stripRect.OffsetMax.Value = new float2(size, 0f);
                var text = ui.Text((LocaleString)label, bestFit: true, Alignment.MiddleLeft);
                var textRect = text.Slot.GetComponentOrAttach<RectTransform>();
                textRect.AnchorMin.Value = float2.Zero;
                textRect.AnchorMax.Value = float2.One;
                textRect.OffsetMin.Value = new float2(size + UixWriter.RadioLabelGap, 0f);
                textRect.OffsetMax.Value = float2.Zero;
                ui.NestOut();
            }
            _main = radio;
            return slot;
        }

        // UIXBuildHandler.BuildTabs and FinishTabs, less the ButtonValueSet<int> each tab attaches first.
        private void Tabs(UIBuilder ui, UixElement element, float[] before)
        {
            var labels = ((JsonArray)element.Prop("labels")!).Select(label => label is not null && label.GetValueKind() == System.Text.Json.JsonValueKind.String
                ? label.GetValue<string>() : label?.ToJsonString() ?? "null").ToList();
            int selected = element.Prop("selected") is { } selectedNode ? selectedNode.GetValue<int>() : 0;
            float tabHeight = element.Prop("tabHeight") is { } heightNode ? UixValues.Number(heightNode, "") : 28f;
            float tabSpacing = element.Prop("tabSpacing") is { } spacingNode ? UixValues.Number(spacingNode, "") : 2f;
            var tabColor = element.Prop("tabColor") is { } tabColorNode ? Color(tabColorNode) : RadiantUI_Constants.BUTTON_COLOR;
            var selectedColor = element.Prop("selectedColor") is { } selectedColorNode ? Color(selectedColorNode) : RadiantUI_Constants.HIGHLIGHT_COLOR;
            colorX? tabTextColor = element.Prop("tabTextColor") is { } textColorNode ? Color(textColorNode) : null;

            var outerRoot = ui.Root;
            var outer = ui.VerticalLayout(0f, 0f, 0f, 0f, 0f, null);
            var selectedField = outer.Slot.AttachComponent<ValueField<int>>();
            selectedField.Value.Value = selected;
            ui.PushStyle();
            ui.Style.MinHeight = tabHeight;
            ui.Style.PreferredHeight = tabHeight;
            ui.Style.FlexibleHeight = 0f;
            ui.HorizontalLayout(tabSpacing, 0f, 0f, 0f, 0f, null);
            for (int index = 0; index < labels.Count; index++)
            {
                var textsBefore = _canvas.GetComponentsInChildren<FrooxEngine.UIX.Text>().ToHashSet();
                var button = ui.Button((LocaleString)labels[index], tabColor);
                foreach (var text in _canvas.GetComponentsInChildren<FrooxEngine.UIX.Text>().Where(text => !textsBefore.Contains(text)))
                    FinishText(text);
                SelectedLook(button, selectedField.Value, index, selectedColor, tabColor);
                if (tabTextColor.HasValue && button.Slot.GetComponentInChildren<FrooxEngine.UIX.Text>() is { } label)
                    label.Color.Value = tabTextColor.Value;
            }
            ui.NestOut();
            ui.PopStyle();
            ui.PushStyle();
            ui.Style.FlexibleHeight = 1f;
            ui.Style.MinHeight = 0f;
            ui.Style.PreferredHeight = -1f;
            var host = ui.OverlappingLayout(0f, null);
            ui.PopStyle();

            Finish(element, outer.Slot);
            Register(element, outer.Slot, outer);
            (ui.Style.MinWidth, ui.Style.MinHeight, ui.Style.PreferredWidth, ui.Style.PreferredHeight, ui.Style.FlexibleWidth, ui.Style.FlexibleHeight) =
                (before[0], before[1], before[2], before[3], before[4], before[5]);
            foreach (var page in element.Children)
                Element(ui, page);
            while (!ui.IsAtRoot && ui.Root != outerRoot)
                ui.NestOut();
            for (int index = 0; index < host.Slot.ChildrenCount; index++)
            {
                var page = host.Slot[index];
                var equality = page.AttachComponent<ValueEqualityDriver<int>>();
                equality.TargetValue.Target = selectedField.Value;
                equality.Reference.Value = index;
                equality.Target.Target = page.ActiveSelf_Field;
            }
        }

        private static void SelectedLook<T>(FrooxEngine.UIX.Button button, IField<T> field, T value, colorX selectedColor, colorX color)
        {
            var equality = button.Slot.AttachComponent<ValueEqualityDriver<T>>();
            equality.TargetValue.Target = field;
            equality.Reference.Value = value;
            var look = button.Slot.AttachComponent<BooleanValueDriver<colorX>>();
            look.TrueValue.Value = selectedColor;
            look.FalseValue.Value = color;
            equality.Target.Target = look.State;
            look.TargetField.Target = button.ColorDrivers[0].NormalColor;
            button.BaseColor.Value = colorX.White;
        }

        private Slot Dropdown(UIBuilder ui, UixElement element) =>
            (element.Prop("valueType") is { } typeNode ? typeNode.GetValue<string>() : "string") switch
            {
                "bool" => Dropdown<bool>(ui, element, node => node.GetValue<bool>()),
                "int" => Dropdown<int>(ui, element, node => node.GetValue<int>()),
                "long" => Dropdown<long>(ui, element, node => node.GetValue<long>()),
                "float" => Dropdown<float>(ui, element, node => node.GetValue<float>()),
                "double" => Dropdown<double>(ui, element, node => node.GetValue<double>()),
                _ => Dropdown<string>(ui, element, node => node.GetValueKind() == System.Text.Json.JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString()),
            };

        // UIXBuildHandler.BuildDropdown less the header's ButtonToggle and each option's ButtonValueSets.
        private Slot Dropdown<T>(UIBuilder ui, UixElement element, Func<JsonNode, T> convert)
        {
            float height = element.Prop("height") is { } heightNode ? UixValues.Number(heightNode, "") : 26f;
            float optionHeight = element.Prop("optionHeight") is { } optionNode ? UixValues.Number(optionNode, "") : 24f;
            float optionSpacing = element.Prop("optionSpacing") is { } spacingNode ? UixValues.Number(spacingNode, "") : 4f;
            float listGap = element.Prop("listGap") is { } gapNode ? UixValues.Number(gapNode, "") : 6f;
            var headerColor = element.Prop("color") is { } colorNode ? Color(colorNode) : RadiantUI_Constants.BUTTON_COLOR;
            var optionColor = element.Prop("optionColor") is { } optionColorNode ? Color(optionColorNode) : RadiantUI_Constants.Neutrals.MID;
            var selectedColor = element.Prop("selectedColor") is { } selectedNode ? Color(selectedNode) : RadiantUI_Constants.HIGHLIGHT_COLOR;
            bool open = element.Prop("open") is { } openNode && openNode.GetValue<bool>();
            var labels = new List<string>();
            var values = new List<T>();
            foreach (var option in (JsonArray)element.Prop("options")!)
            {
                if (option is JsonObject entry)
                {
                    labels.Add(entry["label"]!.GetValue<string>());
                    values.Add(convert(entry["value"] ?? entry["label"]!));
                }
                else
                {
                    labels.Add(option!.GetValueKind() == System.Text.Json.JsonValueKind.String ? option.GetValue<string>() : option.ToJsonString());
                    values.Add(convert(option));
                }
            }

            var column = ui.VerticalLayout(listGap, 0f, 0f, 0f, 0f, null);
            IField<T> field;
            if (element.Bind is not null)
            {
                field = (IField<T>)BindField(element, column.Slot, typeof(T), null);
                _main = column;
            }
            else
            {
                var valueField = column.Slot.AttachComponent<ValueField<T>>();
                field = valueField.Value;
                _main = valueField;
            }
            if (element.Prop("value") is { } valueNode)
                field.Value = convert(valueNode);
            int current = values.FindIndex(value => Equals(value, field.Value));
            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            ui.Button((LocaleString)labels[current >= 0 ? current : 0], headerColor);
            ui.PopStyle();
            ui.PushStyle();
            float listHeight = optionHeight * labels.Count + optionSpacing * Math.Max(0, labels.Count - 1);
            ui.Style.MinHeight = listHeight;
            ui.Style.PreferredHeight = listHeight;
            ui.Style.FlexibleHeight = 0f;
            var list = ui.VerticalLayout(optionSpacing, 0f, 0f, 0f, 0f, null);
            ui.PopStyle();
            list.Slot.ActiveSelf = open;
            ui.PushStyle();
            ui.Style.MinHeight = optionHeight;
            ui.Style.PreferredHeight = optionHeight;
            ui.Style.FlexibleHeight = 0f;
            for (int index = 0; index < labels.Count; index++)
                SelectedLook(ui.Button((LocaleString)labels[index], optionColor), field, values[index], selectedColor, optionColor);
            ui.PopStyle();
            ui.NestOut();
            return column.Slot;
        }

        private static Type ValueType(string name) => name switch
        {
            "bool" => typeof(bool),
            "int" => typeof(int),
            "long" => typeof(long),
            "float" => typeof(float),
            "double" => typeof(double),
            "string" => typeof(string),
            _ => throw new InvalidOperationException(name),
        };

        private static void ValueCopy(Slot slot, IField source, IField target, bool writeBack)
        {
            var copy = slot.AttachComponent(typeof(ValueCopy<>).MakeGenericType(source.ValueType));
            ((ISyncRef)copy.GetSyncMember("Source")).Target = source;
            ((ISyncRef)copy.GetSyncMember("Target")).Target = target;
            ((IField)copy.GetSyncMember("WriteBack")).BoxedValue = writeBack;
        }

        // UIXBuildHandler.ResolveBindField over the elements built so far.
        private IField BindField(UixElement element, Slot slot, Type type, object? initial)
        {
            var bind = element.Bind!;
            if (bind["dynvar"] is { } dynvar)
            {
                var variable = slot.AttachComponent(typeof(DynamicValueVariable<>).MakeGenericType(type));
                ((IField<string>)variable.GetSyncMember("VariableName")).Value = UixValues.String(dynvar, "");
                var value = (IField)variable.GetSyncMember("Value");
                if (initial is not null)
                    value.BoxedValue = initial;
                return value;
            }
            string target = UixValues.String(bind["targetId"], "")[1..];
            string member = UixValues.String(bind["member"], "");
            if (target.EndsWith(":slot", StringComparison.Ordinal))
            {
                var built = _built[target[..^":slot".Length]];
                return member is "ActiveSelf" or "ActiveSelf_Field" ? built.Slot.ActiveSelf_Field : (IField)built.Slot.GetSyncMember(member);
            }
            Worker worker = _built[target].Main;
            var parts = member.Split('.');
            foreach (var part in parts[..^1])
                worker = (Worker)worker.GetSyncMember(part);
            return (IField)worker.GetSyncMember(parts[^1]);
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
                case "button":
                    return Button(ui, element);
                case "slider":
                    return Slider(ui, element);
                case "checkbox":
                    return Checkbox(ui, element);
                case "textField":
                    return TextField(ui, element);
                case "progressBar":
                    return ProgressBar(ui, element);
                case "radio":
                    return Radio(ui, element);
                case "dropdown":
                {
                    var outerRoot = ui.Root;
                    var slot = Dropdown(ui, element);
                    while (!ui.IsAtRoot && ui.Root != outerRoot)
                        ui.NestOut();
                    return slot;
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

        // Hex and named colours come from the engine's parser and RadiantUI_Constants, not the writer's table.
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
