namespace Resonite.Objects.Uix;

/// <summary>Elements.Core ColorHSV, float for float, so a derived button colour is the one the engine stores.</summary>
internal readonly record struct UiColorHsv(float H, float S, float V, float A = 1f)
{
    // The engine reads HSV from the HDR-normalized channels.
    public static UiColorHsv FromRgb(UiColor rgb)
    {
        float gain = Max3(rgb.R, rgb.G, rgb.B, 1f);
        float red = rgb.R / gain, green = rgb.G / gain, blue = rgb.B / gain;
        float max = Max3(red, green, blue);
        float min = Min3(red, green, blue);
        float delta = max - min;
        float hue = delta == 0f ? 0f
            : max == red ? Repeat((green - blue) / delta, 6f) / 6f
            : max == green ? ((blue - red) / delta + 2f) / 6f
            : ((red - green) / delta + 4f) / 6f;
        float saturation = max == 0f ? 0f : delta / max;
        return new UiColorHsv(hue, saturation, max * gain, rgb.A);
    }

    public UiColor ToRgb()
    {
        float gain = Math.Max(V, 1f);
        float value = V / gain;
        float chroma = value * S;
        float second = chroma * (1f - Math.Abs(Repeat(H * 6f, 2f) - 1f));
        float match = value - chroma;
        var (red, green, blue) = (int)(Repeat(H, 1f) / (1f / 6f)) switch
        {
            0 => (chroma, second, 0f),
            1 => (second, chroma, 0f),
            2 => (0f, chroma, second),
            3 => (0f, second, chroma),
            4 => (second, 0f, chroma),
            5 => (chroma, 0f, second),
            _ => (0f, 0f, 0f),
        };
        return new UiColor((red + match) * gain, (green + match) * gain, (blue + match) * gain, A);
    }

    private static float Repeat(float value, float length) => value - MathF.Floor(value / length) * length;

    private static float Max3(float a, float b, float c) => Math.Max(Math.Max(a, b), c);

    private static float Max3(float a, float b, float c, float d) => Math.Max(Max3(a, b, c), d);

    private static float Min3(float a, float b, float c) => Math.Min(Math.Min(a, b), c);
}

/// <summary>One InteractionElement.ColorDriver, an element of a button's ColorDrivers list.</summary>
internal sealed class UiColorDriver
{
    public UiColorDriver(UiReference drive)
    {
        Drive = drive;
        Structure.Set("ColorDrive", drive);
    }

    public UiReference Drive { get; }
    public UiStructure Structure { get; } = new();

    public void Set(string member, UiColor color) => Structure.Set(member, color.Text);

    // ColorDriver.SetColors steps press and highlight a quarter and a half of the way to the middle.
    public void SetColors(UiColor color)
    {
        Set("NormalColor", color);
        var hsv = UiColorHsv.FromRgb(color);
        bool hasSaturation = hsv.S >= 0.1f;
        float pressSaturation = hasSaturation ? Math.Clamp(hsv.S + 0.2f, 0f, 1f) : hsv.S;
        bool dark = hsv.V < 0.5f;
        Set("HighlightColor", new UiColorHsv(hsv.H, hsv.S, dark ? hsv.V + 0.25f : hsv.V - 0.25f).ToRgb());
        Set("PressColor", new UiColorHsv(hsv.H, pressSaturation, dark ? hsv.V + 0.5f : hsv.V - 0.5f).ToRgb());
        float gray = dark ? 0.45f : 0.65f;
        Set("DisabledColor", new UiColor(gray, gray, gray, 1f));
    }
}
