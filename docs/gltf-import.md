# glTF import

The rules of the glTF package writer that come from the formats on either side, which the comments in `GltfMaterialText.cs` and `GltfNodeTransform.cs` name rather than repeat.

## Metallic and roughness

Resonite reads metallic from the red channel and smoothness from alpha, while glTF packs metal in blue and roughness in green. The writer decodes a `metallicRoughnessTexture` with Resonite.Assets (`ImageFile`), repacks it with `MetallicMap.FromGltfMetallicRoughness` (metallic in RGB, one minus roughness in alpha) and writes the map as a PNG through `PixelImage.FromRgbaImage`. The material's `MetallicMap` samples that map. The source image stays in the package as the file has it, since its other channels may hold more (an occlusion map in red, say).

The material's metallic and roughness factors are multiplied into the map, as glTF multiplies them into the texture. The engine's own import builds the same map from the textures alone (`ModelImportSettings.PBS`), and `PBS_Metallic` turns on `_METALLICGLOSSMAP` when the map is set. With the keyword on, the shader (`PBSMetallic.shader`, Unity's `MetallicGloss`) reads metallic from the map's red and smoothness from its alpha times `_GlossMapScale`, and ignores `_Metallic` and `_Glossiness`. So a material with a map gets no `Metallic` or `Smoothness` member. `PBS_Metallic` has no member for `_GlossMapScale`, which stays at the shader's default of 1.

Every type draws the glTF metallic value m. `PBS_Metallic` decodes its `Metallic` member as sRGB (`[Gamma] _Metallic` in `PBSMetallic.shader`) and the dual-sided and multi-UV shaders do not, so a factor-only `PBS_Metallic` gets `Metallic = linear_to_srgb(m)` and the other two get m. The metallic map is marked `PreferredProfile = Linear` under every type, since each reads metallic from the map's red as it is sampled. Measured by rendering on a live client, engine version 2026.12.15.39, against `PBS_DualSidedMetallic` at m: the corrected factor is within 0.02 levels out of 255 and the Linear map within 0.04, while the uncorrected factor and an sRGB map are both 13.27 off at mid metallic. `PBS_MultiUV_Metallic` agrees with the dual-sided type within 0.01. Smoothness in alpha draws the same under both profiles.

An `occlusionTexture` is marked `PreferredProfile = Linear`: rendered against the occlusion-free sphere scaled in linear light, Linear is within 0.48 levels and sRGB 20.84 off, on all three PBS types (rig check `storage`). glTF keeps occlusion in red; `PBS_Metallic` reads it from green and the dual-sided and multi-UV types from red (measured, same check). So `PBS_Metallic` gets a repacked copy with red copied into green, blue and alpha as they are, at the source's bit depth through the Assets pixel path, and the source image stays in the package as the file has it. The other two types sample the image as it is. A quad whose ORM image has red occlusion unlike its green roughness, drawn on a node (check `occlusion`, `PBS_Metallic`), is within 1.0 level of an occlusion-only oracle, and the same quad sampling the source image is 20 to 38 levels off.

The depth follows the factors:

- with both factors at 1 the map is written at the source's depth, and each sample is exact: metallic is the source's blue, smoothness its maximum minus green;
- with any other factor the repack is a float, so the map is written at 16 bits, each sample the float rounded to nearest;
- a 16-bit source with a factor other than 1 still rounds at 16 bits. The import report names it as finding `metallic-map-rounded`, with the exact worst error over the image and that error in 16-bit steps. Nothing is refused for it.

An 8-bit source with a factor also rounds at 16 bits, within half a 16-bit step, and a 16-bit step is 257 times finer than the source's own. The decision names no finding for it.

The engine reads a 16-bit PNG as half floats: `TextureDecoder.FromFreeImage` gives a 64-bit-per-pixel image the format `RGBAHalf`. `GltfPackageEngineTests` decodes a written map with the engine's `Bitmap2D.Load` and finds each sample held as the nearest half. A 16-bit map therefore reaches the engine with a worst error of 0.000244 (16 steps of 16 bits, on values near 1), eight times finer than 8-bit rounding (0.00196). An 8-bit map is held as its bytes.

A source the repack cannot decode (a format other than PNG and JPEG) is refused with `metallic-roughness-texture-misread`, which writes the material without the map. Leaving that finding writes what the engine's import builds from the same file: no map, and no `Metallic` or `Smoothness`, since the import's mapper waits on a texture nothing references and never writes them, so the material keeps `PBS_Metallic`'s defaults of 0 and 0.25. Rendered on a live client, engine version 2026.12.15.39, a crate with that finding left is 1.71 levels from the engine's import, where it was 38.06 when the factors were written.

## Material overrides

The writer picks a material component from what the glTF file says (`PBS_Metallic`, a dual-sided or multi-UV type, `UnlitMaterial`). A source format with richer materials than glTF, such as a game's toon or layered shaders, can name the component and members per glTF material instead: `--materials OVERRIDES.json` (`GltfPackageOptions.MaterialOverrides`, read by `GltfMaterialOverrides.Read`). A material with no override keeps the writer's choice.

```json
{
  "format": "resonite-objects-material-overrides",
  "formatVersion": 1,
  "materials": {
    "0": {
      "type": "XiexeToonMaterial",
      "members": {
        "Color": {"color": [0.25, 0.5, 0.75, 1]},
        "MainTexture": {"texture": 0},
        "MetallicGlossMap": {"texture": 0, "as": "metallic-gloss"},
        "Glossiness": 0.375,
        "Outline": "Lit",
        "UseVertexColors": true
      },
      "drivers": [
        {"type": "Panner2D", "drive": "_target", "target": "MainTextureOffset", "members": {"_speed": {"float2": [0.5, -0.25]}}}
      ]
    }
  }
}
```

A key is a glTF material index. A member value is a number (a `float` member), `true` or `false`, an enum value name, `{"int": n}`, `{"float2": [x, y]}`, `{"color": [r, g, b, a]}` (linear, as glTF factors are, written `colorX(..., Linear)`) or `{"texture": n, "as": ROLE}` naming a glTF texture. The role decides the `StaticTexture2D` written for it: `color` (the default) as the file has it, `linear` marked `PreferredProfile = Linear` for masks and other data, `normal` marked `IsNormalMap`, `metallic-gloss` repacked from glTF's blue metal and green roughness to metallic in red and smoothness in alpha (the layout `XiexeToonMaterial`'s `MetallicGlossMap` and every PBS type read) and marked Linear, `occlusion` marked Linear, `occlusion-green` the same with red copied into green for `PBS_Metallic`, which reads occlusion from green (see Metallic and roughness above). A driver is a component written in the material's slot whose drive member drives a field of the material, such as a `Panner2D` scrolling a texture offset.

Every override is checked against the catalog before anything is converted, and each problem is a refusal naming the override and member: a type that is not a material component, a member the component does not have, a value that does not fit the member's type, an enum name the engine's enum does not have, a texture index outside the file, a driver whose drive member is not a drive or whose target is not a field of the drive's type, and a member set by the override and also driven. A file that does not parse is refused as it is read (`GltfMaterialOverrideException`).

`XiexeToonMaterial` is written at its type version 2 with the build's feature flags, so the engine runs neither of its load migrations (`OnLoading` in the decompiled `XiexeToonMaterial.cs`: the legacy cutout flag below version 1, the gamma adjustment of its colours below version 2) and every colour loads as written. `GltfMaterialOverrideEngineTests` loads an overridden package and reads the members and texture profiles back from the engine, and watches the `Panner2D` move the texture offset by speed times elapsed time as frames run.

## Mesh compression

Every MeshX is written LZ4 compressed, as the engine writes its own (`MeshX.SaveToArray(Encoding.LZ4)`). `--mesh-encoding lzma` (`GltfPackageOptions.MeshEncoding`) writes it LZMA compressed instead: the same mesh in fewer bytes, decoded by the engine's `MeshX` (its `Encoding.LZMA` branch) and slower to write and load. Both are lossless: `GltfPackageEngineTests` decodes an LZMA package's meshes with the engine and gets the bytes the LZ4 package holds.

## Texture compression

By default every texture the import writes keeps the engine's default, which block-compresses it on the GPU (`StaticTextureProvider`: on Windows and Linux BC1 or BC3, BC3nm for a normal map and BC6H for a half-float image, on Android ETC2). That compression loses detail. `--uncompressed-textures` (`GltfPackageOptions.UncompressedTextures`) marks every imported texture `Uncompressed`, the metallic map and images no material samples included, so the GPU gets what the file holds as raw RGBA, or raw half RGBA for a 16-bit map. The flag changes no other component.

## Mesh losses

Every mesh goes through `GltfToMesh` in Resonite.Assets, whose losses are refused by name until they are accepted: `Mesh.AllowedLosses` in the options, `--allow-mesh-loss` on the command line. `uv-flip-rounding`, for one, moves a texture coordinate below V 0.5 by up to 2^-25 when V is flipped into the engine's convention, and `custom-attributes` drops vertex attributes no MeshX stream holds. The refusal names every mesh and loss at once, and a name the mesh converter does not define is refused before anything is converted.

Meshes of one file can share large accessors, and each written mesh holds every vertex of the accessors it names. `--leave-out-unused-vertices` on the command line, `Mesh.LeaveOutUnusedVertices` in the options, writes only the vertices that a point, line or triangle index names. It is off by default.

## Node transforms

The engine's import mirrors a glTF scene on X into its left-handed space, and Resonite.Assets converts meshes the same way, so each node's transform is mirrored to match: a translation's x and a rotation's y and z change sign, a scale is kept. These are sign changes, so the slot holds the file's bits. The engine normalizes a rotation as it sets one (`Slot.LocalRotation` keeps `value.FastNormalized`), so a loaded slot holds the file's rotation normalized.

A matrix is mirrored the same way and decomposed into position, rotation and scale in double precision. A matrix whose last row is not `0, 0, 0, 1`, that flattens an axis to zero, or whose axes are more than 1e-5 off perpendicular unit length is refused: a slot holds no shear or projection. A matrix whose float position, rotation and scale rebuild it more than 1e-6 of its largest element off (at least 1e-6) is refused too, after a second fit that weighs each axis by its length. `--allow-node-loss node-matrix-shear` (`NodeLosses`) writes such a node with that fit, counts it in the result's `NodeLosses` and reports the largest error. A mirroring matrix puts its mirror on X, the axis the engine's `float4x4.Decompose` rebuilds from Y and Z. The decomposed parts are stored as floats, so the slot's matrix can differ from the file's by float rounding: the writer refuses one that is more than 1e-6 of its largest element off, and the engine tests hold every loaded slot's `TRS` to the file's matrix within that bound.

## Scene

The package holds the default scene (`scene`, else the first). A file with no scene holds every node without a parent. A second scene and a node in no scene are refused, since one object holds one tree. Every mesh of the file is a package asset, placed by a `MeshRenderer` (a `SkinnedMeshRenderer` for a mesh with blendshapes or a skin) on each node that names it. A skinned mesh's `Bones` list names the node slots of its skin's joints in the skin's joint order, which is the mesh's bone order, so every joint is kept. The root carries a `Rig` listing the joint slots and a `MeshRendererMaterialRelay` over the skinned renderers, as the engine's import writes them, and the renderer's bounds are `Static`. A MeshX holds the bones and bind poses of one skin, so a mesh with joints that nodes place with different skins, or with a skin and without one, is written once for each: `mesh_N_skin_S` for skin S and `mesh_N_no_skin` for the nodes without one, each converted by `GltfToMesh` from the same primitives and every node rendering the copy for its own skin. The copy without a skin holds no bones or bindings, which a node without a skin does not use, while the skinned copies keep them; its `unskinned-joints` loss is accepted for that copy alone and counted in the mesh losses, and the import report names the split as finding `mesh-written-per-skin`. A mesh with joints that only nodes without a skin place is still refused with `unskinned-joints`. A mesh no node places is an asset with no renderer. An image no material samples gets a `StaticTexture2D` at the engine's defaults, so the object holds it; `--leave-out unsampled-images` writes none of those images (the source of a repacked copy included), so the package holds only what is drawn, and the warning counts them. The assets sit under `Assets/Meshes`, `Assets/Materials` and `Assets/Textures`. A mesh holds every vertex of the accessors its primitives name, used or not, so meshes that share a large vertex buffer each carry all of it. Meshes are converted up to 8 at a time and up to 16 million vertices at a time, and written in the file's order.

## Lights

A `KHR_lights_punctual` light becomes a `Light` on a child slot of the node that places it, named for the light. Renderite's `LightManager` hands the component to Unity's light, which shines down its slot's +Z (the engine's own exporter writes a Light's direction as `float3.Forward`, `ModelExporter.ProcessLight`), and glTF's light shines down its node's -Z, so the child turns half a turn about Y (`floatQ(0, 1, 0, 0)`). The node's own transform is mirrored as every node's is, which mirrors the direction with it.

The members, from `Light.cs` and `LightsManager.UpdateState` in the decompile and `LightRenderManager.ApplyState` in Renderite.Unity:

- `LightType`: `directional`, `point` and `spot` to `Directional`, `Point` and `Spot`. Any other type is refused.
- `Color`: the file's linear RGB (default white), written `colorX(r, g, b, 1, Linear)`. `LightsManager` converts it to sRGB for the renderer, so the profile carries the value as the file has it.
- `Intensity`: the file's value (default 1), unchanged. With `NormalizeLightIntensity` (`--normalize-light-intensity`) every light is multiplied by 1 / the brightest intensity in the file when that is above 1, which is what FrooxEngine's own model import does (`ModelImporter.cs`, the light pass after `ImportNode`): the brightest light lands on 1 and the others keep their ratio to it. A light then never passes the renderer's clamp.
- `Range`: the file's range for a point or spot light.
- `SpotAngle`: twice the file's `outerConeAngle` (default pi/4), in degrees. glTF measures the outer angle from the axis to the edge; `SpotAngle` is the whole cone, as Unity's `Light.spotAngle` that the renderer sets from it.

Shadow members keep the engine's defaults, since glTF says nothing about shadows.

What a Light cannot hold is refused by name until accepted: `LightLosses` in the options, `--allow-light-loss` on the command line, each counted per light in the result's `LightLosses`.

- `light-photometric-intensity`, every light: glTF gives candela for a point or spot light and lux for a directional one, with inverse square falloff. `Light.Intensity` has no unit: the renderer passes it to Unity's built-in light as a multiplier with Unity's own falloff to zero at `Range`. The value is written unchanged, so the number survives and its meaning does not. Any scale from candela or lux to this multiplier would be a choice the engine does not make, so none is applied.
- `light-intensity-clamped`, an intensity past 1024 in size: `LightsManager` clamps `Intensity` to [-1024, 1024] before the renderer sees it. The member holds the file's value.
- `light-range-infinite`, a point or spot light with no range: glTF reaches to infinity, and `LightsManager` turns a range that is not finite into 0. Accepting it writes no `Range`, so the light keeps the 10 that `Light.OnAwake` sets.
- `light-range-node-scale`, a point or spot range under a node, or an ancestor, that scales: glTF leaves a light's properties unaffected by node transforms, and `LightsManager` multiplies `Range` by the slot's average global scale.
- `spot-inner-cone`, every spot light: `Light` has no inner cone angle, and Unity's built-in spot light falls off by its own curve.

`--leave-out lights` still writes the scene without its lights.

## Animations

Each animation of the file becomes an AnimX asset under `Assets/Animations`, converted by `GltfToAnimation` in Resonite.Assets with every key, time and interpolation kept. The root carries one `Animator` with `Clip` set to the first animation and a `Fields` entry for every track of that clip, in track order, so the Animator's pairing of `Fields[i]` with track `i` holds. A track is bound by the converter's target (node index and path), never by its node name, so two nodes with one name each get their own slot. A joint node keeps its `joint_N` id and any other animated node is written `animated_N`. The other animations are assets the Animator does not play.

The converter's losses are refused by name until they are accepted: `AnimationLosses` in the options, `--allow-animation-loss` on the command line (`rotation-linear-nlerp`, `animation-pointer-channels`, `channels-without-node`). A morph weight track is bound to `@skinned_N.BlendShapeWeights[M]`, the weight of morph target M on the renderer of node N, whose list is written with an entry per blendshape because the engine fits the list to the mesh. A track for a morph target the node's mesh does not have is refused.

`SubdivideLinearRotations` in the options, `--subdivide-linear-rotations` on the command line, keeps the motion of linear rotations instead of accepting `rotation-linear-nlerp`: Resonite.Assets adds slerp keys inside each segment whose nlerp parts from glTF's slerp, until the engine's path stays within a millionth of a radian, and the file's own keys keep their times and values. A refusal of `rotation-linear-nlerp` names the option.

The engine's import of the same file differs, and each difference the file triggers is a line in the import report starting with its id:

- `animator-saved-stopped`: the Animator is saved stopped at position 0 and not looping, since Resonite Code writes no playback state; the engine's import leaves it playing and looping.
- `animation-step-kept`: STEP channels hold their value until the next key; the engine's import plays them Linear. A held value changes just after the key's time, because the engine reads a key only for times after it.
- `animation-cubic-spline-kept`: CUBICSPLINE channels are cubic Bezier curves with their tangents; the engine's import plays the keys Linear and drops the tangents.
- `animation-morph-weights-driven`: morph weight tracks drive the blendshape weights of the Animator's clip; the engine's import makes no track for them.
- `animation-no-padding-tracks`: the engine's import adds a one key track for each of Position, Rotation and Scale a node does not animate; the package writes only the tracks the file has.
- `animation-zero-length-kept`: a zero length clip is written; the engine's import skips it.
- `animation-rotations-subdivided`: slerp keys were added inside linear rotation segments, with their count; the engine's import plays the file's keys as they are, so its rotations take the nlerp path between them.
- `animation-only-first-plays`: the file has several animations and the Animator plays the first, as the engine's import does.

Measured on a live client, engine version 2026.12.15.39, against the engine's own import: a skinned strip with a linear rotation, a STEP translation and a linear scale is imported both ways, both Animators are set to the same clip times and the joint slots are read back: the rotation and scale match the engine's import within 1e-4 at five clip times, the STEP translation holds where the engine's import interpolates, and an Animator whose fields are in the wrong order fails it. The engine tests (`GltfAnimationEngineTests`) bind each track to the slot and member it names and check a STEP track holds against the engine's own sampling.

## What rendering would still need

The engine tests load each package in the offline engine, which has no renderer. They prove the slots, transforms, components, asset count and mesh data the engine holds. They do not prove:

- that a material looks as the file's author meant, beyond what the render comparisons below draw;
- that each image decodes in the engine's texture pipeline: the tests check every texture names an asset the package holds, and decode only the metallic map with the engine's `Bitmap2D.Load`;
- that a large scene stays affordable: draw calls, texture memory and frame time.

Renders on a live client, engine version 2026.12.15.39, were compared against what the engine draws itself: the metallic map's profile per material type (above), one model imported by the engine beside our package with every finding left (they match within 1.7 levels), a 16-bit metallic map compressed and uncompressed against a factor-only reference (compressed is up to 3 levels off, uncompressed within 0.7), and a mirrored node against the same scene with its transforms baked into the vertices (our package matches; the engine's import of the mirrored file draws the mirrored faces elsewhere, finding `negative-scale-node`).
