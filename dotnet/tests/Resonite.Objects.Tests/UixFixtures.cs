using Resonite.Code.Catalogs;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

/// <summary>UI specs and the catalog their objects check against.</summary>
internal static class UixFixtures
{
    public static string Directory => Path.Combine(RepositoryPaths.Root, "fixtures", "uix");

    // Every element type written, with sheets, a title, a backstop, a billboard, fonts and sprites.
    public static string PanelPath => Path.Combine(Directory, "panel.json");

    // A vertical stack of three rows of known heights in a canvas of known size, to measure the layout by.
    public static string RowsPath => Path.Combine(Directory, "rows.json");

    // Buttons and text fields under RadiantUI's style, whose labels fade through a Direct colour driver.
    public static string ButtonsPath => Path.Combine(Directory, "buttons.json");

    // The other RadiantUI controls and a repeat, bound to dynvars, earlier elements and a slot's Active.
    public static string ControlsPath => Path.Combine(Directory, "controls.json");

    // The controls with no style preset: no sprites from the style, and no disabled alpha.
    public static string ControlsPlainPath => Path.Combine(Directory, "controls-plain.json");

    // The volume slider's value in controls.json, which the progress bar bound to it shows.
    public const float ControlsVolume = 0.25f;

    // Tabs with dropdown pages, the dropdowns bound to a dynvar, an earlier slider and a page's Active.
    public static string TabsPath => Path.Combine(Directory, "tabs.json");

    public static string TabsRadiantPath => Path.Combine(Directory, "tabs-radiant.json");

    public const float RowsCanvasWidth = 400f;
    public const float RowsCanvasHeight = 300f;
    // Top, right, bottom, left, each different so a side swapped is a side measured wrong.
    public const float RowsPaddingTop = 10f;
    public const float RowsPaddingRight = 20f;
    public const float RowsPaddingLeft = 40f;
    public const float RowsSpacing = 10f;
    public static readonly float[] RowHeights = [50f, 60f, 70f];

    public static Catalog Catalog { get; } = Catalog.Load(Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "uix-catalog.json"));

    public static string Canonical(UixDocument document) => string.Join("\n", Describe(document.Root, document.Name + document.RadiantStyle));

    private static IEnumerable<string> Describe(UixElement element, string path)
    {
        yield return $"{path}|{element.Type}|{element.Id}|{element.Label}|{element.Props.ToJsonString()}|{element.Style?.ToJsonString()}|{element.Bind?.ToJsonString()}|{element.Actions?.ToJsonString()}";
        foreach (var child in element.Children.SelectMany((child, index) => Describe(child, $"{path}/{index}")))
            yield return child;
    }

    public static UixDocument Panel() => UixSpec.Read(PanelPath);

    public static UixDocument Rows() => UixSpec.Read(RowsPath);

    public static UixDocument Controls() => UixSpec.Read(ControlsPath);

    public static UixDocument ControlsPlain() => UixSpec.Read(ControlsPlainPath);

    public static UixDocument Buttons() => UixSpec.Read(ButtonsPath);

    public static UixDocument Tabs() => UixSpec.Read(TabsPath);

    public static UixDocument TabsRadiant() => UixSpec.Read(TabsRadiantPath);

    public static UixResult Save(UixDocument document) => UixObjectWriter.Build(document, Catalog, SaveTestSupport.Profile);

    public static UixDocument Parse(string json) => UixSpec.Parse(json);
}
