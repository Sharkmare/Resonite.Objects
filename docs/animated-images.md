# Animated images

`resonite-objects atlas FILE --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--form world|ui] [--timing always|clip] [--height N] [--name NAME] [--text OUT.rcode]` writes an animated PNG, GIF or WebP as one object. Resonite.Assets packs the frames into an atlas (`AnimationAtlas.Pack`), and the writer adds what plays it. [fixtures/catalog/atlas-catalog.json](../fixtures/catalog/atlas-catalog.json) holds the components.

## What is written

- The atlas as a `StaticTexture2D`, uncompressed, without mip maps and clamped, so a frame's edge never samples its neighbour.
- An `AtlasInfo` with `GridSize` the columns and rows and `GridFrames` the frame count, and a `UVAtlasAnimator` that drives the material's `TextureScale` and `TextureOffset`. Frame 0 is the top-left cell and cells run row by row.
- `--form world` is a `QuadMesh` with its aspect set from one frame, on an `UnlitMaterial`. `--form ui` is a `Canvas` with a `RawImage` on a `UI_UnlitMaterial`, because `RawImage.UVRect` is a `Rect` the animator cannot drive. A material belongs to one image, so two images that play independently never share one.

## Timing

`--timing always` (the default) needs no start: a `Panner1D` of speed 1 and `Repeat` the loop length in seconds drives the `Progress` of a `ValueGradientDriver<int>`, which has `Interpolate` off and a point at each shown frame's start. The driver writes the largest point at or below `Progress` into `UVAtlasAnimator.Frame`. `Progress` takes seconds here: the `0..1` on the member is a UI range and the driver compares it as a plain float. Every client reads the same world time, so the frame is the same everywhere. A frame with a zero delay is never on screen and has no point.

`--timing clip` writes the frames as an AnimX clip with a discrete int track and an `Animator` that plays it into `Frame`, saved stopped like the glTF animator ([glTF import](gltf-import.md)). Playback is then controlled by the Animator's own members.

## Limits

`Panner1D` casts world time to a 32-bit float, so a frame switches on a coarser grid the longer the world stays up: 8 ms apart after a day (float spacing 2^-7 s at 86400 s) and 62.5 ms apart after eleven days (2^-4 s at 950400 s). A GIF frame is a centisecond or more, so a day of uptime is not seen, and an image with short frames drifts visibly after a week.

An image too large for one atlas is refused with the grid sizes tried (`AnimationAtlas.EngineMaxSide`). A single-frame image is refused.

## Proved

`AtlasEngineTests` imports each package into the offline engine and, at the middle of every shown frame, checks that the material holds the cell `MathX.AtlasElementUV` gives for the frame the image's own timing shows, and that the pixels that cell selects from the atlas equal that source frame. The panner and the Animator are each frozen and set to the time. Swapping the columns and rows of `GridSize` fails it. Rendering is not covered: it needs a graphical client.
