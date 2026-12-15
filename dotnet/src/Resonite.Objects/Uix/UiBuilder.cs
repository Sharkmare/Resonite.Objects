using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

/// <summary>FrooxEngine.UIX.UIBuilder over a UiSlot tree, with what each component's OnAttach adds.</summary>
internal sealed class UiBuilder
{
    public static readonly UiWorldShared DefaultFont = new("default font (World.GetDefaultFont)");
    public static readonly UiWorldShared DefaultTextMaterial = new("default text material (Text.GetDefaultMaterial)");
    public static readonly UiWorldShared RadiantButtonSprite = new("RadiantUI button sprite (RadiantUI_Constants.GetButtonSprite)");
    public static readonly UiWorldShared RadiantTextFieldSprite = new("RadiantUI text field sprite (RadiantUI_Constants.GetTextFieldSprite)");
    public static readonly UiWorldShared CircleSpriteShared = new("circle sprite (UIBuilder.CircleSprite)");
    public static readonly UiWorldShared CheckSpriteShared = new("check sprite (UIBuilder.CheckSprite)");

    private static readonly string[] LayoutTypes = ["HorizontalLayout", "VerticalLayout", "GridLayout", "OverlappingLayout"];

    private readonly Stack<UiSlot> _roots = new();
    private readonly Stack<UiStyle> _styles = new();
    private readonly Dictionary<UiReference, UiFloat2> _float2s = [];
    private readonly Dictionary<UiReference, UiColor> _colors = [];
    private readonly Dictionary<UiReference, UiColorDriver> _colorDrives = [];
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
    public UiSlot? ForceNext { get; set; }

    // UIBuilder.CircleSprite and CheckSprite are world-shared in the engine, so the writer makes its own.
    public object? CircleSprite { get; set; } = CircleSpriteShared;
    public object? CheckSprite { get; set; } = CheckSpriteShared;

    // Every Text made, so the writer can give the ones a control made inside itself their assets.
    public List<UiComponent> Texts { get; } = [];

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
        if (ForceNext is not null)
        {
            Current = ForceNext;
            ForceNext = null;
        }
        else
        {
            Current = Root.AddSlot(name);
            Current.GetOrAttach("RectTransform");
        }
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
        text.Set("Content", Objects.Text.RcodeText.String(content))
            .Set("NullContent", nullContent is null ? "null" : Objects.Text.RcodeText.String(nullContent))
            .Set("ParseRichText", Bool(parseRichText))
            .Set("Color", Color(text, "Color", Style.TextColor))
            .Set("HorizontalAutoSize", Bool(bestFit)).Set("VerticalAutoSize", Bool(bestFit))
            .Set("AutoSizeMin", Float(Style.TextAutoSizeMin)).Set("AutoSizeMax", Float(Style.TextAutoSizeMax))
            .Set("LineHeight", Float(Style.TextLineHeight))
            .Set("HorizontalAlign", LayoutHorizontal(align)).Set("VerticalAlign", LayoutVertical(align));
        Texts.Add(text);
        return text;
    }

    // Text(in LocaleString text, float size, bool bestFit, Alignment? alignment, bool parseRTF)
    public UiComponent Text(string content, float size, bool bestFit = true, UiAlignment? alignment = null, bool parseRichText = true) =>
        Text(content, bestFit, alignment, parseRichText).Set("Size", Float(size));

    public UiSlot Empty(string name = "Slot")
    {
        Next(name);
        return Current!;
    }

    // An empty slot to nest into.
    public UiSlot Panel()
    {
        var panel = Next("Panel");
        Nest();
        return panel;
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
        var image = AttachUi(Current!, "Image");
        return image.Set("Tint", Color(image, "Tint", tint)).Set("Sprite", sprite?.Reference).Set("PreserveAspect", Bool(preserveAspect));
    }

    // The sprite may be one the writer has not resolved yet.
    private UiComponent SpriteImage(object? sprite, UiColor tint)
    {
        var image = Image((UiComponent?)null, tint);
        return image.Set("Sprite", SpriteValue(sprite));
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
        SetRect(header, "OffsetMin", new UiFloat2(0, -size));
        SetRect(header, "AnchorMin", new UiFloat2(0, 1));
        SetRect(header, "AnchorMax", UiFloat2.One);
        SetRect(content, "OffsetMax", new UiFloat2(0, -size));
        return (header, content);
    }

    public (UiSlot Header, UiSlot Content) VerticalHeader(float size)
    {
        var header = Empty("Header");
        var content = Empty("Content");
        SetRect(header, "OffsetMax", new UiFloat2(size, 0));
        SetRect(header, "AnchorMin", UiFloat2.Zero);
        SetRect(header, "AnchorMax", new UiFloat2(0, 1));
        SetRect(content, "OffsetMin", new UiFloat2(size, 0));
        return (header, content);
    }

    public (UiSlot Footer, UiSlot Content) VerticalFooter(float size)
    {
        var content = Empty("Content");
        var footer = Empty("Footer");
        SetRect(footer, "OffsetMin", new UiFloat2(-size, 0));
        SetRect(footer, "AnchorMin", new UiFloat2(1, 0));
        SetRect(footer, "AnchorMax", UiFloat2.One);
        SetRect(content, "OffsetMax", new UiFloat2(-size, 0));
        return (footer, content);
    }

    public (UiSlot Left, UiSlot Right) SplitHorizontally(float proportion, float gap)
    {
        float halfGap = gap * 0.5f;
        var left = Empty("Left");
        var right = Empty("Right");
        SetRect(left, "AnchorMin", UiFloat2.Zero);
        SetRect(left, "AnchorMax", new UiFloat2(proportion - halfGap, 1f));
        SetRect(right, "AnchorMin", new UiFloat2(proportion + halfGap, 0f));
        SetRect(right, "AnchorMax", UiFloat2.One);
        return (left, right);
    }

    // A null text makes no label.
    public UiComponent Button(string? text, UiComponent? sprite, UiColor? tint, UiColor spriteTint, float split = 0.3333333f, float gap = 0.05f)
    {
        Next("Button");
        var image = AttachUi(Current!, "Image");
        image.Set("Tint", Color(image, "Tint", tint ?? Style.ButtonColor));
        if (Style.ButtonSprite is not null)
            image.Set("Sprite", SpriteValue(Style.ButtonSprite)).Set("NineSliceSizing", Style.NineSliceSizing);
        var button = AttachButton(Current!);
        button.Set("PassThroughHorizontalMovement", Bool(Style.PassThroughHorizontalMovement))
            .Set("PassThroughVerticalMovement", Bool(Style.PassThroughVerticalMovement))
            .Set("RequireLockInToPress", Bool(Style.RequireLockInToPress));
        if (Style.DisabledColor is { } disabled)
            ColorDrivers(button)[0].Set("DisabledColor", disabled);
        (UiSlot Left, UiSlot Right)? split2 = null;
        Nest();
        if (sprite is not null && text is not null)
            split2 = SplitHorizontally(split, gap);
        if (sprite is not null)
        {
            if (split2 is { } halves)
                ForceNext = halves.Left;
            var icon = Image((UiComponent?)null, spriteTint).Set("Sprite", sprite.Reference);
            AddFixedPadding(icon.Slot, Style.ButtonIconPadding);
            if (Style.DisabledAlpha is { } alpha)
                SetupTransparentOnDisabled(button, icon.Field("Tint"), alpha);
        }
        if (text is not null)
        {
            if (split2 is { } halves)
                ForceNext = halves.Right;
            var label = Text(text, bestFit: true, Style.ButtonTextAlignment);
            AddFixedPadding(label.Slot, Style.ButtonTextPadding);
            if (Style.DisabledAlpha is { } alpha)
                SetupTransparentOnDisabled(button, label.Field("Color"), alpha);
        }
        NestOut();
        return button;
    }

    // Slider<T>(height, value, min, max, integers, out line, out fillLine, out handle) in UIBuilder.
    public UiComponent Slider(string valueType, float height, string value, string min, string max, bool integers)
    {
        Next("Slider");
        var slider = AttachUi(Current!, $"Slider<{valueType}>").Set("RequireLockInToInteract", "true");
        Nest();
        Next("Background");
        var background = AttachUi(Current!, "Image");
        background.Set("Tint", Color(background, "Tint", UiColor.Clear));
        float halfHeight = height * 0.5f;
        SetRect(Current!, "OffsetMin", new UiFloat2(halfHeight, 0));
        SetRect(Current!, "OffsetMax", new UiFloat2(-halfHeight, 0));
        Nest();
        var line = Image(Style.ButtonColor).Set("Sprite", SpriteValue(Style.ButtonSprite)).Set("NineSliceSizing", Style.NineSliceSizing);
        SetFixedVertical(line.Slot, -height / 4f, height / 4f, 0.5f);
        var fill = Image(Style.SliderFillColor).Set("Sprite", SpriteValue(Style.ButtonSprite)).Set("NineSliceSizing", Style.NineSliceSizing);
        SetFixedVertical(fill.Slot, -height / 4f, height / 4f, 0.5f);
        NestOut();
        Next("HandleArea");
        SetRect(Current!, "OffsetMin", new UiFloat2(halfHeight, 0));
        SetRect(Current!, "OffsetMax", new UiFloat2(-halfHeight, 0));
        Nest();
        var handle = SpriteImage(CircleSprite, Style.TextColor).Set("InteractionTarget", "false");
        SetRect(handle.Slot, "AnchorMin", UiFloat2.Zero);
        SetRect(handle.Slot, "AnchorMax", UiFloat2.Zero);
        SetRect(handle.Slot, "OffsetMin", new UiFloat2(-halfHeight, -halfHeight));
        SetRect(handle.Slot, "OffsetMax", new UiFloat2(-halfHeight + height, -halfHeight + height));
        handle.Slot.Name = "Handle";
        var handleRect = handle.Slot.Get("RectTransform")!;
        slider.Set("HandleAnchorMinDrive", handleRect.Field("AnchorMin")).Set("HandleAnchorMaxDrive", handleRect.Field("AnchorMax"))
            .Set("FillLineDrive", fill.Slot.Get("RectTransform")!.Field("AnchorMax"))
            .Set("Min", min).Set("Max", max).Set("Value", value).Set("Integers", Bool(integers));
        AddColorDriver(slider, handle.Field("Tint"));
        NestOut();
        NestOut();
        return slider;
    }

    public UiComponent Checkbox(string label, bool state, bool labelFirst, float padding = 4f)
    {
        float size = Math.Max(Style.MinHeight, Style.PreferredHeight);
        Panel();
        UiSlot checkboxRoot, labelRoot;
        if (labelFirst)
        {
            (checkboxRoot, labelRoot) = VerticalFooter(size);
            AddFixedPadding(labelRoot, 0f, padding, 0f, 0f);
        }
        else
        {
            (checkboxRoot, labelRoot) = VerticalHeader(size);
            AddFixedPadding(labelRoot, 0f, 0f, 0f, padding);
        }
        NestInto(labelRoot);
        Text(label, bestFit: true, UiAlignment.MiddleLeft);
        NestOut();
        NestInto(checkboxRoot);
        var checkbox = Checkbox(false).Set("State", Bool(state));
        NestOut();
        if (!IsAtRoot)
            NestOut();
        return checkbox;
    }

    public UiComponent Checkbox(bool state)
    {
        PushStyle();
        Style.MinWidth = Style.MinHeight;
        Panel();
        PopStyle();
        var image = Image(Style.ButtonColor);
        SetRect(image.Slot, "Pivot", new UiFloat2(0f, 0.5f));
        image.Set("Sprite", SpriteValue(Style.ButtonSprite)).Set("NineSliceSizing", Style.NineSliceSizing);
        AttachUi(Current!, "AspectRatioFitter");
        var button = AttachButton(Current!);
        var checkbox = AttachUi(Current!, "Checkbox");
        button.Set("RequireLockInToPress", Bool(Style.RequireLockInToPress));
        Nest();
        var checkImage = SpriteImage(CheckSprite, Style.TextColor);
        AddFixedPadding(checkImage.Slot, Style.ButtonTextPadding);
        NestOut();
        NestOut();
        return checkbox.Set("CheckVisual", checkImage.Slot.Field("Active")).Set("State", Bool(state));
    }

    // ValueRadio<T>(IField<T> valueField, T value), through Radio<R>()
    public UiComponent ValueRadio(string valueType, UiReference field, string value)
    {
        PushStyle();
        Style.MinWidth = Style.MinHeight;
        Panel();
        PopStyle();
        float size = Math.Max(Style.MinHeight, Style.PreferredHeight);
        var image = SpriteImage(CircleSprite, Style.ButtonColor);
        SetRect(image.Slot, "Pivot", new UiFloat2(0f, 0.5f));
        AttachUi(Current!, "AspectRatioFitter");
        var button = AttachButton(Current!);
        var radio = AttachUi(Current!, $"ValueRadio<{valueType}>");
        button.Set("RequireLockInToPress", Bool(Style.RequireLockInToPress));
        Nest();
        var selectImage = SpriteImage(CircleSprite, Style.TextColor);
        float inset = size * 0.1f;
        SetRect(Current!, "OffsetMin", new UiFloat2(inset, inset));
        SetRect(Current!, "OffsetMax", new UiFloat2(-inset, -inset));
        NestOut();
        NestOut();
        return radio.Set("CheckVisual", selectImage.Slot.Field("Active")).Set("OptionValue", value).Set("TargetValue", field);
    }

    public UiComponent TextField(string defaultText, bool parseRichText, string? prompt)
    {
        var button = Button("", null, Style.ButtonColor, UiColor.White);
        if (Style.TextFieldSprite is not null)
            button.Slot.Get("Image")!.Set("Sprite", SpriteValue(Style.TextFieldSprite));
        var textField = AttachUi(Current!, "TextField");
        // TextField.OnAttach
        var editor = Current!.Attach("TextEditor");
        textField.Set("Editor", editor.Reference);
        var text = FirstText(Current!)!;
        text.Set("ParseRichText", Bool(parseRichText));
        if (prompt is not null)
            text.Set("NullContent", Objects.Text.RcodeText.String(prompt));
        if (Style.Font is not null)
            text.Set("Font", Style.Font.Reference);
        editor.Set("Text", text.Reference).Set("Undo", "false").Set("UndoDescription", "null");
        text.Set("Content", Objects.Text.RcodeText.String(defaultText));
        return textField;
    }

    public static UiComponent? FirstText(UiSlot slot) =>
        slot.Get("Text") ?? slot.Children.Select(FirstText).FirstOrDefault(text => text is not null);

    // Button.OnAttach gives a slot with an Image a colour driver on its tint, its colours derived from it.
    private UiComponent AttachButton(UiSlot slot)
    {
        var button = AttachUi(slot, "Button");
        if (slot.Get("Image") is { } image)
            AddColorDriver(button, image.Field("Tint")).SetColors(ColorOf(image.Field("Tint")));
        return button;
    }

    // InteractionElement.SetupTransparentOnDisabled
    private void SetupTransparentOnDisabled(UiComponent element, UiReference field, float alpha)
    {
        var value = ColorOf(field);
        var driver = AddColorDriver(element, field);
        driver.Structure.Set("TintColorMode", "Direct");
        driver.Set("NormalColor", value);
        driver.Set("PressColor", value);
        driver.Set("HighlightColor", value);
        driver.Set("DisabledColor", value with { A = alpha });
    }

    private UiColorDriver AddColorDriver(UiComponent element, UiReference drive)
    {
        var driver = new UiColorDriver(drive);
        if (element.Members.GetValueOrDefault("ColorDrivers") is not List<object?> list)
            element.Set("ColorDrivers", list = []);
        list.Add(driver.Structure);
        _driverOf[driver.Structure] = driver;
        _colorDrives[drive] = driver;
        return driver;
    }

    private readonly Dictionary<UiStructure, UiColorDriver> _driverOf = new(ReferenceEqualityComparer.Instance);

    public List<UiColorDriver> ColorDrivers(UiComponent element) =>
        element.Members.GetValueOrDefault("ColorDrivers") is List<object?> list ? list.Cast<UiStructure>().Select(structure => _driverOf[structure]).ToList() : [];

    // A driven field takes the write through its colour driver's hook, which reruns SetColors instead.
    public void WriteColor(UiComponent component, string member, UiColor color)
    {
        if (_colorDrives.TryGetValue(component.Field(member), out var driver))
            driver.SetColors(color);
        else
            component.Set(member, Color(component, member, color));
    }

    private string Color(UiComponent component, string member, UiColor color)
    {
        _colors[component.Field(member)] = color;
        return color.Text;
    }

    private UiColor ColorOf(UiReference field) =>
        _colors.TryGetValue(field, out var color) ? color : throw new InvalidOperationException($"no colour recorded for {field.Member}");

    private static object? SpriteValue(object? sprite) => sprite switch
    {
        UiComponent component => component.Reference,
        _ => sprite,
    };

    // RectTransform members the builder adds to, so each write starts from the value the rect holds.
    public void SetRect(UiSlot slot, string member, UiFloat2 value)
    {
        var rect = slot.Get("RectTransform")!;
        _float2s[rect.Field(member)] = value;
        rect.Set(member, value.Text);
    }

    private UiFloat2 RectValue(UiSlot slot, string member)
    {
        var rect = slot.Get("RectTransform")!;
        if (_float2s.TryGetValue(rect.Field(member), out var value))
            return value;
        if (rect.Members.ContainsKey(member))
            throw new InvalidOperationException($"{member} of {slot.Name} was written without SetRect");
        return member switch
        {
            "AnchorMax" => UiFloat2.One,
            "Pivot" => new UiFloat2(0.5f, 0.5f),
            _ => UiFloat2.Zero,
        };
    }

    // RectTransform.AddFixedPadding(float top, float right, float bottom, float left)
    public void AddFixedPadding(UiSlot slot, float top, float right, float bottom, float left)
    {
        var min = RectValue(slot, "OffsetMin");
        var max = RectValue(slot, "OffsetMax");
        SetRect(slot, "OffsetMin", new UiFloat2(min.X + left, min.Y + bottom));
        SetRect(slot, "OffsetMax", new UiFloat2(max.X - right, max.Y - top));
    }

    public void AddFixedPadding(UiSlot slot, float padding) => AddFixedPadding(slot, padding, padding, padding, padding);

    // RectTransform.SetFixedVertical(float minVertical, float maxVertical, float anchor)
    private void SetFixedVertical(UiSlot slot, float minVertical, float maxVertical, float anchor)
    {
        SetRect(slot, "AnchorMin", new UiFloat2(0f, anchor));
        SetRect(slot, "AnchorMax", new UiFloat2(1f, anchor));
        SetRect(slot, "OffsetMin", new UiFloat2(0f, -maxVertical));
        SetRect(slot, "OffsetMax", new UiFloat2(0f, -minVertical));
    }

    private static void SetPadding(UiComponent layout, UiPadding padding) => layout
        .Set("PaddingTop", Float(padding.Top)).Set("PaddingRight", Float(padding.Right))
        .Set("PaddingBottom", Float(padding.Bottom)).Set("PaddingLeft", Float(padding.Left));

    public static string Bool(bool value) => value ? "true" : "false";
}
