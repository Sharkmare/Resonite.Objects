# UIX from a spec

`resonite-objects ui SPEC.json --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--text OUT.rcode]`

A UIX spec is a JSON tree of elements under a canvas. `ui` writes it as Resonite Code, checks it and saves it as an object. It is ported from our internal EX0Link mod, whose `buildUIX` builds the same spec in a live world. The saved object is the UI the engine's own `UIBuilder` makes from that spec, held there by the engine tests.

## The spec

```json
{
  "name": "Panel",
  "stylePreset": "radiant",
  "styles": { "label": { "textColor": "text", "preferredHeight": 32 } },
  "spec": { "type": "canvas", "props": { "size": [800, 600], "title": "Panel", "grabbable": true },
    "children": [ { "type": "vstack", "props": { "spacing": 10, "padding": 10 },
      "children": [ { "type": "text", "style": "label", "props": { "content": "Hello" } } ] } ] }
}
```

[fixtures/uix/panel.json](../fixtures/uix/panel.json) uses every element and option written so far.

- `name` names the object (default `UIX`). `stylePreset` is `radiant` (the default, the engine's `RadiantUI_Constants.SetupDefaultStyle`) or `none`.
- `styles` holds named style sheets. An element's `style` is a sheet name, or an object of style keys that may name sheets with `$use`.
- Each element has `type`, and may have `id`, `props`, `style` and `children`. An `id` becomes the slot's id in the text, so other Code can reach it as `@id`.
- The root is a canvas, and only the root. Its props: `size`, `scale`, `collider` (default: on when grabbable), `grabbable`, `billboard`, `backstop` (off unless asked: `true`, a colour, or `{color, depth}`), `title`, `titleHeight`, `fallbackFonts` (default true; `false` writes Poppins alone and drops the Noto fallbacks, and every glyph Poppins lacks).
- Containers: `panel`, `overlay`, `vstack`, `hstack`, `grid`, `scroll`. Leaves: `spacer`, `text`, `image`, `rawImage`.
- Every element takes `name`, `active`, `anchorMin`, `anchorMax`, `offsetMin`, `offsetMax`, `pivot`, `ignoreLayout` and `fitContent`.
- Colours are `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa` (read as the engine's `color32` reads bytes, in sRGB), an `[r, g, b, a]` array, or a RadiantUI name (`background`, `text`, `button`, `highlight`, `header`, `yellow`, ...).
- A font, an image and a sprite are given by an absolute URL.

## Refused by name

Everything the writer does not follow is refused, never dropped. All problems of a spec are reported together.

- An unknown key, prop, style key, type, sheet or colour.
- A key that belongs to a live build: `parentId`, `atomic`, `dryRun`, `verify`, `verifyStrict`, `verifyFrames`.
- What later phases write: buttons, fields, sliders and the other controls, `action`, `bind`, `canvas.zwriteBackground`, `rawImage.texture` by RefID, `buttonSprite`, `textFieldSprite`.
- A Rect value (`rawImage.uvRect`, `sprite.rect`): Resonite.Code has no Rect literal yet.

## What is written

`UiBuilder` is a twin of `FrooxEngine.UIX.UIBuilder`, one method per builder call, that adds slots and components to a `UiTree` the way the engine's builder adds them, with the same `UIStyle` state (`UiStyle`). What the engine does in `OnAttach` and a load does not repeat is written out: a canvas's RectTransform and BoxCollider with the drives between them, the RectTransform every UI component ensures, a `LookAtUser`'s rotation drive.

A text in the engine points at the world's default font and text material, which belong to the world, not the object. The writer puts one `UI_TextUnlitMaterial` and one default font chain (the engine's Poppins with its Noto fallbacks, as `TextRenderHelper` makes it) in the object's own `Assets` slot, under the canvas, and points every text at them, so a load makes no world-level "<Name> - Assets" slot. A spec font is a `StaticFont` in a `FontChain` there too, one per URL.

## Proof

`UixWriterTests` holds each refusal to its message, the hex reading to the engine's byte widening, the shared default assets, and the panel spec to the checker.

`UixEngineTests` builds the same spec with the engine's own `UIBuilder` in the offline engine (`UixEngineTwin`, mirroring `buildUIX` element by element), saves it, and compares it with the written package loaded and saved by the same engine: equal for the panel and for a stack of rows. Both are saved before any update runs, since a driven field holds what its driver last wrote. A control spec with one spacing changed must differ. A layout test runs frames on the loaded rows and holds each row's computed rect to the canvas size, padding, spacing and preferred heights of the spec.

A font test loads the rows, serves the default fonts from local files (they are cloud assets), and holds the loaded text to a text the engine's `UIBuilder` makes with the world's default font: a font that belongs to the object, the same laid-out width for the same string, and no world-level `<Name> - Assets` slot. Poppins Medium, the main font of the chain, is in `fixtures/fonts` with its license; `RESONITE_FONT_DIR`, a folder of font files under any names, overrides that folder at build time. A fallback font with no file stays unloaded, which a Latin sample never reaches.
