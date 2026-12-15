using System.Text.Json;
using System.Text.Json.Nodes;
using static Resonite.Objects.Uix.UixValues;
using RcodeText = Resonite.Objects.Text.RcodeText;

namespace Resonite.Objects.Uix;

// Its own choices: a backstop only when asked, and the world-shared text assets Text.OnAttach points at made in
// the object's own Assets slot, since a record that drops them shows no text.
/// <summary>Writes a UI spec as Resonite Code, each element made with the UIBuilder calls buildUIX makes it with.</summary>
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

    // TextRenderHelper.InitializeCoreFont with Poppins Medium, in its order: the main font, then its fallbacks.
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

    private static readonly string[] SpriteKeys = ["url", "borders", "scale", "fixedSize", "filterMode"];
    private static readonly string[] BackstopKeys = ["color", "depth"];
    private static readonly string[] FitModes = ["vertical", "horizontal", "both", "none"];

    public static string Write(UixDocument document) => new Build(document).Text();

    private sealed class Build(UixDocument document)
    {
        private readonly Dictionary<string, UiComponent> _fonts = new(StringComparer.Ordinal);
        private UiSlot? _holder;
        private UiComponent? _defaultFont;
        private bool _fallbackFonts = true;
        private UiComponent? _defaultTextMaterial;
        private UiSlot _canvas = null!;

        public string Text()
        {
            var ui = CreateCanvas(document.Root);
            foreach (var child in document.Root.Children)
                Element(ui, child);
            return UiTreeText.Write(_canvas);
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
                // LookAtUser.OnAttach drives the slot's rotation; canvas content faces -Z, so Invert turns it to the user.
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

            if (container)
            {
                var outerRoot = ui.Root;
                var slot = Container(ui, element);
                Finish(element, slot);
                ui.Style.Sizes = sizesBefore;
                foreach (var child in element.Children)
                    Element(ui, child);
                UnwindTo(ui, outerRoot);
            }
            else
            {
                Finish(element, Leaf(ui, element));
            }
            ui.PopStyle();
        }

        private UiSlot Container(UiBuilder ui, UixElement element)
        {
            switch (element.Type)
            {
                case "panel":
                {
                    var color = element.Prop("color") is { } colorNode ? Color(colorNode, element.Context("color")) : Named("background");
                    var image = ui.Panel(color);
                    if (element.Prop("sprite") is { } sprite)
                        image.Set("Sprite", Sprite(sprite, image.Slot, element, "sprite").Reference).Set("NineSliceSizing", NineSlice(element));
                    return image.Slot;
                }
                case "overlay":
                    return ui.OverlappingLayout(Padding(element), ChildAlignment(element)).Slot;
                case "vstack" or "hstack":
                {
                    float spacing = element.Prop("spacing") is { } spacingNode ? Number(spacingNode, element.Context("spacing")) : 0f;
                    var layout = element.Type == "vstack"
                        ? ui.VerticalLayout(spacing, Padding(element), ChildAlignment(element))
                        : ui.HorizontalLayout(spacing, Padding(element), ChildAlignment(element));
                    // forceExpand* belong to this layout, so they are set on it and never on the style its children inherit.
                    if (element.Prop("forceExpandWidth") is { } width)
                        layout.Set("ForceExpandWidth", UiBuilder.Bool(Bool(width, element.Context("forceExpandWidth"))));
                    if (element.Prop("forceExpandHeight") is { } height)
                        layout.Set("ForceExpandHeight", UiBuilder.Bool(Bool(height, element.Context("forceExpandHeight"))));
                    return layout.Slot;
                }
                case "grid":
                {
                    var cell = element.Prop("cellSize") is { } cellNode ? Float2(cellNode, element.Context("cellSize")) : new UiFloat2(64, 64);
                    var spacing = element.Prop("spacing") is { } spacingNode ? Float2(spacingNode, element.Context("spacing")) : UiFloat2.Zero;
                    return ui.GridLayout(cell, spacing, ChildAlignment(element) ?? UiAlignment.MiddleCenter).Slot;
                }
                case "scroll":
                {
                    string fit = element.Prop("fit") is { } fitNode ? String(fitNode, element.Context("fit")).ToLowerInvariant() : "vertical";
                    if (!FitModes.Contains(fit))
                        throw new UixSpecException([$"{element.Context("fit")}: '{fit}'; valid: {string.Join(", ", FitModes)}"]);
                    var alignment = element.Prop("alignment") is { } alignNode ? Alignment(alignNode, element.Context("alignment")) : (UiAlignment?)null;
                    var scroll = ui.ScrollArea(alignment);
                    // The content rect is the viewport's size until a fitter grows it, so taller content would never scroll.
                    if (fit != "none")
                        ui.Root.Attach("ContentSizeFitter")
                            .Set("VerticalFit", fit is "vertical" or "both" ? "PreferredSize" : "Disabled")
                            .Set("HorizontalFit", fit is "horizontal" or "both" ? "PreferredSize" : "Disabled");
                    // A press inside a scroll area counts only when it starts and ends on one button, so a drag scrolls.
                    if (element.Prop("lockIn") is not { } lockIn || Bool(lockIn, element.Context("lockIn")))
                        ui.Style.RequireLockInToPress = true;
                    return scroll.Slot.Parent!;
                }
                default:
                    throw new InvalidOperationException($"{element.Type} is not a container");
            }
        }

        private UiSlot Leaf(UiBuilder ui, UixElement element)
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
                    return spacer;
                }
                case "text":
                    return TextElement(ui, element);
                case "image":
                    return ImageElement(ui, element);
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
                    return raw.Slot;
                }
                default:
                    throw new InvalidOperationException($"{element.Type} is not a leaf");
            }
        }

        private UiSlot TextElement(UiBuilder ui, UixElement element)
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
            return text.Slot;
        }

        private UiSlot ImageElement(UiBuilder ui, UixElement element)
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
            return image.Slot;
        }

        // The world-shared assets Text.OnAttach left on a text, made once in the holder: the material always, the
        // default font only when the text kept it.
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

        // A sprite is a URL, or {url, borders, scale, fixedSize, filterMode}; its texture and provider go on the holder slot.
        private static UiComponent Sprite(JsonNode sprite, UiSlot holder, UixElement element, string key)
        {
            string context = element.Context(key);
            if (sprite.GetValueKind() == JsonValueKind.String)
                return holder.Attach("SpriteProvider").Set("Texture", AttachTexture(holder, Url(sprite, context)).Reference);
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

        // A RefID names a component in a live world; a saved object has none to look it up in.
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

        // A layout child placed through LayoutTarget pushes no root, so nesting is unwound to the container's parent
        // rather than counted.
        private static void UnwindTo(UiBuilder ui, UiSlot outerRoot)
        {
            while (!ui.IsAtRoot && ui.Root != outerRoot)
                ui.NestOut();
        }
    }
}
