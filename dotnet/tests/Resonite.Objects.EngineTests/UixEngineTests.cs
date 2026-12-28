#if ENGINE
using System.Reflection;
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
    public void The_radiant_tabs_saved_from_their_spec_save_as_UIBuilder_makes_them_without_their_actions()
    {
        var document = UixFixtures.TabsRadiant();
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(EngineBuilt(document), Written(document)));
    }

    [Fact]
    public void The_tabs_and_dropdowns_saved_from_their_spec_save_as_UIBuilder_makes_them_without_their_actions()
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

#endif
