![Exonite: Resonite.Objects](docs/brand/exonite-banner.png)

# Resonite.Objects

Author complete Resonite objects as text and save them as files the engine loads. An object is written in [Resonite Code](https://github.com/Sharkmare/Resonite.Code), checked against a catalog of the engine, and saved as a ResonitePackage or a BRSON record with [Resonite.Assets](https://github.com/Sharkmare/Resonite.Assets).

## Related repositories

- [Resonite.Code](https://github.com/Sharkmare/Resonite.Code) is a text language for whole Resonite objects: slots, components and their members, dynamic variables and ProtoFlux graphs in one file. It holds the language specification, a parser, a checker and editor highlighting. This repository takes it as a submodule for the text.
- [Resonite.Assets](https://github.com/Sharkmare/Resonite.Assets) reads, writes and converts Resonite asset files (meshes, animations, textures, data trees, packages) from .NET, Python and Rust. This repository takes it as a submodule for every file it reads and writes.

This repository works at the level of a whole object: it turns a checked Resonite Code object into the record the engine saves, and writes it into a container. The language belongs to Resonite.Code and single asset files to Resonite.Assets.

```rcode
object "Supply Crate" as crate {
  Rotation = euler(0, 45, 0)
  BoxMesh as shape { Size = float3(1, 1, 1) }
  PBS_Metallic as paint { AlbedoColor = colorX(0.6, 0.4, 0.2, 1, sRGB) }
  MeshRenderer { Mesh = @shape; Materials = [@paint] }
  BoxCollider { Size = float3(1, 1, 1); Type = Static }
  space Crate
  var Crate/Label: string = "Supplies"
}
```

```powershell
dotnet run --project dotnet/src/Resonite.Objects.Cli -- save examples/crate.rcode --catalog CATALOG.json --profile fixtures/profiles/2026.12.15.39.json --out crate.resonitepackage
```

## What version 1 saves

Slots with every slot property, components with the members the text sets, references and drives between them, lists, types, arrays and keyframes, dictionaries, structures and lists of them, delegates, and dynamic variable spaces and variables. A record is written the way the engine's `Slot.Save` writes one: the same keys in the same order, a type table with type versions, and the feature flags of the build it is for.

Version 1 refuses what it cannot save yet instead of leaving it out: an `external`, and a ProtoFlux graph Resonite.Code does not lower to nodes yet, stop the save with a message. A graph block of the text is lowered and laid out by Resonite.Code and written into the record (see ARCHITECTURE.md, "Graphs"). A glTF mesh with its materials and textures is written by `import-gltf` (below); skins are written with the node tree, and animations come with the import milestone, see [ROADMAP.md](ROADMAP.md).

## The command line

`resonite-objects save FILE.rcode --out OUT --profile PROFILE.json [--catalog CATALOG.json] [--object NAME]`

- `--out` ends in `.resonitepackage` or `.brson`, which picks the container.
- `--profile` names the engine version and feature flags the record is written for. [fixtures/profiles/](fixtures/profiles/) holds the profile of the build the tests are written against. A record without a feature flag is loaded through the engine's legacy converters, so the profile must match the build that will load it.
- `--catalog` (or the `RESONITE_CODE_CATALOG` environment variable) is the Resonite Code catalog; this repository ships none, the tests use the test catalog of the Resonite.Code submodule.
- `--object` picks one object from a file that holds several.

Exit codes: 0 saved, 1 the file has errors or holds something version 1 cannot save, 2 misuse.

## Writing a glTF file as a package

`resonite-objects import-gltf FILE.glb --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--leave FINDING[,FINDING]] [--leave-out PART[,PART]] [--allow-animation-loss LOSS[,LOSS]] [--allow-mesh-loss LOSS[,LOSS]] [--allow-light-loss LOSS[,LOSS]] [--allow-node-loss LOSS[,LOSS]] [--normalize-light-intensity] [--mesh-encoding lz4|lzma] [--leave-out-unused-vertices] [--subdivide-linear-rotations] [--materials OVERRIDES.json] [--uncompressed-textures] [--text OUT.rcode]`

The engine's own model import loses part of what a glTF file says (Resonite.Assets catalogs each loss in `catalog/import_findings.json`). A package does not go through that import, so it can hold what the file's author wrote. `import-gltf` writes the default scene of a static glTF file as a ResonitePackage:

- the node tree as slots, each node's translation, rotation and scale, or its matrix, mirrored into the engine's left-handed space as the import mirrors it;
- every mesh (converted by Resonite.Assets) as a package asset, rendered on each node that places it, one material per primitive;
- every image as a package asset, an image no material samples held by a texture of its own;
- materials, textures and renderers that follow the file.

What the materials follow:

- metallic and roughness factors, the occlusion map, the normal scale, the emissive colour times `KHR_materials_emissive_strength`;
- the metallic-roughness texture, repacked into Resonite's metallic map with the factors multiplied in, at the source's depth when both factors are 1 and at 16 bits otherwise ([docs/gltf-import.md](docs/gltf-import.md));
- the alpha mode and cutoff (`BLEND` as blend mode Alpha, `MASK` as Cutout);
- a dual-sided material for a double-sided one, an unlit material for `KHR_materials_unlit`, a multi-UV material for maps on another UV set or with different transforms;
- `KHR_texture_transform` offset and scale;
- each sampler's wrap modes and filter (with mip maps off where the filter uses none);
- the default morph target weights on the renderer, a node's weights before its mesh's.

Where no component can hold what the file says, the writer refuses with the exact reason and the finding id that accepts the loss. Examples: a double-sided material that blends, a double-sided material on a second UV set, an occlusion strength, a rotated texture transform, a material extension no engine material has, a metallic-roughness texture in a format the repack cannot decode.

`--materials` writes, for each glTF material it names, the material component and members the override gives in place of the writer's own choice, with driver components such as a `Panner2D` beside it, each checked against the catalog ([docs/gltf-import.md](docs/gltf-import.md), "Material overrides").

Textures keep the engine's default block compression on the GPU, which loses detail. `--uncompressed-textures` marks every imported texture `Uncompressed`, so the GPU gets what the file holds ([docs/gltf-import.md](docs/gltf-import.md)).

`--leave` names findings to write as if the file had said nothing about them: each member involved keeps the value the engine gives a new component. That is also how a refused material is accepted. `--text` writes the object as Resonite Code too; the package is saved from that text through the checker. The catalog needs the components the writer uses; [fixtures/catalog/gltf-package-catalog.json](fixtures/catalog/gltf-package-catalog.json) holds them for the tested build.

Every mesh goes through Resonite.Assets' mesh converter, whose losses are refused by name until `--allow-mesh-loss` (`Mesh.AllowedLosses` in the options) accepts them: `uv-flip-rounding`, for one, moves a texture coordinate below V 0.5 by up to 2^-25 when V is flipped into the engine's convention, and `custom-attributes` drops vertex attributes no MeshX stream holds. The refusal names every mesh and loss at once. Meshes that share large accessors each hold every vertex of them; `--leave-out-unused-vertices` (`Mesh.LeaveOutUnusedVertices` in the options) writes only the vertices a point, line or triangle index names.

glTF interpolates linear rotation keys with slerp and the engine with nlerp, so a linear rotation segment whose two paths part by more than a millionth of a radian is the animation loss `rotation-linear-nlerp`. `--subdivide-linear-rotations` (`SubdivideLinearRotations` in the options) keeps the motion instead: Resonite.Assets adds slerp keys inside each such segment until the engine's path stays within that bound, the file's own keys unchanged, and the report names how many keys each animation gained (`animation-rotations-subdivided`).

The writer refuses, never drops, what this version cannot carry: a second scene, a node in no scene, a matrix with shear (`--allow-node-loss node-matrix-shear` accepts a shear of up to 1e-5, counted), a node or texture extension. A mesh placed with different skins is written once per skin. Cameras are refused too, and `--leave-out cameras` writes the rest of the scene without them. `KHR_lights_punctual` lights are `Light` components, and `--allow-light-loss` accepts what a Light cannot hold, such as glTF's photometric units ([docs/gltf-import.md](docs/gltf-import.md#lights)). Every animation is an AnimX asset made by Resonite.Assets and the root `Animator` plays the first; [docs/gltf-import.md](docs/gltf-import.md) gives how, the losses `--allow-animation-loss` accepts and how the result differs from the engine's import. [docs/gltf-import.md](docs/gltf-import.md) gives the rules and what rendering would still need.

## Writing an animated image

`resonite-objects import-fbx FILE.fbx --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--leave-out PART[,PART]] [--allow-mesh-loss LOSS[,LOSS]] [--allow-animation-loss LOSS[,LOSS]] [--text OUT.rcode]` writes an FBX scene as a package with one slot per model, its meshes, skins and animations, and names each difference from the engine's own import ([docs/fbx-import.md](docs/fbx-import.md)).

`resonite-objects atlas FILE --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--form world|ui] [--timing always|clip]` packs an animated PNG, GIF or WebP into an atlas and writes the object that plays it: an `AtlasInfo`, a `UVAtlasAnimator` on an unlit material, and a `Panner1D` with a `ValueGradientDriver` (or an `Animator` over an AnimX clip) for the timing. [docs/animated-images.md](docs/animated-images.md) gives the forms, the timing and the limits.

## Writing a layered animation

`resonite-objects layers SPEC.json --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--text OUT.rcode]`

The engine's `Animator` plays one clip into a list of fields, with no layers. `layers` writes a rig with a base clip and override layers over it, each with a mask of bones or single bone members at their own weights and a weight variable that behaviour writes by name. It writes them out of ordinary components (Animators and linear mappers), so every blend is a drive and no ProtoFlux is needed. Additive layers are planned. The clips are AnimX files, written into the package as assets. [fixtures/catalog/animation-layers-catalog.json](fixtures/catalog/animation-layers-catalog.json) holds the components it uses. [docs/animation-layers.md](docs/animation-layers.md) describes the spec, what is written, the seam to Resonite.Code and the limits.

## Writing a UI from a spec

`resonite-objects ui SPEC.json --out OUT.resonitepackage --profile PROFILE.json [--catalog CATALOG.json] [--text OUT.rcode]`

`ui` writes a UIX canvas from a JSON spec of panels, stacks, grids, scroll areas, spacers, texts, images and the controls with their binds and press actions (buttons, sliders, checkboxes, text fields, progress bars, radios, repeats), ported from our internal EX0Link mod. Each element is made the way the engine's `UIBuilder` makes it, and a key the writer does not follow is refused by name. [fixtures/catalog/uix-catalog.json](fixtures/catalog/uix-catalog.json) holds the components it uses. [docs/uix.md](docs/uix.md) describes the spec, what is written and the proof.

## Reading a record back as text

`resonite-objects read FILE(.resonitepackage|.brson) [--catalog CATALOG.json] [--out OUT.rcode] [--discard-graph-layout]`

`read` writes the object of a saved record as Resonite Code:
- the slot tree, with the slot properties that differ from a new slot's;
- every component, with every member the record holds;
- every ProtoFlux graph, as a `graph` block;
- a reference written against an `as` name the text gives the element it lands on.

A dynamic variable space or variable holding exactly what `space` or `var` writes reads back in that form. Before it writes anything, `read` saves the text again with the record's own header and compares the two records. The only difference allowed is the ids, which the engine assigns again on every save.

Whatever the text cannot say stops the read, listed together:
- a component or member the catalog does not have;
- a type saved at another version than the catalog's;
- a reference to an element outside the record, or to an item of a list of plain values;
- a value with no literal (NaN, a URL saved as a plain string);
- a member kind the reader does not read yet: a type, an array, a dictionary or a delegate. A structure and a list of structures are read, with a reference to one of their members written as `@id.ColorDrivers[0].NormalColor`.

Graph text holds no node positions, so a graph reads only when the automatic layout puts every node where the record has it. A hand-arranged graph is refused with the number of nodes that would lose their place; `--discard-graph-layout` reads it, and the nodes are laid out anew when the text is saved. Node types, type arguments, values, references, wires, slot names and the order of the nodes still have to match exactly, and the engine's node order (drives first, then slot order) is what is held. A node slot with a tag, an inactive state or a component of its own stays refused. So does a graph where one constant or source node feeds several readers: saving the text copies such a node for each reader.

A record the engine saved holds every member of every component, so reading one needs a catalog that lists them all. That is the catalog Resonite.Code generates from an install, not the test catalog.

Exit codes: 0 read, 1 refused or not saved back the same, 2 misuse.

## Mapping a skeleton to the engine's humanoid bones

`resonite-objects map-bones SKELETON.json [...] [--out FILE | --out-dir DIR] [--evidence both|names|structure] [--trace]`

Reads a skeleton (every node's name, parent and local rest transform; `handedness` right for glTF or Blender data) and writes `NAME.mapping.json`: for each `BodyNode` the engine's `BipedRig` uses, the node, a confidence and the evidence behind it, plus the body frame (up, forward, right) and notes on what was left out. The mapper finds the body from the tree and the rest positions (mirror pairs, limb proportions, where the arms meet, how fingers branch) and uses names as one kind of evidence among several, so a skeleton with numbered or foreign bone names still maps. The same is available as `BipedMapper.Map` in the library. Exit codes: 0 every skeleton is a biped, 1 one is not, 2 misuse.

Measured on a private corpus of 62 distinct avatars (2987 bones with a known answer, the mapping each avatar shipped with), against the engine's own `BipedRig.ClassifyBiped` on the raw hierarchy. Held out means 5 folds split by source (the pack or project an avatar came from, so variants of one rig never straddle a split), each mapped with body proportions fitted on the other four by a fixed rule (median centre, three robust standard deviations of spread):

| Mapper | Bones right | Avatars with all 15 required bones right |
|---|---|---|
| names and structure, held out | 95.7% | 55 |
| structure only, held out | 88.2% | 43 |
| names and structure, built-in proportions (in sample) | 96.9% | 57 |
| names only | 78.6% | 42 |
| the engine | 86.7% | 48 |

The held-out split covers the fitted numbers only: the rules themselves were written while looking at the same corpus. The corpus is not part of this repository.

Limits, from the same corpus:

- the jaw is found on 2 of the 6 avatars whose mapping names one: from a jaw name, or a central head child reaching forward and down;
- eyes are right on 84% (left) and 90% (right) of the 49 avatars that map them; eyes set too close to read as a mirrored pair are taken by name only;
- toes are right on 82% of 39; a rig whose toe joint is a container of several toe bones often differs from its author's choice;
- an asymmetric rig with one mirrored pair, and a digitigrade leg whose ankle sits high, can fail the structure; with names the mapper then falls back to names alone.

## Fitting finger curls to an avatar's hands

`resonite-objects finger-curls AVATAR.glb --rig RIG.json [--mesh INDEX] [--blendshape NAME=WEIGHT ...] [--steps T,T,...] [--preset Fist|Point|Idle] [--depth-tolerance M] [--crossing-tolerance F] [--tune-step S] [--out REPORT.json] [--posed OUT.npz]`

A finger curled by the engine's `HandPoser` closes by the same angles on every avatar, so on a hand with short or thick fingers the fist drives fingertips through the palm or into the next finger. `finger-curls` finds, for each finger, how far toward the flat hand its curl must stop so that it closes without passing through anything. It needs no Blender and no running engine:

- the skeleton and the skinned mesh come from the glTF file (the mesh through Resonite.Assets `GltfToMesh`, the largest skinned mesh unless `--mesh` picks one);
- blend shapes are applied before skinning at the file's default weights, and `--blendshape` sets any by name. The engine's own import starts every weight at 0 (Resonite.Assets finding `morph-target-weights-ignored`), so give the weights the avatar shows in world: an avatar with two hands switched by shapes clips through the hidden one otherwise;
- each hand is posed as `HandPoser` poses it: the engine's coordinate compensation, the preset from `FingerPosePresets` blended toward the flat hand as `FingerPoseLerp` blends, and every rotation composed in the engine's formulas;
- the mesh is skinned with its bind poses, and every finger measured: tip triangles crossing the palm, and how deep the finger sinks into the skin of the hand and arm without it (a vertex is inside where the generalized winding number reaches one half; its depth is the distance to that skin);
- each finger is clear from the lerp where, at that step and every step closer to flat, it crosses no more than in the flat hand and sinks no more than `--depth-tolerance` (default 1 mm) past it. Its limit is the larger of the two sides. With every finger at its limit the hand is measured again and any finger still clipping is opened by `--tune-step` until none does.

`RIG.json` names the bones: `{"hands": [{"side": "Left", "hand": "Hand.L", "fingers": {"Index": {"Proximal": "...", "Intermediate": "...", "Distal": "..."}, "Thumb": {"Metacarpal": "...", "Proximal": "...", "Distal": "..."}}}]}`, the segments `BipedRig` assigns. The report holds each finger's sweep, its flat and limit contacts, the per-finger limits, the bone rotations at those limits by bone name, and the time taken. `--posed` writes the swept poses as `.npz` so the same vertices can be measured elsewhere; `resonite-objects finger-crossings POSED.npz` counts the palm crossings in such a file.

A finger whose tip already crosses the palm in the flat hand is reported as a control failure: the rig or the mesh is wrong, and no limit measured against that hand can be trusted.

Exit codes: 0 every finger clear at its limit, 1 a finger still clips or a control failed, 2 misuse.
## Particle effects

`resonite-objects particles PRESET --out OUT(.resonitepackage|.brson) --profile PROFILE.json [--catalog CATALOG.json] [--text OUT.rcode]`

`resonite-objects particles --list`

A PhotonDust particle effect is a `ParticleEffect` (`Resonite.Objects.Particles`):
- the `ParticleSystem`'s own members;
- its `ParticleStyle`, with the renderer and the modules in execution order;
- the emitters, each on a slot of its own, since a shaped emitter takes its transform from its slot;
- the parts they use: materials, and textures with an image the package carries.

Each component is a catalog type name and the members it sets, held as the Resonite Code literals the reader writes. A member left out keeps the value a new component has. The wiring (`Style`, `Renderer`, `Modules`, each emitter's `System`) is the shape of the model, so an effect cannot be written without it.

The writer lays the effect out the way the engine's own `ParticleSystemHelper` does (Initializers, Simulators, Emitters, Assets), writes it as Resonite Code, and saves it through the checker like any other object. Before it writes anything it refuses an effect that would draw or simulate less than it says. Each refusal has an id (`ParticleRules`):

| Rule | Refused when |
|---|---|
| `needs-position-simulator` | a speed initializer, force, drag or `OrientByVelocity` has no `PositionSimulatorModule` beside it: the engine skips its work |
| `needs-rotation-simulator` | an angular initializer, force or drag has no `RotationSimulatorModule` |
| `single-instance-twice` | a module the engine runs once (`PositionSimulatorModule`, `RotationSimulatorModule`, `PivotModule`, `OrientByVelocity`, `OrientAtPoint`) is listed twice |
| `draws-without-material` | a renderer or trails module has no material |
| `missing-part` | a member points at a part the effect does not have |
| `sheet-offset-overruns` | a `TextureSheetAnimator` starts at a random frame and also cycles, which runs past the last tile |
| `emits-nothing` | the effect has no emitter, or an emitter has no rate and no burst |
| `capacity-short` | the emitters keep more particles alive than `MaxParticleCount` (rate times the longest lifetime, plus bursts) |

Two initializers of one kind are written with the warning `initializers-multiply`, since their values multiply.

The presets are `fire`, `smoke`, `sparks`, `magic`, `dust` and `trails`. Each draws billboards with an `UnlitMaterial` that samples a soft round dot, drawn from a formula and written into the package as a PNG. A BRSON record carries no assets, so it takes only an effect without an image.

`ParticleEffectReader` reads a checked object back into a `ParticleEffect`. It finds the system and follows its wiring wherever the components sit, so it reads the engine helper's one-slot layout as well as the writer's. A member kind the model does not hold yet is refused by name: a structure (`SimulationSpace`, a force's `OverrideForceSpace`, a sub-emitter's `Parameters`, `ColorListInitializer.Colors`), or an array (the gradient modules' keys). The Resonite Code writer refuses those kinds too, so an effect cannot use them yet.

[fixtures/catalog/particle-catalog.json](fixtures/catalog/particle-catalog.json) holds every PhotonDust component of the tested build, except the legacy converters that upgrade old worlds, plus the material and texture the presets use. Its `source` header names the generator commit and engine version it was cut from, and the selection, so the next cut can be made the same way.

## Layout

| Path | Contents |
|---|---|
| `dotnet/` | library `Resonite.Objects`, command line `resonite-objects`, unit tests and engine tests |
| `external/Resonite.Assets` | submodule: data tree, BRSON and package reading and writing |
| `external/Resonite.Code` | submodule: the language, its parser and checker, the test catalog |
| `fixtures/profiles/` | save profiles: engine version and feature flags |
| `fixtures/images/` | images the decoder tests read, and the script that writes them |
| `fixtures/catalog/` | the catalogs of the components a glTF package, a layered animation and a particle effect use, and of the UIX components and graph nodes an object with nested uis uses, held to the engine by the engine tests; the catalogs of the nodes the graph tests use and of the components the member kind and playback tests use, copied by `extract_catalog.py` from a catalog Resonite.Code generated from the install |
| `docs/` | module documentation: [layered animation](docs/animation-layers.md), [UIX](docs/uix.md), [hands](docs/hands.md), [glTF import](docs/gltf-import.md), [FBX import](docs/fbx-import.md), [animated images](docs/animated-images.md), [images](docs/images.md), [records](docs/records.md), [testing against the engine](docs/testing.md) |
| `fixtures/engine/` | the layout of a record the engine saved, which written records are held to |
| `fixtures/uix/` | UIX specs the UI tests write, and `uix-vocabulary.json`, the names a spec may use |
| `fixtures/fonts/` | Poppins Medium, the engine's default main font, with its OFL license, for the UIX font test |
| `examples/` | objects that must save |
| `checks/` | test groups: `python checks/changed_tests.py` runs the tests for what changed; `python checks/changelog.py --write` writes CHANGELOG.md; `mutate_finger_contacts.py` proves the hand tests catch a broken contact measure; `mutate_number_edges.py` proves the number tests catch a removed refusal; `extract_finger_pose_presets.py` reads the finger pose presets from the decompile |

See [ARCHITECTURE.md](ARCHITECTURE.md) for how the code is layered, [CONTRIBUTING.md](CONTRIBUTING.md) for changes and [AI_POLICY.md](AI_POLICY.md) for using AI tools.

## Requirements

- .NET SDK 11
- the submodules: `git submodule update --init`

## Testing

```powershell
dotnet test dotnet/Resonite.Objects.slnx
```

The unit tests save every example and the test objects, read each container back with Resonite.Assets and hold the record to the engine's layout.

The reader is held to the same round trip in the unit tests and in the engine. The engine loads an original package and the package saved from its read-back text, saves each loaded object, and the two saves may differ only in their ids.

The engine tests (`dotnet/tests/Resonite.Objects.EngineTests`) load every example package in the installed engine's own `World`, offline: no renderer, network, cloud session or audio device. After frames run they hold what the engine built to the record (slot tree, component types in order, every reference on the element it names) and read values the running engine holds, such as a `ValueCopy` that has copied. For each import finding a glTF package avoids, they load the package written from that finding's Resonite.Assets fixture and read the component the engine built, once following the file and once with the finding left at the engine default; the two must differ. A layered animation is imported with its clips, posed by clip time and layer weight, and every bone is held to the blend computed from the clips. Each particle preset is loaded too. The engine must:
- build the preset's wiring and hold every value it sets;
- hold none of those values at what a new component already has;
- have particles alive after 60 frames, no more than the capacity rule allows for.

The particle rules' module tables and defaults are held to the engine's own types. These tests prove what the engine loads and simulates, not how it renders. They are compiled against and loaded from the install's `Headless` folder (`RESONITE_DIR`, default the Steam install); without one each reports Skipped. The UIX font test loads Poppins from `fixtures/fonts`; `RESONITE_FONT_DIR` overrides that folder. Nothing of the engine is copied into this repository or beside the tests.

## License

MIT, see [LICENSE](LICENSE).
