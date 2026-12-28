using Resonite.Code.Syntax;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

public static partial class UixWriter
{
    private sealed partial class Build
    {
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
            element.Prop("nineSlice") is { } node ? EnumName(node, NineSliceSizings, "nineSlice", element.Context("nineSlice")) : (string)DefaultOf(element, "nineSlice")!;
    }
}
