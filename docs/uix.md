# UIX from a spec

`resonite-objects ui SPEC.json --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--text OUT.rcode]`

A UIX spec is a JSON tree of elements under a canvas. `ui` writes it as Resonite Code, checks it and saves it as an object. It is ported from our internal EX0Link mod, whose `buildUIX` builds the same spec in a live world. The saved object is the UI the engine's own `UIBuilder` makes from that spec, held there by the engine tests.

## The vocabulary file

[fixtures/uix/uix-vocabulary.json](../fixtures/uix/uix-vocabulary.json) lists the names a spec may use: each type with its props (the common ones included) and whether it is a container, takes a bind or takes an action, the top, element, repeat, bind and style keys, the style presets, the value types of a slider, radio and dropdown, and the colour names and hex forms. Each type's `propSpecs` gives every prop its kind and, where the writer has one, its default, read from the same table the writer uses. `resonite-objects uix-vocabulary --out FILE` writes it from the tables the reader checks against. `UixVocabularyTests` regenerates it and compares it with the committed file, so a prop added to the reader fails until the file is written again. They also feed every listed name to the reader and expect it accepted, and a made-up name refused.

## The spec

`UixSpec.Parse` reads the spec from its text or from a `JsonObject` and gives the same record for both. A refused spec throws `UixSpecException`, whose `Problems` list every problem and whose `SpecSource` is the name the caller gave (a file's path for `Read`).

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

[fixtures/uix/panel.json](../fixtures/uix/panel.json) uses every layout and display element; [controls.json](../fixtures/uix/controls.json), [controls-plain.json](../fixtures/uix/controls-plain.json) and [buttons.json](../fixtures/uix/buttons.json) use the controls and their binds, [tabs.json](../fixtures/uix/tabs.json) and [tabs-radiant.json](../fixtures/uix/tabs-radiant.json) tabs and dropdowns.

- `name` names the object (default `UIX`). `stylePreset` is `radiant` (the default, the engine's `RadiantUI_Constants.SetupDefaultStyle`) or `none`.
- `styles` holds named style sheets. An element's `style` is a sheet name, or an object of style keys that may name sheets with `$use`.
- Each element has `type`, and may have `id`, `props`, `style`, `children` and, on a control, `bind`. An `id` becomes the slot's id in the text, so other Code can reach it as `@id`; in a canvas written inside an object it names the main component and the slot is `@id_slot`.
- The root is a canvas, and only the root. Its props: `size`, `scale`, `collider` (default: on when grabbable), `grabbable`, `billboard`, `backstop` (off unless asked: `true`, a colour, or `{color, depth}`), `title`, `titleHeight`, `fallbackFonts` (default true; `false` writes Poppins alone and drops the Noto fallbacks, and every glyph Poppins lacks).
- Containers: `panel`, `overlay`, `vstack`, `hstack`, `grid`, `scroll`. Leaves: `spacer`, `text`, `image`, `rawImage`.
- Controls: `button` (`label`, `tint`, `labelColor`, `colors` {normal, highlight, press, disabled}, `icon` a sprite, `iconTint`, `textSplit`), `slider` (`valueType` float, double, int or long, `value`, `min`, `max`, `integers`, `height`), `checkbox` (`label`, `state`, `labelFirst`), `textField` (`text`, `prompt`, `password`, `richText`), `progressBar` (`value`, `color`, `fillColor`, `height`, `power`), `radio` (`valueType` bool, int, long, float, double or string, `value`, `label`; a `bind` is required), `dropdown` (`options`, labels or `{label, value}` objects, `valueType` as a radio's (default string), `value`, `height`, `optionHeight`, `optionSpacing`, `listGap`, `color`, `optionColor`, `selectedColor`, `open`).
- A number the object cannot hold is refused by element and prop: one past the range of a float, a fraction or an out of range value for an int or long slider (a long beyond 2^53 included), and a progress bar `value` outside 0 to 1.
- `tabs` holds one page per label (`labels`, `selected`, `tabHeight`, `tabSpacing`, `tabColor`, `selectedColor`, `tabTextColor`): a strip of tab buttons over a host where the pages overlap.
- `repeat` owns no slot. Its one child is a template stamped `props.count` times (0 to 2000) from `props.start`, with `{i}`, `{i1}` (from one) and `{n}` (the count) replaced; `props.var` names the tokens of a nested repeat (`{row}`, `{row1}`, `{rowN}`). Put ids on the template (`"row{i}"`).
- Every element takes `name`, `active`, `anchorMin`, `anchorMax`, `offsetMin`, `offsetMax`, `pivot`, `ignoreLayout` and `fitContent`.
- Colours are `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa` (read as the engine's `color32` reads bytes, in sRGB), an `[r, g, b, a]` array, or a RadiantUI name (`background`, `text`, `button`, `highlight`, `header`, `yellow`, ...).
- A font, an image and a sprite are given by an absolute URL.

## Binds

A bind links the control's own value to a field, as `buildUIX` links it: a slider and a text field copy their value into the field with a `ValueCopy<T>` that writes back, a progress bar is driven from the field by a `ValueCopy<float>` that does not, a checkbox writes its `TargetState`, a radio its `TargetValue`. A dropdown compares each option with the field, and writes `props.value` into it; bound to another element, it needs `props.value`, since the writer does not read the field.

- `{"targetId": "#id", "member": "Value"}` is a member of the main component of an element built earlier in the spec (a slider's `Slider<T>`, a text's `Text`, a panel's `Image`); `"#id:slot"` is its slot, whose `ActiveSelf` is the slot's `Active`. A dotted member reaches into a structure.
- `{"dynvar": "Space/Name"}` puts a `DynamicValueVariable<T>` on the control's slot, holding the control's value, so whatever declares that variable in a space above reaches it.
- A RefID names a field of a live world, so a saved object refuses one.

A press on a `button` or `checkbox` is its `action`: an object, or an array of them written as one component each, in the kinds Resonite.Code's `PressActions` writes (`toggleField`, `setValue`, `cycleValue`, `editColor`, `dynamicImpulse`). The reader checks only that `action` is an object or a non-empty array of objects and leaves the kinds and their keys to `PressActions`, so one place knows them. The writer attaches the components to the control's slot after the whole tree is built, since a target may be declared after the button, and resolves each `"#id"` target through the elements it built: `"#id"` with a `member` is a field of the element's main component, typed from the catalog, and `"#id:slot"` is its slot, whose writable members are `ActiveSelf`, `Persistent`, `Name`, `Tag` and `Order`. A member path with a dot is refused. Writing a press needs a catalog, which `UixObjectWriter` passes and `UixWriter.Write(document, catalog)` takes; a spec with no `action` writes the same text without one. Tabs and dropdowns are written with the state their presses would change and without the presses: a `ValueField<int>` holds the selected tab, and each tab, page and option follows it or the bound field through a `ValueEqualityDriver<T>`, a tab or option driving its own button's `ColorDrivers[0].NormalColor` through a `BooleanValueDriver<colorX>`. The tab's `ButtonValueSet<int>`, the dropdown header's `ButtonToggle` and each option's `ButtonValueSet`s are Resonite.Code's.

## Refused by name

Everything the writer does not follow is refused, never dropped. All problems of a spec are reported together.

- An unknown key, prop, style key, type, sheet or colour.
- A key that belongs to a live build: `parentId`, `atomic`, `dryRun`, `verify`, `verifyStrict`, `verifyFrames`.
- What later phases write: `canvas.zwriteBackground`, `rawImage.texture` by RefID, `buttonSprite`, `textFieldSprite`.
- `action` on anything but a `button` or `checkbox`, an `action` that is not an object or an array of objects, and a press target that names no element, a field the component does not have, a path with a dot, or a slot member a press does not write.
- A bind to an element not built yet, to an element with no member, a radio with no `valueType` (a saved object has no bound field to read it from), and a dynvar path the engine would bind to nothing.
- A Rect value (`rawImage.uvRect`, `sprite.rect`): Resonite.Code has no Rect literal yet.

## What is written

`UiBuilder` is a twin of `FrooxEngine.UIX.UIBuilder`, one method per builder call, that adds slots and components to a `UiTree` the way the engine's builder adds them, with the same `UIStyle` state (`UiStyle`). What the engine does in `OnAttach` and a load does not repeat is written out: a canvas's RectTransform and BoxCollider with the drives between them, the RectTransform every UI component ensures, a `LookAtUser`'s rotation drive.

A control's `OnAttach` is written out the same way: `Button` drives its image tint with a colour driver whose highlight, press and disabled shades come from the tint (`ColorDriver.SetColors` over `ColorHSV`, ported float for float), and `TextField` attaches its `TextEditor`. A colour written to a field a colour driver drives goes through the driver's value-set hook, as in the engine: the driver takes the colour and derives its shades again, and the field keeps its value. That is what a button's `tint` with an `icon`, and a `labelColor` under a disabled alpha, become.

The sprites a control reads are world-shared in the engine: RadiantUI's button and text field sprites, and the builder's circle and check. The writer makes each once in the object's `Assets` slot, before the first control that reads it, with the URL, compression, wrap, filter, borders and size the engine gives the shared one.

A text in the engine points at the world's default font and text material, which belong to the world, not the object. The writer puts one `UI_TextUnlitMaterial` and one default font chain (the engine's Poppins with its Noto fallbacks, as `TextRenderHelper` makes it) in the object's own `Assets` slot, under the canvas, and points every text at them, so a load makes no world-level "<Name> - Assets" slot. A spec font is a `StaticFont` in a `FontChain` there too, one per URL.

## A canvas inside an object

`UixWriter.WriteFragment(document, catalog, generatedIdPrefix, indent)` returns the canvas as one `slot` item indented by `indent`, with no `object` wrapper and no trailing newline, for splicing into an object text. It throws `UixSpecException` as `Write` does, and a press needs a catalog in both. Ids are the object's to keep unique, so a fragment names them for graphs in the same object: every declared id is written as `as <id>` on the element's main component (the canvas root included, on its `Canvas`), and the element's slot is written `as <id>_slot`, so a graph reads `@gain.Value` and `@gain_slot`. The reader refuses an element id ending in `_slot` for that reason. The ids the writer generates for what a reference names are the prefix and a counter local to the call, and an element id starting with the prefix is refused. Each canvas keeps its own `Assets` slot, so a fragment is self-contained. `UixSplice.Expand(source, catalog)` is the caller Resonite.Code's `UiSplice` takes: it replaces each `ui` block nested in an object text by `WriteFragment` of the block's lowered spec, with the prefix `uiN_` Code picks, and `ObjectSaver.Build` runs it first, so `save` builds a text file with nested uis. A block that does not check, or a spec the writer refuses, stops the save with the findings; the findings name positions in the expanded text. `Write` still names the slot `as <id>` and leaves the main component unnamed unless a reference needs it, and it refuses an element id starting `ui_`.

## Proof

`UixSpliceTests` and `UixSpliceEngineTests` build [fixtures/uix/mixer_with_uis.rcode](../fixtures/uix/mixer_with_uis.rcode), an object with two nested uis, a graph driving `@gain.Value` and `@card_slot.Active` and a press, against [fixtures/catalog/uix-object-catalog.json](../fixtures/catalog/uix-object-catalog.json): the record reads back (without the graph, which the reader does not read), and in the offline engine the graph drives both fields and the press moves its targets. The same text without the graph, and without the press lines, leaves them alone. `UixPressTests` holds the press to the written components (kind, type argument from the target's field, target reference), the array form's order, a target declared later, a copy of a repeat naming its own target, each refusal to its message and the written object to the checker. `UixWriterTests` holds each refusal to its message, the hex reading to the engine's byte widening, the shared default assets and sprites, repeat stamping, the colour driver shades, the shape of each bind, and the panel and control specs to the checker.

`UixEngineTests` builds the same spec with the engine's own `UIBuilder` in the offline engine (`UixEngineTwin`, mirroring `buildUIX` element by element), saves it, and compares it with the written package loaded and saved by the same engine: equal for the panel, a stack of rows, the controls under RadiantUI's style and the controls with no preset. Tabs and dropdowns are equal to `buildUIX`'s less their press actions, and so are the radiant buttons, text fields and tabs, whose labels fade through a colour driver in `Direct` mode. Both are saved before any update runs, since a driven field holds what its driver last wrote. A control spec with one spacing changed must differ. A press test loads a saved object and runs each button's press on the engine, holding a toggled panel's `ActiveSelf`, a set slider value, and a toggled-back panel to what the action names. The workspace's `testing/engine_probes/uix_press_live.py` does the same on the SERAPHIM node client through `Button.SimulatePress`, beside the same spec saved without its actions, where no target moves. A tab test selects a tab on the loaded object and holds each page's `Active` and each tab's driven colour to it. A bind test writes a value to the loaded volume slider and holds the progress bar bound to it, and the dynvar the slider is bound to, to that value after frames. A layout test runs frames on the loaded rows and holds each row's computed rect to the canvas size, padding, spacing and preferred heights of the spec.

A font test loads the rows, serves the default fonts from local files (they are cloud assets), and holds the loaded text to a text the engine's `UIBuilder` makes with the world's default font: a font that belongs to the object, the same laid-out width for the same string, and no world-level `<Name> - Assets` slot. Poppins Medium, the main font of the chain, is in `fixtures/fonts` with its license; `RESONITE_FONT_DIR`, a folder of font files under any names, overrides that folder at build time. A fallback font with no file stays unloaded, which a Latin sample never reaches.
