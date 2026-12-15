using System.Text.Json.Nodes;

namespace Resonite.Objects.Uix;

/// <summary>FrooxEngine.UIX.UIStyle: the defaults UIBuilder reads when it makes an element.</summary>
internal sealed class UiStyle
{
    public bool SupressLayoutElement;
    public float MinWidth = -1f;
    public float MinHeight = -1f;
    public float PreferredWidth = -1f;
    public float PreferredHeight = -1f;
    public float FlexibleWidth = -1f;
    public float FlexibleHeight = -1f;
    public bool UseZeroMetrics;
    public bool ForceExpandHeight = true;
    public bool ForceExpandWidth = true;
    public float TextAutoSizeMin = 8f;
    public float TextAutoSizeMax = 40f;
    public float TextLineHeight = 0.8f;
    public UiAlignment ChildAlignment = UiAlignment.MiddleCenter;
    public UiAlignment TextAlignment = UiAlignment.MiddleCenter;
    public UiAlignment ButtonTextAlignment = UiAlignment.MiddleCenter;
    public UiColor TextColor = UiColor.Black;
    public UiColor HighlightColor = new(0, 1, 0, 1);
    public UiColor ButtonColor = UiColor.White;
    public UiColor ButtonSpriteColor = UiColor.Black;
    public float ButtonIconPadding = 2f;
    public float ButtonTextPadding;
    public string NineSliceSizing = "FixedSize";
    public UiColor SliderFillColor = new(0, 1, 1, 1);
    public UiColor? DisabledColor;
    public float? DisabledAlpha;
    public bool RequireLockInToPress;
    public bool PassThroughHorizontalMovement = true;
    public bool PassThroughVerticalMovement = true;
    public object? ButtonSprite;
    public object? TextFieldSprite;
    public UiComponent? Font;

    public float Width
    {
        set { MinWidth = value; PreferredWidth = value; }
    }

    public float Height
    {
        set { MinHeight = value; PreferredHeight = value; }
    }

    public UiStyle Clone() => (UiStyle)MemberwiseClone();

    // RadiantUI_Constants.SetupDefaultStyle, whose world-shared sprites the writer resolves.
    public void SetupRadiantStyle()
    {
        TextColor = UixValues.Named("text");
        HighlightColor = UixValues.Named("label");
        SliderFillColor = UixValues.Named("highlight");
        ButtonColor = UixValues.Named("button");
        ButtonSprite = UiBuilder.RadiantButtonSprite;
        TextFieldSprite = UiBuilder.RadiantTextFieldSprite;
        NineSliceSizing = "FixedSize";
        ButtonSpriteColor = UiColor.White;
        DisabledColor = UixValues.Named("dark");
        DisabledAlpha = 0.25f;
        ButtonTextPadding = 2f;
    }

    public (float MinWidth, float MinHeight, float PreferredWidth, float PreferredHeight, float FlexibleWidth, float FlexibleHeight) Sizes
    {
        get => (MinWidth, MinHeight, PreferredWidth, PreferredHeight, FlexibleWidth, FlexibleHeight);
        set => (MinWidth, MinHeight, PreferredWidth, PreferredHeight, FlexibleWidth, FlexibleHeight) = value;
    }

    // UIXSpec.ApplyStyle: keys match without case; font is resolved by the writer, which needs a holder slot.
    public void Apply(JsonObject style, string label)
    {
        foreach (var (key, value) in style)
        {
            string context = $"element '{label}' style.{key}";
            switch (key.ToLowerInvariant())
            {
                case "minwidth": MinWidth = UixValues.Number(value, context); break;
                case "minheight": MinHeight = UixValues.Number(value, context); break;
                case "preferredwidth": PreferredWidth = UixValues.Number(value, context); break;
                case "preferredheight": PreferredHeight = UixValues.Number(value, context); break;
                case "flexiblewidth": FlexibleWidth = UixValues.Number(value, context); break;
                case "flexibleheight": FlexibleHeight = UixValues.Number(value, context); break;
                case "width": Width = UixValues.Number(value, context); break;
                case "height": Height = UixValues.Number(value, context); break;
                case "forceexpandwidth": ForceExpandWidth = UixValues.Bool(value, context); break;
                case "forceexpandheight": ForceExpandHeight = UixValues.Bool(value, context); break;
                case "textcolor": TextColor = UixValues.Color(value, context); break;
                case "buttoncolor": ButtonColor = UixValues.Color(value, context); break;
                case "sliderfillcolor": SliderFillColor = UixValues.Color(value, context); break;
                case "highlightcolor": HighlightColor = UixValues.Color(value, context); break;
                case "textalignment": TextAlignment = UixValues.Alignment(value, context); break;
                case "childalignment": ChildAlignment = UixValues.Alignment(value, context); break;
                case "buttontextalignment": ButtonTextAlignment = UixValues.Alignment(value, context); break;
                case "textautosizemin": TextAutoSizeMin = UixValues.Number(value, context); break;
                case "textautosizemax": TextAutoSizeMax = UixValues.Number(value, context); break;
                case "textlineheight": TextLineHeight = UixValues.Number(value, context); break;
                case "buttontextpadding": ButtonTextPadding = UixValues.Number(value, context); break;
                case "buttoniconpadding": ButtonIconPadding = UixValues.Number(value, context); break;
                case "requirelockin": RequireLockInToPress = UixValues.Bool(value, context); break;
                case "nineslice": NineSliceSizing = UixValues.EnumName(value, UixValues.NineSliceSizings, "nineSlice", context); break;
                case "buttonspritecolor": ButtonSpriteColor = UixValues.Color(value, context); break;
                case "font": break;
                default: throw new UixSpecException([$"element '{label}': unknown style key '{key}'"]);
            }
        }
    }
}
