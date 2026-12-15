#if ENGINE
using Elements.Core;
using FrooxEngine;
using FrooxEngine.UIX;
using Renderite.Shared;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests;
using AssetsTree = Resonite.Assets.DataTrees.DataTreeDictionary;

namespace Resonite.Objects.EngineTests;

/// <summary>A ref to a list element's member saves as the engine's and drives it once loaded.</summary>
[Collection(OfflineEngineCollection.Name)]
public class ListMemberEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 5;
    private readonly OfflineEngine _engine = fixture.Engine;

    [Fact]
    public void A_drive_on_a_colour_driver_member_saves_as_the_engine_builds_it()
    {
        var engineBuilt = EngineSave();
        var written = WrittenSave(ListMemberFixtures.Text, out _);
        Assert.Equal(Array.Empty<string>(), RecordEquality.Differences(engineBuilt, written));
    }

    // NormalColor holds the look's true colour and HighlightColor the flash's false one, as driven.
    [Fact]
    public void The_loaded_drivers_drive_the_members_inside_the_list_element()
    {
        WrittenSave(ListMemberFixtures.Text, out var driven);
        Assert.Equal(["NormalColor driven to (0, 1, 0, 1)", "HighlightColor driven to (0, 0, 1, 1)"], driven);
    }

    // The control: the look aimed at the second driver is a different object.
    [Fact]
    public void A_drive_on_another_element_is_a_different_object()
    {
        string moved = ListMemberFixtures.Text.Replace("@button.ColorDrivers[0].NormalColor", "@button.ColorDrivers[1].NormalColor", StringComparison.Ordinal);
        Assert.NotEqual(ListMemberFixtures.Text, moved);
        Assert.NotEmpty(RecordEquality.Differences(EngineSave(), WrittenSave(moved, out _)));
    }

    private AssetsTree EngineSave()
    {
        object? root = null;
        try
        {
            _engine.Modify(() => root = ListMemberProbe.Build(_engine.World));
            _engine.Frames(SettleFrames);
            return Saved(root!);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => ListMemberProbe.Destroy(root));
        }
    }

    private AssetsTree WrittenSave(string text, out IReadOnlyList<string> driven)
    {
        var outcome = ListMemberFixtures.Save(text);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        string package = Path.Combine(Path.GetTempPath(), $"list_member_{Guid.NewGuid():N}{ObjectSaver.PackageExtension}");
        ObjectSaver.Write(outcome.Tree!, ListMemberFixtures.ObjectName, package);
        object? root = null;
        int swallowedBefore = _engine.SwallowedExceptions.Count;
        try
        {
            root = _engine.LoadPackage(package);
            _engine.Frames(SettleFrames);
            Assert.Empty(_engine.SwallowedExceptions.Skip(swallowedBefore));
            driven = ListMemberProbe.Driven(root);
            return Saved(root);
        }
        finally
        {
            if (root is not null)
                _engine.Modify(() => ListMemberProbe.Destroy(root));
            File.Delete(package);
        }
    }

    private AssetsTree Saved(object root)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"list_member_saved_{Guid.NewGuid():N}.brson");
        try
        {
            _engine.Modify(() => MemberProbe.Save(root, saved));
            return Resonite.Assets.DataTrees.DataTreeFile.Read(saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}

// Engine types stay out of the test class, which xUnit reflects over before the resolvers run.
internal static class ListMemberProbe
{
    public static object Build(World world)
    {
        Slot root = world.RootSlot.AddSlot(ListMemberFixtures.ObjectName);
        var button = root.AttachComponent<Button>();
        var look = root.AttachComponent<BooleanValueDriver<colorX>>();
        var flash = root.AttachComponent<BooleanValueDriver<colorX>>();
        var tint = root.AddSlot(ListMemberFixtures.BackgroundName).AttachComponent<Image>();
        var first = button.ColorDrivers.Add();
        first.ColorDrive.Target = tint.Tint;
        first.NormalColor.Value = new colorX(0.2f, 0.2f, 0.2f, 1f, ColorProfile.sRGB);
        button.ColorDrivers.Add().PressColor.Value = new colorX(1f, 1f, 1f, 1f, ColorProfile.sRGB);
        look.State.Value = true;
        look.TrueValue.Value = new colorX(0f, 1f, 0f, 1f, ColorProfile.sRGB);
        look.FalseValue.Value = new colorX(0.5f, 0.5f, 0.5f, 1f, ColorProfile.sRGB);
        look.TargetField.Target = first.NormalColor;
        flash.State.Value = false;
        flash.TrueValue.Value = new colorX(1f, 1f, 0f, 1f, ColorProfile.sRGB);
        flash.FalseValue.Value = new colorX(0f, 0f, 1f, 1f, ColorProfile.sRGB);
        flash.TargetField.Target = first.HighlightColor;
        return root;
    }

    public static IReadOnlyList<string> Driven(object loaded)
    {
        var driver = ((Slot)loaded).GetComponent<Button>().ColorDrivers[0];
        return [Describe("NormalColor", driver.NormalColor), Describe("HighlightColor", driver.HighlightColor)];
    }

    private static string Describe(string name, Sync<colorX> field)
    {
        var color = field.Value;
        string value = FormattableString.Invariant($"({color.r}, {color.g}, {color.b}, {color.a})");
        return field.IsDriven ? $"{name} driven to {value}" : $"{name} not driven, holds {value}";
    }

    public static void Destroy(object root) => ((Slot)root).Destroy();
}
#endif
