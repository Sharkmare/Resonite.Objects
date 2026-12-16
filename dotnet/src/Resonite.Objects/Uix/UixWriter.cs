using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Code.Catalogs;
using Resonite.Code.Ui;
using static Resonite.Objects.Uix.UixValues;
using RcodeText = Resonite.Objects.Text.RcodeText;

namespace Resonite.Objects.Uix;

// A record without the text assets Text.OnAttach shares shows no text, so they go in the Assets slot.
/// <summary>Writes a UI spec as Resonite Code, each element made with the UIBuilder calls buildUIX uses.</summary>
public static class UixWriter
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

    private sealed class Build(UixDocument document, Catalog? catalog, string? fragmentPrefix)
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
            var size = spec.Prop("size") is { } sizeNode ? Float2(sizeNode, spec.Context("size")) : new UiFloat2(DefaultCanvasWidth, DefaultCanvasHeight);
            float scale = spec.Prop("scale") is { } scaleNode ? Number(scaleNode, spec.Context("scale")) : DefaultCanvasScale;
            _canvas = new UiSlot(document.Name, null) { Id = spec.Id };
            var ui = new UiBuilder(_canvas, size.X, size.Y, scale);
            ApplyStylePreset(ui);
            if (spec.Style is { } style)
            {
                ApplyStyleAssets(ui, style, spec.Label);
                ui.Style.Apply(style, spec.Label);
            }

            if (spec.Prop("fallbackFonts") is { } fallbackNode)
                _fallbackFonts = Bool(fallbackNode, spec.Context("fallbackFonts"));
            bool grabbable = spec.Prop("grabbable") is { } grabNode && Bool(grabNode, spec.Context("grabbable"));
            bool collider = spec.Prop("collider") is { } colliderNode ? Bool(colliderNode, spec.Context("collider")) : grabbable;
            if (collider)
                _canvas.Attach("BoxCollider").Set("Size", $"float3({Float(size.X)}, {Float(size.Y)}, {Float(CanvasColliderDepth)})");
            if (grabbable)
                _canvas.Attach("Grabbable").Set("Scalable", "true");
            if (spec.Prop("billboard") is { } billboard && Bool(billboard, spec.Context("billboard")))
                // LookAtUser.OnAttach drives the rotation, and Invert turns canvas content facing -Z to the user.
                _canvas.Attach("LookAtUser").Set("_rotationDrive", _canvas.Field("Rotation")).Set("TargetAtLocalUser", "true").Set("Invert", "true");
            if (spec.Prop("backstop") is { } backstop)
                Backstop(spec, backstop, size);

            if (spec.Prop("title") is { } titleNode)
            {
                string title = String(titleNode, spec.Context("title"));
                float height = spec.Prop("titleHeight") is { } heightNode ? Number(heightNode, spec.Context("titleHeight")) : DefaultTitleHeight;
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

        // buildUIX's tabs without the ButtonValueSet<int> on each tab, a press action Resonite.Code writes.
        private void TabsElement(UiBuilder ui, UixElement element, (float MinWidth, float MinHeight, float PreferredWidth, float PreferredHeight, float FlexibleWidth, float FlexibleHeight) sizesBefore)
        {
            var labels = ((JsonArray)element.Prop("labels")!).Select((label, index) => label is not null && label.GetValueKind() == JsonValueKind.String
                ? label.GetValue<string>() : label?.ToJsonString() ?? "null").ToList();
            int selected = element.Prop("selected") is { } selectedNode ? (int)Double(selectedNode, element.Context("selected")) : 0;
            float tabHeight = element.Prop("tabHeight") is { } heightNode ? Number(heightNode, element.Context("tabHeight")) : DefaultTabHeight;
            float tabSpacing = element.Prop("tabSpacing") is { } spacingNode ? Number(spacingNode, element.Context("tabSpacing")) : DefaultTabSpacing;
            var tabColor = element.Prop("tabColor") is { } tabColorNode ? Color(tabColorNode, element.Context("tabColor")) : Named("button");
            var selectedColor = element.Prop("selectedColor") is { } selectedNodeColor ? Color(selectedNodeColor, element.Context("selectedColor")) : Named("highlight");
            UiColor? tabTextColor = element.Prop("tabTextColor") is { } textNode ? Color(textNode, element.Context("tabTextColor")) : null;

            var outerRoot = ui.Root;
            var outer = ui.VerticalLayout(0f, UiPadding.None, null);
            var selectedField = outer.Slot.Attach("ValueField<int>").Set("Value", selected.ToString(CultureInfo.InvariantCulture));

            ui.PushStyle();
            ui.Style.MinHeight = tabHeight;
            ui.Style.PreferredHeight = tabHeight;
            ui.Style.FlexibleHeight = 0f;
            ui.HorizontalLayout(tabSpacing, UiPadding.None, null);
            for (int index = 0; index < labels.Count; index++)
            {
                int textsBefore = ui.Texts.Count;
                var button = ui.Button(labels[index], null, tabColor, UiColor.White);
                foreach (var text in ui.Texts.Skip(textsBefore).ToList())
                    FinishText(text);
                SelectedLook(ui, button, "int", selectedField.Field("Value"), index.ToString(CultureInfo.InvariantCulture), selectedColor, tabColor);
                if (tabTextColor is { } color && UiBuilder.FirstText(button.Slot) is { } label)
                    ui.WriteColor(label, "Color", color);
            }
            ui.NestOut();
            ui.PopStyle();

            ui.PushStyle();
            ui.Style.FlexibleHeight = 1f;
            ui.Style.MinHeight = 0f;
            ui.Style.PreferredHeight = -1f;
            var host = ui.OverlappingLayout(UiPadding.None, null);
            ui.PopStyle();

            Finish(element, outer.Slot);
            Register(element, outer.Slot, outer);
            ui.Style.Sizes = sizesBefore;
            foreach (var page in element.Children)
                Element(ui, page);
            UnwindTo(ui, outerRoot);
            for (int index = 0; index < host.Slot.Children.Count; index++)
                host.Slot.Children[index].Attach("ValueEqualityDriver<int>").Set("TargetValue", selectedField.Field("Value"))
                    .Set("Reference", index.ToString(CultureInfo.InvariantCulture)).Set("Target", host.Slot.Children[index].Field("Active"));
        }

        // NormalColor follows whether the button's value is the field's, so the chosen option shows.
        private static void SelectedLook(UiBuilder ui, UiComponent button, string valueType, UiReference field, string value, UiColor selectedColor, UiColor color)
        {
            var equality = button.Slot.Attach($"ValueEqualityDriver<{valueType}>").Set("TargetValue", field).Set("Reference", value);
            var look = button.Slot.Attach("BooleanValueDriver<colorX>").Set("TrueValue", selectedColor.Text).Set("FalseValue", color.Text);
            equality.Set("Target", look.Field("State"));
            if (ui.ColorDrivers(button).Count == 0)
                throw new UixSpecException(["a tab or option button has no colour driver; Button.OnAttach makes one when the button has an image"]);
            look.Set("TargetField", button.Field("ColorDrivers[0].NormalColor"));
            button.Set("BaseColor", UiColor.White.Text);
        }

        // buildUIX's dropdown less its ButtonToggle and ButtonValueSets, the presses Resonite.Code writes.
        private (UiSlot Slot, UiComponent Main) DropdownElement(UiBuilder ui, UixElement element)
        {
            string valueType = element.Prop("valueType") is { } typeNode ? String(typeNode, element.Context("valueType")) : "string";
            float height = element.Prop("height") is { } heightNode ? Number(heightNode, element.Context("height")) : DefaultDropdownHeight;
            float optionHeight = element.Prop("optionHeight") is { } optionNode ? Number(optionNode, element.Context("optionHeight")) : DefaultControlHeight;
            float optionSpacing = element.Prop("optionSpacing") is { } spacingNode ? Number(spacingNode, element.Context("optionSpacing")) : DefaultOptionSpacing;
            float listGap = element.Prop("listGap") is { } gapNode ? Number(gapNode, element.Context("listGap")) : DefaultListGap;
            var headerColor = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : Named("button");
            var optionColor = element.Prop("optionColor") is { } optionColorNode ? Color(optionColorNode, element.Context("optionColor")) : Named("mid");
            var selectedColor = element.Prop("selectedColor") is { } selectedNode ? Color(selectedNode, element.Context("selectedColor")) : Named("highlight");
            bool open = element.Prop("open") is { } openNode && Bool(openNode, element.Context("open"));

            var labels = new List<string>();
            var values = new List<string>();
            var options = (JsonArray)element.Prop("options")!;
            for (int index = 0; index < options.Count; index++)
            {
                string context = $"{element.Context("options")}[{index}]";
                if (options[index] is JsonObject option)
                {
                    labels.Add(String(option["label"], context + ".label"));
                    values.Add(Literal(valueType, option["value"] ?? option["label"]!, context + (option.ContainsKey("value") ? ".value" : ".label")));
                }
                else
                {
                    var node = options[index] ?? throw new UixSpecException([$"{context} is null"]);
                    labels.Add(node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString());
                    values.Add(Literal(valueType, node, context));
                }
            }

            var column = ui.VerticalLayout(listGap, UiPadding.None, null);
            UiReference field;
            UiComponent main;
            string? current = element.Prop("value") is { } valueNode ? Literal(valueType, valueNode, element.Context("value")) : null;
            if (element.Bind is not null)
            {
                if (current is null && element.Bind["dynvar"] is null)
                    throw new UixSpecException([$"element '{element.Label}': a dropdown bound to another element needs props.value, the option it shows; the writer does not read the bound field"]);
                field = BindField(element, column.Slot, valueType, null);
                main = column;
            }
            else
            {
                main = column.Slot.Attach($"ValueField<{valueType}>");
                field = main.Field("Value");
            }
            if (current is not null)
                SetField(field, current);
            current ??= DefaultLiteral(valueType);
            int shown = values.IndexOf(current!);
            string headerLabel = labels[shown >= 0 ? shown : 0];

            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            ui.Button(headerLabel, null, headerColor, UiColor.White);
            ui.PopStyle();

            ui.PushStyle();
            float listHeight = optionHeight * labels.Count + optionSpacing * Math.Max(0, labels.Count - 1);
            ui.Style.MinHeight = listHeight;
            ui.Style.PreferredHeight = listHeight;
            ui.Style.FlexibleHeight = 0f;
            var list = ui.VerticalLayout(optionSpacing, UiPadding.None, null);
            ui.PopStyle();
            list.Slot.Members["Active"] = UiBuilder.Bool(open);

            ui.PushStyle();
            ui.Style.MinHeight = optionHeight;
            ui.Style.PreferredHeight = optionHeight;
            ui.Style.FlexibleHeight = 0f;
            for (int index = 0; index < labels.Count; index++)
            {
                var button = ui.Button(labels[index], null, optionColor, UiColor.White);
                SelectedLook(ui, button, valueType, field, values[index], selectedColor, optionColor);
            }
            ui.PopStyle();
            ui.NestOut();
            return (column.Slot, main);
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

        // default(T) as a literal: a string's is null, which no option equals.
        private static string? DefaultLiteral(string valueType) => valueType switch
        {
            "string" => null,
            "bool" => "false",
            _ => TypedNumber(valueType, 0),
        };

        private void Register(UixElement element, UiSlot slot, UiComponent main)
        {
            _slots[element] = slot;
            if (element.Id is not null)
                _built[element.Id] = (slot, main);
        }

        // The engine shares these sprites, so each is made once in the holder, in the engine's order.
        private void LocalizeSprites(UiBuilder ui, string type)
        {
            if (type is "button" or "checkbox" or "slider" && ui.Style.ButtonSprite is UiWorldShared)
                ui.Style.ButtonSprite = LocalSprite(ButtonSpriteUrl, uncompressed: false, filterMode: null, radiant: true);
            if (type is "textField" && ui.Style.TextFieldSprite is UiWorldShared)
                ui.Style.TextFieldSprite = LocalSprite(TextFieldSpriteUrl, uncompressed: false, filterMode: "Anisotropic", radiant: true);
            if (type is "slider" or "radio" && ui.CircleSprite is UiWorldShared)
                ui.CircleSprite = LocalSprite(CircleSpriteUrl, uncompressed: true, filterMode: null, radiant: false);
            if (type is "checkbox" && ui.CheckSprite is UiWorldShared)
                ui.CheckSprite = LocalSprite(CheckSpriteUrl, uncompressed: true, filterMode: null, radiant: false);
        }

        // GetSharedComponentOrCreate attaches the provider, then its delegate attaches the clamped texture.
        private UiComponent LocalSprite(string url, bool uncompressed, string? filterMode, bool radiant)
        {
            if (_sprites.TryGetValue(url, out var made))
                return made;
            var holder = Holder();
            var provider = holder.Attach("SpriteProvider");
            var texture = holder.Attach("StaticTexture2D").Set("URL", RcodeText.String(url)).Set("Uncompressed", UiBuilder.Bool(uncompressed))
                .Set("DirectLoad", "false").Set("WrapModeU", "Clamp").Set("WrapModeV", "Clamp").Set("MaxSize", "null");
            if (filterMode is not null)
                texture.Set("FilterMode", filterMode);
            provider.Set("Texture", texture.Reference);
            if (radiant)
            {
                float border = RadiantSpriteBorder;
                provider.Set("Borders", new UiFloat4(border, border, border, border).Text).Set("FixedSize", Float(RadiantSpriteFixedSize));
            }
            return _sprites[url] = provider;
        }

        private (UiSlot Slot, UiComponent Main) Container(UiBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "panel":
                {
                    var color = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : Named("background");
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
                    float spacing = element.Prop("spacing") is { } spacingNode ? Number(spacingNode, element.Context("spacing")) : 0f;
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
                    var cell = element.Prop("cellSize") is { } cellNode ? Float2(cellNode, element.Context("cellSize")) : new UiFloat2(64, 64);
                    var spacing = element.Prop("spacing") is { } spacingNode ? Float2(spacingNode, element.Context("spacing")) : UiFloat2.Zero;
                    var grid = ui.GridLayout(cell, spacing, ChildAlignment(element) ?? UiAlignment.MiddleCenter);
                    return (grid.Slot, grid);
                }
                case "scroll":
                {
                    string fit = element.Prop("fit") is { } fitNode ? String(fitNode, element.Context("fit")).ToLowerInvariant() : "vertical";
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
                    if (element.Prop("lockIn") is not { } lockIn || Bool(lockIn, element.Context("lockIn")))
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
                    float size = element.Prop("size") is { } sizeNode ? Number(sizeNode, element.Context("size")) : DefaultSpacerSize;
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
                    var color = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : UiColor.White;
                    bool preserve = element.Prop("preserveAspect") is { } preserveNode && Bool(preserveNode, element.Context("preserveAspect"));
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
            string content = element.Prop("content") is { } contentNode ? String(contentNode, element.Context("content")) : "";
            bool autoSize = element.Prop("autoSize") is { } autoNode && Bool(autoNode, element.Context("autoSize"));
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
            var color = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : UiColor.White;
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

        // As buildUIX, an icon's slot is made first for ForceNext and its tint written after, by the hook.
        private UiComponent ButtonElement(UiBuilder ui, UixElement element)
        {
            string label = element.Prop("label") is { } labelNode ? String(labelNode, element.Context("label")) : "";
            UiColor? tint = element.Prop("tint") is { } tintNode ? Color(tintNode, element.Context("tint")) : null;
            UiComponent button;
            if (element.Prop("icon") is { } iconNode)
            {
                var iconTint = element.Prop("iconTint") is { } iconTintNode ? Color(iconTintNode, element.Context("iconTint")) : UiColor.White;
                float split = element.Prop("textSplit") is { } splitNode ? Number(splitNode, element.Context("textSplit")) : DefaultTextSplit;
                var slot = ui.Empty("Button");
                var sprite = Sprite(iconNode, slot, element, "icon");
                ui.ForceNext = slot;
                button = label.Length == 0 ? ui.Button(null, sprite, tint, iconTint) : ui.Button(label, sprite, null, iconTint, split);
                if (tint is { } given)
                    ui.WriteColor(slot.Get("Image")!, "Tint", given);
            }
            else
            {
                if (element.Has("iconTint") || element.Has("textSplit"))
                    throw new UixSpecException([$"element '{element.Label}': props.iconTint and props.textSplit shape an icon, and there is no props.icon"]);
                button = ui.Button(label, null, tint, UiColor.White);
            }
            if (element.Prop("labelColor") is { } labelColor && UiBuilder.FirstText(button.Slot) is { } text)
                ui.WriteColor(text, "Color", Color(labelColor, element.Context("labelColor")));
            if (element.Prop("colors") is { } colors)
                ButtonColors(ui, button, colors, element);
            return button;
        }

        // The tint renders as BaseColor times the driver's colour, so BaseColor stays white.
        private static void ButtonColors(UiBuilder ui, UiComponent button, JsonNode colors, UixElement element)
        {
            string context = element.Context("colors");
            if (colors is not JsonObject given)
                throw new UixSpecException([$"{context} is an object with any of {string.Join(", ", ButtonColorKeys)}"]);
            var driver = ui.ColorDrivers(button)[0];
            button.Set("BaseColor", UiColor.White.Text);
            foreach (var (key, value) in given)
            {
                var color = Color(value, $"{context}.{key}");
                switch (key.ToLowerInvariant())
                {
                    case "normal": driver.Set("NormalColor", color); break;
                    case "highlight": driver.Set("HighlightColor", color); break;
                    case "press": driver.Set("PressColor", color); break;
                    case "disabled": driver.Set("DisabledColor", color); break;
                    default: throw new UixSpecException([$"{context}.{key} is not a button colour; valid: {string.Join(", ", ButtonColorKeys)}"]);
                }
            }
        }

        private UiComponent SliderElement(UiBuilder ui, UixElement element)
        {
            string valueType = element.Prop("valueType") is { } typeNode ? String(typeNode, element.Context("valueType")) : "float";
            float height = element.Prop("height") is { } heightNode ? Number(heightNode, element.Context("height")) : DefaultControlHeight;
            double min = element.Prop("min") is { } minNode ? Double(minNode, element.Context("min")) : 0.0;
            double max = element.Prop("max") is { } maxNode ? Double(maxNode, element.Context("max")) : 1.0;
            double value = element.Prop("value") is { } valueNode ? Double(valueNode, element.Context("value")) : min;
            bool integers = element.Prop("integers") is { } integersNode && Bool(integersNode, element.Context("integers"));
            var slider = ui.Slider(valueType, height, TypedNumber(valueType, value), TypedNumber(valueType, min), TypedNumber(valueType, max), integers);
            if (element.Bind is not null)
            {
                var field = BindField(element, slider.Slot, valueType, TypedNumber(valueType, value));
                ValueCopy(slider.Slot, valueType, slider.Field("Value"), field, writeBack: true);
            }
            return slider;
        }

        private UiComponent CheckboxElement(UiBuilder ui, UixElement element)
        {
            bool state = element.Prop("state") is { } stateNode && Bool(stateNode, element.Context("state"));
            UiComponent checkbox;
            if (element.Prop("label") is { } labelNode)
            {
                bool labelFirst = element.Prop("labelFirst") is not { } firstNode || Bool(firstNode, element.Context("labelFirst"));
                checkbox = ui.Checkbox(String(labelNode, element.Context("label")), state, labelFirst);
            }
            else
            {
                if (element.Has("labelFirst"))
                    throw new UixSpecException([$"{element.Context("labelFirst")} places a label, and there is no props.label"]);
                checkbox = ui.Checkbox(state);
            }
            if (element.Bind is not null)
                checkbox.Set("TargetState", BindField(element, checkbox.Slot, "bool", UiBuilder.Bool(state)));
            return checkbox;
        }

        private UiComponent TextFieldElement(UiBuilder ui, UixElement element)
        {
            string text = element.Prop("text") is { } textNode ? String(textNode, element.Context("text")) : "";
            string? prompt = element.Prop("prompt") is { } promptNode ? String(promptNode, element.Context("prompt")) : null;
            bool richText = element.Prop("richText") is { } richNode && Bool(richNode, element.Context("richText"));
            var textField = ui.TextField(text, richText, prompt);
            var label = UiBuilder.FirstText(textField.Slot)!;
            if (element.Prop("password") is { } passwordNode && Bool(passwordNode, element.Context("password")))
                label.Set("MaskPattern", RcodeText.String("*"));
            if (element.Bind is not null)
            {
                var field = BindField(element, textField.Slot, "string", RcodeText.String(text));
                ValueCopy(textField.Slot, "string", label.Field("Content"), field, writeBack: true);
            }
            return textField;
        }

        // The ProgressBar drives its fill image's anchors, and a bind drives the bar one way.
        private (UiSlot Slot, UiComponent Main) ProgressBarElement(UiBuilder ui, UixElement element)
        {
            float height = element.Prop("height") is { } heightNode ? Number(heightNode, element.Context("height")) : DefaultControlHeight;
            float value = element.Prop("value") is { } valueNode ? Number(valueNode, element.Context("value")) : 0f;
            var color = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : Named("dark");
            var fillColor = element.Prop("fillColor") is { } fillNode ? Color(fillNode, element.Context("fillColor")) : Named("highlight");
            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            var background = ui.Panel(color);
            ui.PopStyle();
            var fill = ui.Image(fillColor).Set("InteractionTarget", "false");
            ui.SetRect(fill.Slot, "AnchorMin", UiFloat2.Zero);
            ui.SetRect(fill.Slot, "AnchorMax", new UiFloat2(Math.Clamp(value, 0f, 1f), 1f));
            ui.SetRect(fill.Slot, "OffsetMin", UiFloat2.Zero);
            ui.SetRect(fill.Slot, "OffsetMax", UiFloat2.Zero);
            var fillRect = fill.Slot.Get("RectTransform")!;
            var bar = UiBuilder.AttachUi(background.Slot, "ProgressBar").Set("AnchorMin", fillRect.Field("AnchorMin")).Set("AnchorMax", fillRect.Field("AnchorMax"));
            if (element.Prop("power") is { } powerNode)
                bar.Set("Power", Float(Number(powerNode, element.Context("power"))));
            bar.Set("Progress", Float(value));
            ui.NestOut();
            if (element.Bind is not null)
                ValueCopy(background.Slot, "float", BindField(element, background.Slot, "float", Float(value)), bar.Field("Progress"), writeBack: false);
            return (background.Slot, bar);
        }

        // The slot comes first so a dynvar bind has a home before the ValueRadio exists.
        private (UiSlot Slot, UiComponent Main) RadioElement(UiBuilder ui, UixElement element)
        {
            string valueType = String(element.Prop("valueType"), element.Context("valueType"));
            string? label = element.Prop("label") is { } labelNode ? String(labelNode, element.Context("label")) : null;
            var slot = ui.Empty("Radio");
            var field = BindField(element, slot, valueType, null);
            string option = Literal(valueType, element.Prop("value")!, element.Context("value"));
            float size = Math.Max(ui.Style.MinHeight, ui.Style.PreferredHeight);
            if (size <= 0f)
                size = DefaultControlHeight;
            if (label is not null)
                ui.NestInto(slot);
            else
                ui.ForceNext = slot;
            var radio = ui.ValueRadio(valueType, field, option);
            if (label is not null)
            {
                var strip = radio.Slot.Parent == slot ? radio.Slot : radio.Slot.Parent!;
                ui.SetRect(strip, "AnchorMin", UiFloat2.Zero);
                ui.SetRect(strip, "AnchorMax", new UiFloat2(0f, 1f));
                ui.SetRect(strip, "OffsetMin", UiFloat2.Zero);
                ui.SetRect(strip, "OffsetMax", new UiFloat2(size, 0f));
                var text = ui.Text(label, bestFit: true, UiAlignment.MiddleLeft);
                ui.SetRect(text.Slot, "AnchorMin", UiFloat2.Zero);
                ui.SetRect(text.Slot, "AnchorMax", UiFloat2.One);
                ui.SetRect(text.Slot, "OffsetMin", new UiFloat2(size + RadioLabelGap, 0f));
                ui.SetRect(text.Slot, "OffsetMax", UiFloat2.Zero);
                ui.NestOut();
            }
            return (slot, radio);
        }

        // ValueCopy<T> drives Target from Source, and WriteBack sends a write to Target back to Source.
        private static void ValueCopy(UiSlot slot, string valueType, UiReference source, UiReference target, bool writeBack) =>
            slot.Attach($"ValueCopy<{valueType}>").Set("Source", source).Set("Target", target).Set("WriteBack", UiBuilder.Bool(writeBack));

        // Only elements built earlier can be bound, since the writer resolves an id as it goes.
        private UiReference BindField(UixElement element, UiSlot slot, string valueType, string? initial)
        {
            var bind = element.Bind!;
            string context = $"element '{element.Label}' bind";
            if (bind["dynvar"] is { } dynvarNode)
            {
                var variable = slot.Attach($"DynamicValueVariable<{valueType}>").Set("VariableName", RcodeText.String(String(dynvarNode, context + ".dynvar")));
                if (initial is not null)
                    variable.Set("Value", initial);
                return variable.Field("Value");
            }
            string target = String(bind["targetId"], context + ".targetId")[1..];
            bool wantSlot = false;
            if (target.IndexOf(':') is var colon and >= 0)
            {
                if (target[(colon + 1)..] != "slot")
                    throw new UixSpecException([$"{context}.targetId '#{target}': only the ':slot' suffix is supported"]);
                target = target[..colon];
                wantSlot = true;
            }
            if (!_built.TryGetValue(target, out var built))
                throw new UixSpecException([$"{context}.targetId '#{target}': no element with id '{target}' is built yet; ids are declared earlier in the spec (built so far: {(_built.Count == 0 ? "none" : string.Join(", ", _built.Keys))})"]);
            string? member = bind["member"] is { } memberNode ? String(memberNode, context + ".member") : null;
            if (member is null)
                throw new UixSpecException([$"{context}.targetId '#{target}' names a {(wantSlot ? "slot" : built.Main.Type)}, not a field; add 'member'"]);
            if (wantSlot)
                return built.Slot.Field(member is "ActiveSelf" or "ActiveSelf_Field" ? "Active" : member);
            return built.Main.Field(member);
        }

        private static string TypedNumber(string valueType, double value) => valueType switch
        {
            "float" => Float((float)value),
            "double" => RcodeText.Double(value) ?? throw new UixSpecException([$"{value} is not a finite number"]),
            "int" => ((int)value).ToString(CultureInfo.InvariantCulture),
            _ => ((long)value).ToString(CultureInfo.InvariantCulture),
        };

        private static double Double(JsonNode node, string context) =>
            node.GetValueKind() == JsonValueKind.Number ? node.GetValue<double>() : throw new UixSpecException([$"{context} is a number"]);

        // A radio's option, as its value type writes it.
        private static string Literal(string valueType, JsonNode node, string context)
        {
            switch (valueType)
            {
                case "bool":
                    return UiBuilder.Bool(Bool(node, context));
                case "string":
                    return RcodeText.String(node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString());
                case "int" or "long":
                    if (node.GetValueKind() == JsonValueKind.Number && node.AsValue().TryGetValue(out long whole) && (valueType == "long" || whole is >= int.MinValue and <= int.MaxValue))
                        return whole.ToString(CultureInfo.InvariantCulture);
                    throw new UixSpecException([$"{context} is not an {valueType}"]);
                default:
                    return TypedNumber(valueType, Double(node, context));
            }
        }

        // The world-shared assets Text.OnAttach left: the material always, the font only when kept.
        private void FinishText(UiComponent text)
        {
            _defaultTextMaterial ??= Holder().Attach("UI_TextUnlitMaterial").Set("Sidedness", "Front");
            text.Set("Materials", new List<object?> { _defaultTextMaterial.Reference });
            if (ReferenceEquals(text.Members["Font"], UiBuilder.DefaultFont))
                text.Set("Font", DefaultFontChain().Reference);
        }

        private UiComponent DefaultFontChain()
        {
            if (_defaultFont is not null)
                return _defaultFont;
            var holder = Holder();
            _defaultFont = holder.Attach("FontChain");
            // props.fallbackFonts false drops the Noto fallbacks, and with them every glyph Poppins lacks.
            var fonts = DefaultFontUrls.Take(_fallbackFonts ? DefaultFontUrls.Length : 1).Select(url => holder.Attach("StaticFont").Set("URL", RcodeText.String(url)).Reference).ToList();
            _defaultFont.Set("MainFont", fonts[0]).Set("FallbackFonts", fonts.Skip(1).Cast<object?>().ToList());
            return _defaultFont;
        }

        // A font URL is a StaticFont behind a FontChain, made once per URL in the holder.
        private UiComponent Font(string url)
        {
            if (_fonts.TryGetValue(url, out var chain))
                return chain;
            var holder = Holder();
            var font = holder.Attach("StaticFont").Set("URL", RcodeText.String(url));
            return _fonts[url] = holder.Attach("FontChain").Set("MainFont", font.Reference);
        }

        private void ApplyStyleAssets(UiBuilder ui, JsonObject style, string label)
        {
            var key = style.Select(entry => entry.Key).FirstOrDefault(name => name.Equals("font", StringComparison.OrdinalIgnoreCase));
            if (key is not null && style[key] is { } fontNode)
                ui.Style.Font = Font(Url(fontNode, $"element '{label}' style.{key}"));
        }

        private UiSlot Holder() => _holder ??= _canvas.AddSlot(AssetHolderName);

        // A sprite is a URL or {url, borders, scale, fixedSize, filterMode}, its assets on the holder slot.
        private static UiComponent Sprite(JsonNode sprite, UiSlot holder, UixElement element, string key)
        {
            string context = element.Context(key);
            if (sprite.GetValueKind() == JsonValueKind.String)
            {
                var urlTexture = AttachTexture(holder, Url(sprite, context));
                return holder.Attach("SpriteProvider").Set("Texture", urlTexture.Reference);
            }
            if (sprite is not JsonObject spec)
                throw new UixSpecException([$"{context}: a sprite is a URL or {{url, borders?, scale?, fixedSize?, filterMode?}}"]);
            foreach (var (name, _) in spec)
                if (!SpriteKeys.Contains(name))
                    throw new UixSpecException([$"{context}: unknown sprite key '{name}'; valid keys: {string.Join(", ", SpriteKeys)}"]);
            var texture = AttachTexture(holder, Url(spec["url"] ?? throw new UixSpecException([$"{context} needs a url"]), context + ".url"));
            var provider = holder.Attach("SpriteProvider").Set("Texture", texture.Reference);
            if (spec["filterMode"] is { } filter)
                texture.Set("FilterMode", EnumName(filter, TextureFilterModes, "filterMode", context + ".filterMode"));
            if (spec["borders"] is { } borders)
                provider.Set("Borders", Float4(borders, context + ".borders").Text);
            if (spec["scale"] is { } scale)
                provider.Set("Scale", Float(Number(scale, context + ".scale")));
            if (spec["fixedSize"] is { } fixedSize)
                provider.Set("FixedSize", Float(Number(fixedSize, context + ".fixedSize")));
            return provider;
        }

        private static UiComponent AttachTexture(UiSlot slot, string url) => slot.Attach("StaticTexture2D").Set("URL", RcodeText.String(url));

        // A RefID names a component in a live world, and a saved object has none to look it up in.
        private static string Url(JsonNode node, string context)
        {
            string text = String(node, context);
            return Uri.TryCreate(text, UriKind.Absolute, out _)
                ? text
                : throw new UixSpecException([$"{context}: '{text}' is not an absolute URL (resdb:///..., https://...)"]);
        }

        private static string NineSlice(UixElement element) =>
            element.Prop("nineSlice") is { } node ? EnumName(node, NineSliceSizings, "nineSlice", element.Context("nineSlice")) : "FixedSize";

        private static UiPadding Padding(UixElement element) =>
            element.Prop("padding") is { } node ? UixValues.Padding(node, element.Context("padding")) : UiPadding.None;

        private static UiAlignment? ChildAlignment(UixElement element) =>
            element.Prop("childAlignment") is { } node ? Alignment(node, element.Context("childAlignment")) : null;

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
            if (element.Prop("ignoreLayout") is { } ignore && Bool(ignore, element.Context("ignoreLayout")))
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
