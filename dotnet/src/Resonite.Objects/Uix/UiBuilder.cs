using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

/// <summary>FrooxEngine.UIX.UIBuilder over a UiSlot tree, with what each component's OnAttach adds.</summary>
internal sealed class UiBuilder
{
    public static readonly UiWorldShared DefaultFont = new("default font (World.GetDefaultFont)");
    public static readonly UiWorldShared DefaultTextMaterial = new("default text material (Text.GetDefaultMaterial)");

    private static readonly string[] LayoutTypes = ["HorizontalLayout", "VerticalLayout", "GridLayout", "OverlappingLayout"];

    private readonly Stack<UiSlot> _roots = new();
    private readonly Stack<UiStyle> _styles = new();
    private bool _rootIsLayout;

    // UIBuilder(Slot root, float canvasWidth, float canvasHeight, float canvasScale)
    public UiBuilder(UiSlot root, float canvasWidth, float canvasHeight, float canvasScale)
    {
        _styles.Push(new UiStyle());
        Canvas = AttachCanvas(root);
        Canvas.Set("Size", new UiFloat2(canvasWidth, canvasHeight).Text);
        root.Members["Scale"] = $"float3({Float(canvasScale)}, {Float(canvasScale)}, {Float(canvasScale)})";
        _roots.Push(root);
    }

    public UiComponent Canvas { get; }
    public UiSlot Root => _roots.Peek();
    public UiSlot? Current { get; private set; }
    public UiSlot? LayoutTarget { get; private set; }
    public bool IsAtRoot => _roots.Count <= 1;
    public UiStyle Style => _styles.Peek();

    // Canvas.OnAttach: the root RectTransform and a BoxCollider the canvas drives to its size.
    private static UiComponent AttachCanvas(UiSlot root)
    {
        var canvas = root.Attach("Canvas");
        var rect = root.GetOrAttach("RectTransform");
        var collider = root.Attach("BoxCollider");
        collider.Set("Size", "float3(0, 0, 0)").Set("Offset", "float3(0, 0, 0)");
        return canvas.Set("_rootRect", rect.Reference).Set("Collider", collider.Reference)
            .Set("_colliderSize", collider.Field("Size")).Set("_colliderOffset", collider.Field("Offset"));
    }

    // UIComponent.OnAttach gives its slot a RectTransform.
    public static UiComponent AttachUi(UiSlot slot, string type)
    {
        var component = slot.Attach(type);
        slot.GetOrAttach("RectTransform");
        return component;
    }

    public void PushStyle() => _styles.Push(Style.Clone());

    public void PopStyle() => _styles.Pop();

    public void Nest()
    {
        LayoutTarget = null;
        var current = Current ?? throw new InvalidOperationException("No Current element to nest into!");
        if (current != Root)
            _roots.Push(current);
        Current = null;
        Update();
    }

    public void NestInto(UiSlot slot)
    {
        slot.GetOrAttach("RectTransform");
        LayoutTarget = null;
        _roots.Push(slot);
        Current = null;
        Update();
    }

    public void NestOut()
    {
        LayoutTarget = null;
        if (IsAtRoot)
            throw new InvalidOperationException("No more roots to pop, at the top of the canvas.");
        Current = _roots.Pop();
        Update();
    }

    public UiSlot Next(string name)
    {
        LayoutTarget = null;
        Current = Root.AddSlot(name);
        Current.GetOrAttach("RectTransform");
        if (_rootIsLayout && !Style.SupressLayoutElement)
            SetupCurrentAsLayoutElement();
        return Current;
    }

    private void SetupCurrentAsLayoutElement() => Current!.Attach("LayoutElement")
        .Set("MinWidth", Float(Style.MinWidth)).Set("MinHeight", Float(Style.MinHeight))
        .Set("PreferredWidth", Float(Style.PreferredWidth)).Set("PreferredHeight", Float(Style.PreferredHeight))
        .Set("FlexibleWidth", Float(Style.FlexibleWidth)).Set("FlexibleHeight", Float(Style.FlexibleHeight))
        .Set("UseZeroMetrics", Bool(Style.UseZeroMetrics));

    private void NextForLayout(string name)
    {
        if (LayoutTarget is not null)
            Current = LayoutTarget;
        else
            Next(name);
    }

    private void Update() => _rootIsLayout = LayoutTypes.Any(type => Root.Get(type) is not null);

    // Text(in LocaleString text, bool bestFit, Alignment? alignment, bool parseRTF, string nullContent). Text.OnAttach
    // points Font and the first material at world-shared assets, which the writer resolves.
    public UiComponent Text(string content, bool bestFit = true, UiAlignment? alignment = null, bool parseRichText = true, string? nullContent = null)
    {
        Next("Text");
        var text = AttachUi(Current!, "Text").Set("Font", DefaultFont).Set("Materials", new List<object?> { DefaultTextMaterial });
        if (Style.Font is not null)
            text.Set("Font", Style.Font.Reference);
        var align = alignment ?? Style.TextAlignment;
        return text.Set("Content", Objects.Text.RcodeText.String(content))
            .Set("NullContent", nullContent is null ? "null" : Objects.Text.RcodeText.String(nullContent))
            .Set("ParseRichText", Bool(parseRichText))
            .Set("Color", Style.TextColor.Text)
            .Set("HorizontalAutoSize", Bool(bestFit)).Set("VerticalAutoSize", Bool(bestFit))
            .Set("AutoSizeMin", Float(Style.TextAutoSizeMin)).Set("AutoSizeMax", Float(Style.TextAutoSizeMax))
            .Set("LineHeight", Float(Style.TextLineHeight))
            .Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align));
    }

    // Text(in LocaleString text, float size, bool bestFit, Alignment? alignment, bool parseRTF)
    public UiComponent Text(string content, float size, bool bestFit = true, UiAlignment? alignment = null, bool parseRichText = true) =>
        Text(content, bestFit, alignment, parseRichText).Set("Size", Float(size));

    public UiSlot Empty(string name = "Slot")
    {
        Next(name);
        return Current!;
    }

    // Panel(in colorX tint, bool zwrite = false)
    public UiComponent Panel(UiColor tint)
    {
        var image = Image(tint);
        Nest();
        return image;
    }

    // Image(in colorX color, bool zwrite = false), which is Image(null, color)
    public UiComponent Image(UiColor tint) => Image((UiComponent?)null, tint);

    // Image(IAssetProvider<Sprite> sprite, in colorX tint, bool preserveAspect = true)
    public UiComponent Image(UiComponent? sprite, UiColor tint, bool preserveAspect = true)
    {
        Next("Image");
        return AttachUi(Current!, "Image").Set("Tint", tint.Text).Set("Sprite", sprite?.Reference).Set("PreserveAspect", Bool(preserveAspect));
    }

    // Image(Uri url, colorX tint, int? maxSize = null)
    public UiComponent Image(string url, UiColor tint)
    {
        var image = Image(tint);
        return image.Set("Sprite", AttachSprite(Current!, url).Reference);
    }

    // SlotAssets.AttachSprite(url): a clamped StaticTexture2D (AttachTexture, then WrapMode = Clamp) and its sprite.
    private static UiComponent AttachSprite(UiSlot slot, string url)
    {
        var texture = slot.Attach("StaticTexture2D").Set("URL", Objects.Text.RcodeText.String(url))
            .Set("Uncompressed", "false").Set("DirectLoad", "false").Set("WrapModeU", "Clamp").Set("WrapModeV", "Clamp").Set("MaxSize", "null");
        return slot.Attach("SpriteProvider").Set("Texture", texture.Reference);
    }

    // RawImage(IAssetProvider<ITexture2D> texture, in colorX tint, bool preserveAspect): the tint is not written.
    public UiComponent RawImage(UiComponent? texture, bool preserveAspect)
    {
        Next("RawImage");
        return AttachUi(Current!, "RawImage").Set("Texture", texture?.Reference).Set("PreserveAspect", Bool(preserveAspect));
    }

    // Spacer(float size): Width and Height are the size and Flexible -1 while the slot is made, then restored.
    public UiSlot Spacer(float size)
    {
        var saved = Style.Sizes;
        Style.Width = size;
        Style.Height = size;
        Style.FlexibleHeight = -1f;
        Style.FlexibleWidth = -1f;
        var spacer = Empty("Spacer");
        Style.Sizes = saved;
        return spacer;
    }

    // HorizontalLayout(float spacing, float paddingTop, float paddingRight, float paddingBottom, float paddingLeft, Alignment? childAlignment)
    public UiComponent HorizontalLayout(float spacing, UiPadding padding, UiAlignment? childAlignment) =>
        DirectionalLayout("Horizontal Layout", "HorizontalLayout", spacing, padding, childAlignment, null, null);

    // VerticalLayout(float spacing, float paddingTop, ..., Alignment? childAlignment, bool? forceExpandWidth, bool? forceExpandHeight)
    public UiComponent VerticalLayout(float spacing, UiPadding padding, UiAlignment? childAlignment, bool? forceExpandWidth = null, bool? forceExpandHeight = null) =>
        DirectionalLayout("Vertical Layout", "VerticalLayout", spacing, padding, childAlignment, forceExpandWidth, forceExpandHeight);

    private UiComponent DirectionalLayout(string name, string type, float spacing, UiPadding padding, UiAlignment? childAlignment, bool? forceExpandWidth, bool? forceExpandHeight)
    {
        NextForLayout(name);
        var align = childAlignment ?? Style.ChildAlignment;
        var layout = AttachUi(Current!, type).Set("Spacing", Float(spacing));
        SetPadding(layout, padding);
        layout.Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align))
            .Set("ForceExpandHeight", Bool(forceExpandHeight ?? Style.ForceExpandHeight))
            .Set("ForceExpandWidth", Bool(forceExpandWidth ?? Style.ForceExpandWidth));
        Nest();
        return layout;
    }

    // OverlappingLayout(float paddingTop, float paddingRight, float paddingBottom, float paddingLeft, Alignment? childAlignment)
    public UiComponent OverlappingLayout(UiPadding padding, UiAlignment? childAlignment)
    {
        NextForLayout("Overlapping Layout");
        var align = childAlignment ?? Style.ChildAlignment;
        var layout = AttachUi(Current!, "OverlappingLayout");
        SetPadding(layout, padding);
        layout.Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align))
            .Set("ForceExpandHeight", Bool(Style.ForceExpandHeight)).Set("ForceExpandWidth", Bool(Style.ForceExpandWidth));
        Nest();
        return layout;
    }

    // GridLayout(in float2 cellSize, in float2 spacing, Alignment childAlignment)
    public UiComponent GridLayout(UiFloat2 cellSize, UiFloat2 spacing, UiAlignment childAlignment)
    {
        NextForLayout("Grid Layout");
        var grid = AttachUi(Current!, "GridLayout").Set("Spacing", spacing.Text).Set("CellSize", cellSize.Text)
            .Set("HorizontalAlign", LayoutHorizontal(childAlignment)).Set("VerticalAlign", LayoutVertical(childAlignment));
        Nest();
        return grid;
    }

    // ScrollArea(Alignment? alignment): ScrollRect.CreateScrollRect<Image> puts the graphic and mask on the viewport
    // and the ScrollRect on a "Content" child, where the builder then nests.
    public UiComponent ScrollArea(UiAlignment? alignment)
    {
        Next("Scroll Area");
        var viewport = Current!;
        AttachUi(viewport, "Image");
        AttachUi(viewport, "Mask");
        var content = viewport.AddSlot("Content");
        var scroll = AttachUi(content, "ScrollRect");
        if (alignment is { } align)
            scroll.Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align));
        Current = content;
        Nest();
        LayoutTarget = content;
        return scroll;
    }

    // HorizontalHeader(float size, out RectTransform header, out RectTransform content)
    public (UiSlot Header, UiSlot Content) HorizontalHeader(float size)
    {
        var header = Empty("Header");
        var content = Empty("Content");
        header.Get("RectTransform")!.Set("OffsetMin", new UiFloat2(0, -size).Text).Set("AnchorMin", new UiFloat2(0, 1).Text).Set("AnchorMax", UiFloat2.One.Text);
        content.Get("RectTransform")!.Set("OffsetMax", new UiFloat2(0, -size).Text);
        return (header, content);
    }

    private static void SetPadding(UiComponent layout, UiPadding padding) => layout
        .Set("PaddingTop", Float(padding.Top)).Set("PaddingRight", Float(padding.Right))
        .Set("PaddingBottom", Float(padding.Bottom)).Set("PaddingLeft", Float(padding.Left));

    public static string Bool(bool value) => value ? "true" : "false";
}
