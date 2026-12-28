using Resonite.Code.Syntax;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Code.Catalogs;
using Resonite.Code.Ui;
using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

// A record without the text assets Text.OnAttach shares shows no text, so they go in the Assets slot.
/// <summary>Writes a UI spec as Resonite Code, each element made with the UIBuilder calls buildUIX uses.</summary>
public static partial class UixWriter
{
    public const string AssetHolderName = "Assets";
    public const float DefaultCanvasWidth = 800f;
    public const float DefaultCanvasHeight = 600f;
    public const float DefaultCanvasScale = 0.001f;
    public const float DefaultMinHeight = 24f;
    public const float DefaultTitleHeight = 40f;
    public const float DefaultSpacerSize = 8f;
    public const float CanvasColliderDepth = 10f;
    public const float DefaultBackstopDepth = 2f;
    public static readonly UiColor DefaultBackstopColor = new(0.09f, 0.10f, 0.12f, 1f);
    public const float BackstopSmoothness = 0.35f;

    // TextRenderHelper.InitializeCoreFont with Poppins Medium, in its order: main font, then fallbacks.
    public static readonly string[] DefaultFontUrls =
    [
        "resdb:///fcff04f4bec2b3636f05ed894dc1f9a752c4cb587ee49857ec7a82abaf6ca016.ttf",
        "resdb:///8c1dc004996029f804283dd398ca2a05d4d33ebcba5c0d25ea13fd2026572279.ttf",
        "resdb:///4cac521169034ddd416c6deffe2eb16234863761837df677a910697ec5babd25.ttf",
        "resdb:///b4a1dfdbfa13b4755e5eac20cb25c1d17ed5a745ceb89639595e8cf45a2b1e07.ttf",
        "resdb:///cd07743a4c93d8da929afdd28c1d368f11da478a1093146a13610081c2a58440.ttf",
        "resdb:///bcda0bcc22bab28ea4fedae800bfbf9ec76d71cc3b9f851779a35b7e438a839d.otf",
        "resdb:///9aee503e8c9126e238639973a7eb7830ae02b4aed2a8f453b0f86300c2b5a9af.ttf",
    ];

    // The URLs the engine's GetButtonSprite, GetTextFieldSprite, GetCircleTexture and CheckSprite load.
    public const string ButtonSpriteUrl = "resdb:///3ee5c0335455c19970d877e2b80f7869539df43fccb8fc64b38e320fc44c154f.png";
    public const string TextFieldSpriteUrl = "resdb:///df37052fb7340a7b48d6908e43c941f44a2abaed9c497efab811e98cda6a1cd7.png";
    public const string CircleSpriteUrl = "resdb:///cb7ba11c8a391d6c8b4b5c5122684888a6a719179996e88c954a49b6b031a845.png";
    public const string CheckSpriteUrl = "resdb:///1f26d549426ccc96fa91d2d2d13b5aa7cdc17658f4ed51e36e3679a95aaf0b9b.png";
    public const float RadiantSpriteBorder = 0.5f;
    public const float RadiantSpriteFixedSize = 16f;
    public const float DefaultControlHeight = 24f;
    public const float DefaultTextSplit = 0.33333f;
    public const float RadioLabelGap = 6f;
    public const float DefaultTabHeight = 28f;
    public const float DefaultTabSpacing = 2f;
    public const float DefaultDropdownHeight = 26f;
    // Option pills fuse into one shape without a gap.
    public const float DefaultOptionSpacing = 4f;
    public const float DefaultListGap = 6f;
    public static readonly string[] ButtonColorKeys = ["normal", "highlight", "press", "disabled"];

    private static readonly string[] SpriteKeys = ["url", "borders", "scale", "fixedSize", "filterMode"];
    private static readonly string[] BackstopKeys = ["color", "depth"];
    private static readonly string[] FitModes = ["vertical", "horizontal", "both", "none"];

    public static string Write(UixDocument document, Catalog? catalog = null) => new Build(document, catalog, null).Text();

    /// <summary>The canvas as one slot item for an object text, element ids naming main components.</summary>
    public static string WriteFragment(UixDocument document, Catalog? catalog, string generatedIdPrefix, string indent)
    {
        if (!RcodeText.IsIdentifier(generatedIdPrefix))
            throw new UixSpecException([$"the generated id prefix '{generatedIdPrefix}' must start an identifier"]);
        return new Build(document, catalog, generatedIdPrefix).Text(indent);
    }

    private sealed partial class Build(UixDocument document, Catalog? catalog, string? fragmentPrefix)
    {
        private readonly Dictionary<string, UiComponent> _fonts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, UiComponent> _sprites = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (UiSlot Slot, UiComponent Main)> _built = new(StringComparer.Ordinal);
        private readonly Dictionary<UixElement, UiSlot> _slots = new(ReferenceEqualityComparer.Instance);
        private UiSlot? _holder;
        private UiComponent? _defaultFont;
        private bool _fallbackFonts = true;
        private UiComponent? _defaultTextMaterial;
        private UiSlot _canvas = null!;

        public string Text(string indent = "")
        {
            string prefix = fragmentPrefix ?? UixSpec.GeneratedIdPrefix;
            CheckIds(document.Root, prefix);
            var ui = CreateCanvas(document.Root);
            foreach (var child in document.Root.Children)
                Element(ui, child);
            AttachPresses(document.Root);
            if (fragmentPrefix is null)
                return UiTreeText.Write(_canvas);
            NameElementsForGraphs(document.Root);
            return UiTreeText.Fragment(_canvas, prefix, indent);
        }

        // The generated ids are the writer's, so a spec id on that prefix would be written twice.
        private static void CheckIds(UixElement element, string prefix)
        {
            if (element.Id is { } id && id.StartsWith(prefix, StringComparison.Ordinal))
                throw new UixSpecException([$"element id '{id}' must not start with {prefix}, which the writer uses for the ids it generates"]);
            foreach (var child in element.Children)
                CheckIds(child, prefix);
        }

        // A graph in the object writes @id.Member for an element's main component and @id_slot for its slot.
        private void NameElementsForGraphs(UixElement root)
        {
            foreach (var (id, (slot, main)) in _built)
            {
                slot.Id = id + UixSpec.SlotIdSuffix;
                main.Id = id;
            }
            if (root.Id is { } canvasId)
            {
                _canvas.Id = canvasId + UixSpec.SlotIdSuffix;
                (_canvas.Get("Canvas") ?? throw new UixSpecException(["the canvas has no Canvas component"])).Id = canvasId;
            }
        }

        // A press may name an element declared after it, so the components attach once the tree is built.
        private void AttachPresses(UixElement element)
        {
            if (element.Actions is { } actions)
            {
                if (catalog is null)
                    throw new UixSpecException([$"element '{element.Label}' has a press action, which is written against a catalog; pass one"]);
                try
                {
                    var slot = _slots[element];
                    foreach (var press in PressActions.Write(actions, new UixPressTargets(_built, catalog), catalog, element.Label))
                    {
                        var component = slot.Attach(press.Type);
                        foreach (var (member, value) in press.Members)
                            component.Set(member, value);
                    }
                }
                catch (PressActionException failure)
                {
                    throw new UixSpecException(failure.Problems);
                }
            }
            foreach (var child in element.Children)
                AttachPresses(child);
        }

        private UiBuilder CreateCanvas(UixElement spec)
        {
            var size = Float2Prop(spec, "size");
            float scale = NumberProp(spec, "scale");
            _canvas = new UiSlot(document.Name, null) { Id = spec.Id };
            var ui = new UiBuilder(_canvas, size.X, size.Y, scale);
            ApplyStylePreset(ui);
            if (spec.Style is { } style)
            {
                ApplyStyleAssets(ui, style, spec.Label);
                ui.Style.Apply(style, spec.Label);
            }

            if (spec.Prop("fallbackFonts") is not null)
                _fallbackFonts = BoolProp(spec, "fallbackFonts");
            bool grabbable = BoolProp(spec, "grabbable");
            bool collider = spec.Prop("collider") is { } colliderNode ? Bool(colliderNode, spec.Context("collider")) : grabbable;
            if (collider)
                _canvas.Attach("BoxCollider").Set("Size", $"float3({Float(size.X)}, {Float(size.Y)}, {Float(CanvasColliderDepth)})");
            if (grabbable)
                _canvas.Attach("Grabbable").Set("Scalable", "true");
            if (BoolProp(spec, "billboard"))
                // LookAtUser.OnAttach drives the rotation, and Invert turns canvas content facing -Z to the user.
                _canvas.Attach("LookAtUser").Set("_rotationDrive", _canvas.Field("Rotation")).Set("TargetAtLocalUser", "true").Set("Invert", "true");
            if (spec.Prop("backstop") is { } backstop)
                Backstop(spec, backstop, size);

            if (spec.Prop("title") is { } titleNode)
            {
                string title = String(titleNode, spec.Context("title"));
                float height = NumberProp(spec, "titleHeight");
                var (header, content) = ui.HorizontalHeader(height);
                ui.NestInto(header);
                ui.Panel(Named("header"));
                FinishText(ui.Text(title));
                ui.NestOut();
                ui.NestOut();
                ui.NestInto(content);
            }
            return ui;
        }

        // A lit box behind the canvas, in canvas units: props.backstop is true, a colour, or {color, depth}.
        private void Backstop(UixElement spec, JsonNode backstop, UiFloat2 size)
        {
            string context = spec.Context("backstop");
            var color = DefaultBackstopColor;
            float depth = DefaultBackstopDepth;
            switch (backstop.GetValueKind())
            {
                case JsonValueKind.False:
                    return;
                case JsonValueKind.True:
                    break;
                case JsonValueKind.String or JsonValueKind.Array:
                    color = Color(backstop, context);
                    break;
                case JsonValueKind.Object:
                    foreach (var (key, _) in backstop.AsObject())
                        if (!BackstopKeys.Contains(key))
                            throw new UixSpecException([$"{context}: unknown key '{key}'; valid keys: {string.Join(", ", BackstopKeys)}"]);
                    if (backstop["color"] is { } colorNode)
                        color = Color(colorNode, context + ".color");
                    if (backstop["depth"] is { } depthNode)
                        depth = Number(depthNode, context + ".depth");
                    break;
                default:
                    throw new UixSpecException([$"{context}: false, true, a colour or {{color, depth}}"]);
            }

            var back = _canvas.AddSlot("Backstop");
            back.Members["Position"] = $"float3(0, 0, {Float(depth * 0.5f + 0.5f)})";
            var mesh = back.Attach("BoxMesh").Set("Size", $"float3({Float(size.X)}, {Float(size.Y)}, {Float(depth)})");
            var material = back.Attach("PBS_Metallic").Set("AlbedoColor", color.Text).Set("Metallic", "0").Set("Smoothness", Float(BackstopSmoothness));
            back.Attach("MeshRenderer").Set("Mesh", mesh.Reference).Set("Materials", new List<object?> { material.Reference });
        }

        // RadiantUI's default style when asked for, and a row height every stack child can use.
        private void ApplyStylePreset(UiBuilder ui)
        {
            if (document.RadiantStyle)
                ui.Style.SetupRadiantStyle();
            ui.Style.MinHeight = DefaultMinHeight;
        }

        private void Element(UiBuilder ui, UixElement element)
        {
            bool container = UixSpec.IsContainer(element.Type);
            ui.PushStyle();
            // A container's size styles size the container, so they are restored before its children are built.
            var sizesBefore = ui.Style.Sizes;
            if (element.Style is { } style)
            {
                ApplyStyleAssets(ui, style, element.Label);
                ui.Style.Apply(style, element.Label);
            }

            if (element.Type == "tabs")
            {
                LocalizeSprites(ui, "button");
                TabsElement(ui, element, sizesBefore);
            }
            else if (container)
            {
                var outerRoot = ui.Root;
                var (slot, main) = Container(ui, element);
                Finish(element, slot);
                Register(element, slot, main);
                ui.Style.Sizes = sizesBefore;
                foreach (var child in element.Children)
                    Element(ui, child);
                UnwindTo(ui, outerRoot);
            }
            else
            {
                LocalizeSprites(ui, element.Type == "dropdown" ? "button" : element.Type);
                int textsBefore = ui.Texts.Count;
                var (slot, main) = Leaf(ui, element);
                if (element.Type is not "text")
                    foreach (var text in ui.Texts.Skip(textsBefore).ToList())
                        FinishText(text);
                Finish(element, slot);
                Register(element, slot, main);
            }
            ui.PopStyle();
        }

        // A value written into a field the spec binds, as buildUIX writes props.value through the bound field.
        private static void SetField(UiReference field, string value)
        {
            switch (field)
            {
                case { Target: UiComponent component, Member: { } member } when !member.Contains('.'):
                    component.Set(member, value);
                    break;
                case { Target: UiSlot slot, Member: { } member }:
                    slot.Members[member] = value;
                    break;
                default:
                    throw new UixSpecException([$"props.value cannot be written into {field.Member}, a member inside a structure"]);
            }
        }

        private void Register(UixElement element, UiSlot slot, UiComponent main)
        {
            _slots[element] = slot;
            if (element.Id is not null)
                _built[element.Id] = (slot, main);
        }

        private (UiSlot Slot, UiComponent Main) Container(UiBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "panel":
                {
                    var color = ColorProp(element, "color");
                    var image = ui.Panel(color);
                    if (element.Prop("sprite") is { } sprite)
                        image.Set("Sprite", Sprite(sprite, image.Slot, element, "sprite").Reference).Set("NineSliceSizing", NineSlice(element));
                    return (image.Slot, image);
                }
                case "overlay":
                {
                    var overlay = ui.OverlappingLayout(Padding(element), ChildAlignment(element));
                    return (overlay.Slot, overlay);
                }
                case "vstack" or "hstack":
                {
                    float spacing = NumberProp(element, "spacing");
                    var layout = element.Type == "vstack"
                        ? ui.VerticalLayout(spacing, Padding(element), ChildAlignment(element))
                        : ui.HorizontalLayout(spacing, Padding(element), ChildAlignment(element));
                    // forceExpand* belong to this layout, so they never go on the style its children inherit.
                    if (element.Prop("forceExpandWidth") is { } width)
                        layout.Set("ForceExpandWidth", UiBuilder.Bool(Bool(width, element.Context("forceExpandWidth"))));
                    if (element.Prop("forceExpandHeight") is { } height)
                        layout.Set("ForceExpandHeight", UiBuilder.Bool(Bool(height, element.Context("forceExpandHeight"))));
                    return (layout.Slot, layout);
                }
                case "grid":
                {
                    var cell = Float2Prop(element, "cellSize");
                    var spacing = Float2Prop(element, "spacing");
                    var grid = ui.GridLayout(cell, spacing, ChildAlignment(element) ?? Enum.Parse<UiAlignment>((string)DefaultOf(element, "childAlignment")!));
                    return (grid.Slot, grid);
                }
                case "scroll":
                {
                    string fit = StringProp(element, "fit").ToLowerInvariant();
                    if (!FitModes.Contains(fit))
                        throw new UixSpecException([$"{element.Context("fit")}: '{fit}'; valid: {string.Join(", ", FitModes)}"]);
                    var alignment = element.Prop("alignment") is { } alignNode ? Alignment(alignNode, element.Context("alignment")) : (UiAlignment?)null;
                    var scroll = ui.ScrollArea(alignment);
                    // The content rect is the viewport's size until a fitter grows it, so it would never scroll.
                    if (fit != "none")
                        ui.Root.Attach("ContentSizeFitter")
                            .Set("VerticalFit", fit is "vertical" or "both" ? "PreferredSize" : "Disabled")
                            .Set("HorizontalFit", fit is "horizontal" or "both" ? "PreferredSize" : "Disabled");
                    // A press inside a scroll area counts only when it starts and ends on one button, so a drag scrolls.
                    if (BoolProp(element, "lockIn"))
                        ui.Style.RequireLockInToPress = true;
                    return (scroll.Slot.Parent!, scroll);
                }
                default:
                    throw new InvalidOperationException($"{element.Type} is not a container");
            }
        }

        private (UiSlot Slot, UiComponent Main) Leaf(UiBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "spacer":
                {
                    float size = NumberProp(element, "size");
                    var spacer = ui.Spacer(size);
                    // Spacer forces Flexible* to -1 while it builds, so a flexible spacer gets the style's values back.
                    if (ui.Style.FlexibleWidth >= 0f || ui.Style.FlexibleHeight >= 0f)
                    {
                        var layoutElement = spacer.GetOrAttach("LayoutElement");
                        if (ui.Style.FlexibleWidth >= 0f)
                            layoutElement.Set("FlexibleWidth", Float(ui.Style.FlexibleWidth));
                        if (ui.Style.FlexibleHeight >= 0f)
                            layoutElement.Set("FlexibleHeight", Float(ui.Style.FlexibleHeight));
                    }
                    return (spacer, spacer.Get("RectTransform")!);
                }
                case "text":
                {
                    var text = TextElement(ui, element);
                    return (text.Slot, text);
                }
                case "image":
                {
                    var image = ImageElement(ui, element);
                    return (image.Slot, image);
                }
                case "button":
                {
                    var button = ButtonElement(ui, element);
                    return (button.Slot, button);
                }
                case "slider":
                {
                    var slider = SliderElement(ui, element);
                    return (slider.Slot, slider);
                }
                case "checkbox":
                {
                    var checkbox = CheckboxElement(ui, element);
                    return (checkbox.Slot, checkbox);
                }
                case "textField":
                {
                    var textField = TextFieldElement(ui, element);
                    return (textField.Slot, textField);
                }
                case "progressBar":
                    return ProgressBarElement(ui, element);
                case "radio":
                    return RadioElement(ui, element);
                case "dropdown":
                {
                    var outerRoot = ui.Root;
                    var dropdown = DropdownElement(ui, element);
                    UnwindTo(ui, outerRoot);
                    return dropdown;
                }
                case "rawImage":
                {
                    var color = ColorProp(element, "color");
                    bool preserve = BoolProp(element, "preserveAspect");
                    var raw = ui.RawImage(null, preserve).Set("Tint", color.Text);
                    if (element.Prop("url") is { } urlNode)
                    {
                        var texture = AttachTexture(raw.Slot, Url(urlNode, element.Context("url")));
                        raw.Set("Texture", texture.Reference);
                        if (element.Prop("filterMode") is { } filter)
                            texture.Set("FilterMode", EnumName(filter, TextureFilterModes, "filterMode", element.Context("filterMode")));
                    }
                    else if (element.Has("filterMode"))
                    {
                        throw new UixSpecException([$"{element.Context("filterMode")} sets the filter of the texture props.url makes, and there is no url"]);
                    }
                    if (element.Prop("interactionTarget") is { } target)
                        raw.Set("InteractionTarget", UiBuilder.Bool(Bool(target, element.Context("interactionTarget"))));
                    return (raw.Slot, raw);
                }
                default:
                    throw new InvalidOperationException($"{element.Type} is not a leaf");
            }
        }

        private UiComponent TextElement(UiBuilder ui, UixElement element)
        {
            string content = StringProp(element, "content");
            bool autoSize = BoolProp(element, "autoSize");
            var text = element.Prop("fontSize") is { } sizeNode
                ? ui.Text(content, Number(sizeNode, element.Context("fontSize")), bestFit: autoSize)
                : ui.Text(content, bestFit: !element.Has("autoSize") || autoSize);
            if (element.Prop("align") is { } alignNode)
            {
                var align = Alignment(alignNode, element.Context("align"));
                text.Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align));
            }
            if (element.Prop("color") is { } colorNode)
                text.Set("Color", Color(colorNode, element.Context("color")).Text);
            if (element.Prop("richText") is { } richNode)
                text.Set("ParseRichText", UiBuilder.Bool(Bool(richNode, element.Context("richText"))));
            if (element.Prop("nullContent") is { } nullNode)
                text.Set("NullContent", RcodeText.String(String(nullNode, element.Context("nullContent"))));
            if (element.Prop("font") is { } fontNode)
                text.Set("Font", Font(Url(fontNode, element.Context("font"))).Reference);
            FinishText(text);
            return text;
        }

        private UiComponent ImageElement(UiBuilder ui, UixElement element)
        {
            var color = ColorProp(element, "color");
            var image = element.Prop("url") is { } urlNode ? ui.Image(Url(urlNode, element.Context("url")), color) : ui.Image(color);
            if (element.Prop("preserveAspect") is { } preserve)
                image.Set("PreserveAspect", UiBuilder.Bool(Bool(preserve, element.Context("preserveAspect"))));
            if (element.Prop("sprite") is { } sprite)
                image.Set("Sprite", Sprite(sprite, image.Slot, element, "sprite").Reference).Set("NineSliceSizing", NineSlice(element));
            else if (element.Has("nineSlice"))
                image.Set("NineSliceSizing", NineSlice(element));
            if (element.Prop("interactionTarget") is { } target)
                image.Set("InteractionTarget", UiBuilder.Bool(Bool(target, element.Context("interactionTarget"))));
            if (element.Prop("flipHorizontal") is { } flipHorizontal)
                image.Set("FlipHorizontally", UiBuilder.Bool(Bool(flipHorizontal, element.Context("flipHorizontal"))));
            if (element.Prop("flipVertical") is { } flipVertical)
                image.Set("FlipVertically", UiBuilder.Bool(Bool(flipVertical, element.Context("flipVertical"))));
            return image;
        }

        private const double LargestExactInteger = 9007199254740992;

        // FinishElement: the common props, on the element's own slot.
        private static void Finish(UixElement element, UiSlot slot)
        {
            if (element.Id is not null)
                slot.Id = element.Id;
            if (element.Prop("name") is { } name)
                slot.Name = String(name, element.Context("name"));
            if (element.Prop("active") is { } active)
                slot.Members["Active"] = UiBuilder.Bool(Bool(active, element.Context("active")));
            if (slot.Get("RectTransform") is { } rect)
                foreach (var member in new[] { "anchorMin", "anchorMax", "offsetMin", "offsetMax", "pivot" })
                    if (element.Prop(member) is { } value)
                        rect.Set(char.ToUpperInvariant(member[0]) + member[1..], Float2(value, element.Context(member)).Text);
            if (BoolProp(element, "ignoreLayout"))
                slot.GetOrAttach("IgnoreLayout");
            if (element.Prop("fitContent") is { } fit)
            {
                string mode = String(fit, element.Context("fitContent")).ToLowerInvariant();
                if (!FitModes.Contains(mode))
                    throw new UixSpecException([$"{element.Context("fitContent")}: '{mode}'; valid: horizontal, vertical, both, none"]);
                slot.GetOrAttach("ContentSizeFitter")
                    .Set("HorizontalFit", mode is "horizontal" or "both" ? "PreferredSize" : "Disabled")
                    .Set("VerticalFit", mode is "vertical" or "both" ? "PreferredSize" : "Disabled");
            }
        }

        // A layout child placed through LayoutTarget pushes no root, so nesting unwinds to a slot.
        private static void UnwindTo(UiBuilder ui, UiSlot outerRoot)
        {
            while (!ui.IsAtRoot && ui.Root != outerRoot)
                ui.NestOut();
        }
    }
}
