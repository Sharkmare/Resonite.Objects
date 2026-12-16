#if ENGINE
using System.Reflection;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;

namespace Resonite.Objects.EngineTests;

/// <summary>An object with two nested uis, a graph and a press, loaded and run in the offline engine.</summary>
[Collection(OfflineEngineCollection.Name)]
public class UixSpliceEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 8;
    private const float DrivenGain = 0.5f;
    private const float PressedLevel = 0.75f;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void The_graph_drives_the_slider_and_the_cards_slot_and_a_press_moves_the_level_and_toggles_the_note()
    {
        Run(UixSpliceFixtures.Source, root =>
        {
            var observed = Observe(root);
            Assert.Equal(DrivenGain, observed.Gain.Value.Value, 1e-4f);
            Assert.False(observed.Card.ActiveSelf, "the graph's drive of @card_slot.Active did not reach the card's slot");
            Assert.NotEqual(PressedLevel, observed.Level.Value.Value);
            Assert.True(observed.Note.ActiveSelf);
            _engine.Modify(() => Press(observed.Loud));
            _engine.Frames(SettleFrames);
            Assert.Equal(PressedLevel, observed.Level.Value.Value, 1e-4f);
            Assert.False(observed.Note.ActiveSelf);
        });
    }

    [Fact]
    public void Without_the_graph_the_slider_and_the_cards_slot_are_left_alone()
    {
        string source = UixSpliceFixtures.Source.Replace("    drive @gain.Value = 0.5\n    drive @card_slot.Active = false\n", "");
        Run(source, root =>
        {
            var observed = Observe(root);
            Assert.NotEqual(DrivenGain, observed.Gain.Value.Value);
            Assert.True(observed.Card.ActiveSelf);
        });
    }

    [Fact]
    public void Without_its_press_lines_a_pressed_button_moves_nothing()
    {
        string source = UixSpliceFixtures.Source.Replace("          press set @level.Value = 0.75\n          press toggle @note.slot.ActiveSelf\n", "");
        Run(source, root =>
        {
            var observed = Observe(root);
            var before = observed.Level.Value.Value;
            _engine.Modify(() => Press(observed.Loud));
            _engine.Frames(SettleFrames);
            Assert.Equal(before, observed.Level.Value.Value);
            Assert.True(observed.Note.ActiveSelf);
        });
    }

    private void Run(string source, Action<Slot> observe)
    {
        var outcome = UixSpliceFixtures.Save(source);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        string package = Path.Combine(Path.GetTempPath(), $"mixer_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(outcome.Tree!, "Mixer", package);
        Slot? root = null;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Frames(SettleFrames);
            observe(root);
        }
        finally
        {
            if (root is not null)
                _engine.Remove(root);
            File.Delete(package);
        }
    }

    private static (Slider<float> Gain, Slider<float> Level, Slot Note, Slot Card, Button Loud) Observe(Slot root)
    {
        var left = root.FindChild("Left")!;
        var strip = left.Children.Single();
        var sliders = left.GetComponentsInChildren<Slider<float>>().ToList();
        var note = strip.Children.Single(slot => slot.GetComponent<Image>() is not null && slot.GetComponent<Slider<float>>() is null && slot.GetComponent<Button>() is null);
        var card = root.FindChild("Right")!.Children.Single().Children.Single();
        return (sliders[0], sliders[1], note, card, left.GetComponentInChildren<Button>());
    }

    // Button.RunPressed is what an accepted press runs, as the press itself needs a user's pointer.
    private static void Press(Button button)
    {
        var run = typeof(Button).GetMethod("RunPressed", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Button has no RunPressed");
        var point = float3.Zero;
        run.Invoke(button, [new ButtonEventData(button, in point, float2.Zero, float2.Zero)]);
    }
}
#endif
