# Architecture

## Layout

| Path | Contents |
|---|---|
| `dotnet/src/Resonite.Objects/Saving` | The writer: a checked object to the engine's saved data tree, and the tree to a container. |
| `dotnet/src/Resonite.Objects/Import/Gltf` | The glTF package writer: a static glTF scene as Resonite Code, its node tree as slots with their transforms (`GltfNodeTransform`), materials and textures, saved through the writer above with every mesh and image as package assets. |
| `dotnet/src/Resonite.Objects/AnimationLayers` | Layered animation: a rig, a base clip and override layers with masks and weights, checked as a whole, written as Resonite Code of components only and saved with each clip as an AnimX package asset. |
| `dotnet/src/Resonite.Objects/Uix` | UIX from a JSON spec: the spec read and refused by name, a twin of the engine's `UIBuilder` adding slots and components to a tree, written as Resonite Code and saved through the writer. |
| `dotnet/src/Resonite.Objects/Particles` | PhotonDust particle effects: the model, the rules, the text writer, the reader from a checked object, the soft dot sprite and the presets. |
| `dotnet/src/Resonite.Objects/Reading` | The reader: a saved record to Resonite Code, and the comparison that holds the text's own save to the record. |
| `dotnet/src/Resonite.Objects/Hands` | Finger curl fitting: a skinned glTF avatar posed as `HandPoser` poses it, each finger's contact with the palm and the rest of the hand measured, and the curl each finger can close to without clipping. |
| `dotnet/src/Resonite.Objects/Text` | Literals and names written as Resonite Code text, each parsing back to what it was written from. |
| `dotnet/src/Resonite.Objects/Import/Images` | PNG and JPEG decoding through StbImageSharp, at the stored bit depth with no colour conversion. |
| `dotnet/src/Resonite.Objects/Avatars/BoneMapping` | The bone mapper: a skeleton (names, tree, rest positions) to the engine's humanoid bones, each with a confidence and the evidence for it. |
| `dotnet/src/Resonite.Objects.Cli` | The `resonite-objects` command line. |
| `dotnet/tests/Resonite.Objects.Tests` | Record layout, value encoding, refusals, container round trips, command line. |
| `dotnet/tests/Resonite.Objects.EngineTests` | Saved packages loaded in the installed engine, offline, and held to their records. |
| `external/Resonite.Code` | The language. The writer consumes its `ObjectModel`, never its syntax tree. |
| `external/Resonite.Assets` | The data tree types and the BRSON and package writers and readers. |
| `fixtures/profiles/` | Save profiles. |
| `fixtures/catalog/gltf-package-catalog.json` | The components, members and enums the glTF package writer uses, read from the decompile and held to the installed engine by `GltfCatalogEngineTests`. |
| `fixtures/images/` | Image fixtures with the values each stores (`images.json`), written by `make_images.py`: PNGs byte by byte, 16-bit included, and a JPEG through Pillow. |
| `fixtures/catalog/animation-layers-catalog.json` | The components a layered animation uses, held to the installed engine by `AnimationCatalogEngineTests`. |
| `fixtures/catalog/particle-catalog.json` | Every PhotonDust component but the legacy converters, with UnlitMaterial and StaticTexture2D, taken from the catalog Resonite.Code's generator writes for the tested build and held to the installed engine by `ParticleEngineTests`. |
| `fixtures/engine/saved-layout.json` | Key order of a record the engine saved. |
| `examples/` | Objects that must save. |

## Pipeline

1. **Check** (Resonite.Code): `Checker.Check` parses the text and holds it to the catalog. A file with an error is never written. The result holds an `ObjectModel` per object: the slot tree, each component bound to its catalog entry, each member value checked, dynamic variables already turned into their components.
2. **Write the record** (`ObjectRecordWriter`): the model becomes the data tree `Slot.Save` would write. Ids are sequential Guids, as `ReferenceTranslator` gives them, unique within the record. Each slot carries all eight slot fields and its `ParentReference` id. Each component carries only the members the text sets; a member that something references but the text leaves unset is written as `<Member>-ID`, an id with no value, so the reference resolves and the value stays the engine's default (`Worker.Load` reads it that way). Component types go into the type table, with a type version for a component whose version is above 0.
3. **Encode values** (`ValueEncoder`): each value is written the way `DataTreeConverter` writes it: vectors and quaternions as lists of floats, `colorX` with its profile as a fifth item, enums by name (flags joined by `, `), integers by their bits. `euler(x, y, z)` is turned into a quaternion with `floatQ.Euler`'s own single-precision arithmetic.
4. **Write the container** (`ObjectSaver`): a `.brson` file through `DataTreeFile.Write` with Brotli, which the engine's `DataTreeConverter.Load` reads, or a `.resonitepackage` through `ResonitePackageWriter.WriteMainObject`.

A `Uri` is stored as `@` and its text and a string starting with `@` gets a second one (`DataTreeValue.UpdateValue`, `PreprocessString`); the package importer finds the URLs it rewrites by that prefix.

**glTF packages** (`GltfPackageWriter`) run before step 1. Every mesh is converted by Resonite.Assets (`GltfToMesh`) and written to the package, and so is every image. A metallic-roughness texture is also repacked into Resonite's metallic map (`GltfTextureTable`, through Resonite.Assets' `MetallicMap` and `PixelImage`). The default scene's nodes become slots, each transform mirrored into the engine's space and a matrix decomposed (`GltfNodeTransform`). A mesh with joints placed with several skins is converted once per skin (`GltfMeshCopies`), and each punctual light becomes a `Light` on a child slot of its node (`GltfLightText`), its losses refused by name until accepted. Then each glTF material becomes the Resonite Code of the component that holds what its author wrote (`GltfMaterialText`), from the glTF 2.0 defaults where the file leaves a value out. The object text goes through the same check and writer as any other object. Each rule is keyed by the Resonite.Assets finding id it avoids (`GltfFindings`); `GltfPackageOptions.LeaveAtEngineDefault` turns a rule off. Where no component can hold the file's value, `GltfPackageException` names the reason and the id that accepts the loss.

**Layered animation** (`LayerStackPackageWriter`) also runs before step 1:
- `LayerPlan` checks the whole stack and resolves, per bone member, the stages that write it in order.
- `LayerStackText` writes each stage as components. An Animator writes a clip's tracks by index. An override is a linear mapper between the value below and the layer's pose, by the layer's weight variable, and a mask weight sets the mapper's input range. Additive layers are planned, after ProtoFlux in saved records.
- The clips go into the package as AnimX through Resonite.Assets, and the text through the same check and writer.

**UIX** (`UixObjectWriter`) also runs before step 1. `UixSpec` reads the spec and collects every problem; `UixWriter` walks the elements through `UiBuilder`, the twin of `FrooxEngine.UIX.UIBuilder` with its style state in `UiStyle`, and `UiTreeText` writes the tree as Resonite Code for the same check and writer. See [docs/uix.md](docs/uix.md).

The decompiled types each rule rests on (`Animator`, `LinearRotationMapper`, `LinearMapper3D`, `SyncPlayback`) are named in [docs/animation-layers.md](docs/animation-layers.md).

**Particle effects** (`ParticleEffectWriter`) also run before step 1:
- `ParticleRules` refuses an effect that would draw or simulate less than it says. Each rule names the PhotonDust type it comes from: a native module's `InitDependencyModule` and `AllowMultipleInstances`, the forces that return from `SimulateChunk` without a simulator, `ParticleSystem`'s capacity.
- Each image part's package URL is computed from its bytes.
- `ParticleEffectText` writes the effect in `ParticleSystemHelper`'s layout.
- The text is checked and saved like any other object, and the images are written into the package beside it.

`ParticleEffectReader` runs the other way on a checked object. A value is held as the literal `RecordReader.Literal` writes, so a preset and its read-back compare as text.

**Reading** (`RecordReader`) is the writer run backwards, against the same catalog:
- every saved id is indexed to the slot, component, member or list item it names;
- each component type is decoded from the type table, and its saved type version is held to the catalog's;
- every value is read by its catalog type;
- the text is laid out, with an `as` name on each element something points at.

`RecordEquality.ReadAndSaveAgain` saves the text through the checker and writer with the record's own header. It then compares the two trees with each id replaced by its order of first appearance; anything else that differs is a difference.

**Graphs** (`ObjectRecordWriter.Graphs`) are written from a node set Resonite.Code lowered and laid out (a `LayoutResult`, each node carrying its `NodeContent`). `ObjectSaver.LowerGraphs` hands each graph block to `GraphLowering` and `GraphLayout`; the writer never lowers or lays out, and a graph Resonite.Code cannot lower stops the save with its message. A graph block becomes a slot named for it, holding one slot per node at the layout's position. On each node slot:
- the node is a component of its binding type;
- a data input is a reference to the node it reads, or to the output member it names when the node has several;
- an impulse output is a reference to the node it fires, or to the operation member it names (`ImpulseWire.TargetOperation`);
- a drive keeps its target on the catalog's `FieldDriveBase.Proxy<T>` or `ReferenceDrive.Proxy<T>` component beside the node, saved as `FieldDriveBase<T>+Proxy`: a field of the object, or the member another node's companion holds;
- a global port (one the catalog lists in the node's `globals`) points at a companion beside the node, `GlobalReference<T>` holding an element (or nothing, for a drive to fill) or `GlobalValue<T>` holding a constant.

`RecordReader` turns such a graph slot back into a `graph` block through `GraphText` of Resonite.Code.Link. `RecordEquality` then holds the saved text to the record; where only node placement differs, `GraphLayoutRemoved` compares the two without position, rotation and scale and with drives grouped before other nodes, the order `ProtoFluxNodeGroup` runs them in.

This is how `Slot.SaveObject` saves a graph the engine built itself; `GraphRecordEngineTests` holds the two equal and watches the written graph run, and `DoorFromTextEngineTests` does the same for Resonite.Code's sliding door saved from its text, pressing its button. The record's feature flags, copied from the save profile, include `ProtoFlux`, so the engine does not run its legacy converter on it.

**Member kinds** (`ObjectRecordWriter.Members`) are saved as `ISyncMember.Save` saves them. A sync element is `{ ID, Data }` with Data from its `InternalSave`; a structure is a `SyncObject`, saved as a Worker, `{ ID, members }`, with only the members the text sets, as for a component. In Data:
- a type is its index in the record's type table, or -1 for none (`SyncType`, `SaveControl.SaveType`);
- an array holds bare values (`SyncArrayBase`); a keyframe array holds `{ Time, Value }` (`SyncLinear`) or `{ Time, Value, LeftTangent, RightTangent }` (`SyncCurve`); an array of `StripePoint` or `TubePoint` holds what each one's `IEncodable.Save` writes, `{ Position, Rotation, Width }` and `{ Position, Radius }`;
- a dictionary keys each entry by `Coder<K>.EncodeToString` (an enum by its name, a string as it is, a number by its invariant text) and saves each value as a member (`SyncDictionary`);
- a list of structures holds one structure per element (`SyncList`);
- a delegate is `{ Target, Method }`, or `{ Target }` empty for none (`SyncDelegate`); a list of delegates or of types holds each as a member of its own;
- a playback is `{ Play, Loop, RawPosition, Speed, MaxError, MaxDeviation }` (`SyncPlayback`): the text's `Position` is `RawPosition`, a part the text leaves out is written as a new playback holds it (`InternalLoad` reads the first four with no default), and `MaxError` and `MaxDeviation` are `DEFAULT_MAX_ERROR`. `Play = true` loads playing from that position.

`MemberRecordEngineTests` holds an object with every one of these kinds equal to the object the engine builds with the members' own calls, and checks each delegate resolved to the method it names. `PlaybackEngineTests` holds a stopped Animator's playback equal to the one Animator's own properties set, and watches one saved playing advance its clip with world time.

**Bone mapping** (`BipedMapper`) is separate from saving. A skeleton becomes a map from the engine's `BodyNode` names (the keys of `BipedRig.Bones`) to its nodes. The engine's own detection (`BipedRig.ClassifyBiped`) reads names first and the tree second; the mapper reads the tree and the rest positions first and the names as one more kind of evidence:

- **Frame.** Every up and side axis is tried. On each, nodes are paired by mirror symmetry; the pair whose subtrees reach the floor and fit a thigh, shin and foot (length ratios, ankle height, a turn forward into the toes) are the legs, a higher pair that fits a clavicle, upper arm, forearm and hand (offset from the middle, arm to leg ratio, a hand that branches into fingers) are the arms. The knees and toes give the facing. The axes with the lowest total cost win.
- **Trunk.** The hips are the lowest common ancestor of the four limbs, the spine is the path from there to where the arms meet, the neck and head are on the central chain above it (where the face pair and most branches leave).
- **Hands.** Finger chains leave the hand (or a palm bone); the thumb is the chain set apart by its angle, its place ahead and its length, the others are ordered by their distance from it. A metacarpal is a first joint near the wrist.
- **Names** lower or raise the cost of each choice (`BoneName` reads sides, kinds, segments and helper words in several naming schemes). A structural candidate plainly named for the bone is taken over an unnamed one. `BoneEvidence` turns either kind off, which the proof uses.

The body proportions the costs are built on (`BodyProportions`: limb ratios, ankle height, shoulder offset, head height, eye offset) default to values measured on a corpus of real avatars; `map-bones --proportions` replaces them, which is how the corpus is scored on folds the proportions were not fitted on.

Nothing is left out silently. What version 1 cannot save stops the save with `ObjectSaveException` naming it: a graph Resonite.Code does not lower, an impulse into a node with several operations that names none, a list port, an `external`, a reference into a structure, a dictionary key of several flags, a member kind without a writer.

**Finger curls** (`Hands`) stand apart from the object pipeline:
- `GltfSkinnedAvatar` reads every node as a bone with the importer's mirror applied (position `(-x, y, z)`, rotation `(x, -y, -z, w)`) and the mesh through `GltfToMesh`, so bones and vertices are in the engine's space. Blend shapes are added to the rest positions before skinning: the node's default weights, else the mesh's, then any the caller names.
- `HandPoserModel` is `HandPoser.ComputeCoordinateCompensation` and `OnCommonUpdate` in double precision: the hand axes from the proximal segments, each segment's compensation from the direction to its next segment, metacarpals held at rest unless `PoseMetacarpals` and the source tracks them.
- `FingerPose` carries the 24 joints of one hand in `BodyNode` order; `Lerp` is `FingerPoseLerp`, through the hierarchy and back. The presets are read from the decompile into `Hands/finger-pose-presets.json` by `checks/extract_finger_pose_presets.py`; the flat hand is the Point preset with every finger as straight as its index.
- `HandRegions` splits the skin by each vertex's dominant bone: palm, each finger's moving part, the segments past the proximal that are measured, the tip segment, and the hand and arm surface each finger is measured against.
- `FingerContacts` counts tip triangles crossing palm triangles (interval overlap of the two planes' common line; coplanar triangles do not cross) and finds the deepest measured vertex inside the surface through a bounding volume hierarchy (`TriangleTree`).
- `FingerCurlFitter` sweeps the lerp, finds where each finger is clear, and tunes the limits with every finger at its limit.

## Sources

The saved format comes from the decompiled engine of the build the profile names: `Slot.Save`, `Worker.Save` and `Worker.Load`, `WorkerBag`, `SyncElementList`, `SaveControl.RegisterTypeVersion`, `ReferenceTranslator`, `DataTreeConverter.WriteValue`, `floatQ.EulerRad` and `Engine.FeatureFlags`. Code comments name the type a rule comes from. `fixtures/engine/saved-layout.json` records the key order of a record the engine wrote, so the writer is held to the engine's output and not to a reading of it.

## Proof

The unit tests read every saved container back through Resonite.Assets, an independent reader, and compare it with the tree that was written. They check the key order against the engine's layout, that ids are unique and every reference lands on the element the text names, the value encodings, the defaults of unset slot properties and the refusals. Each test was checked to fail when the code it covers is broken.

The engine tests are the proof against the engine itself. `OfflineEngine` stands up FrooxEngine's own `World` in the test process without `Engine.Initialize`: the engine object is made uninitialized and given only what a world and `Slot.LoadObject` dereference (a real audio simulator with no device, a cloud interface signed in to nothing whose HTTP clients refuse and record every URL, a local database and asset manager in the test output), the data model is initialized by `EngineInitializer.InitializeFrooxEngine` as the engine does it, and world time advances at a fixed step. A package is loaded as `Slot.LoadObject` loads one. `RecordComparison` then walks the record and the built slots together. A test fails on any difference, on an exception the engine caught and logged during the frames, and on any download the load attempted. A control test saves a reference the engine cannot hold and checks the comparison reports it.

The bone mapper is held to generated neutral humanoids (`NeutralSkeletons`): named in the engine's words, in a modelling tool's suffix style and not at all, turned, A-posed, Z-up, right handed, with twist, hair, ear, breast and tail chains, stored in shuffled order. Each must map exactly. Taking the structure away must lose the unnamed and part-named ones, and does: forced to names only, 13 of the 19 bone mapping tests fail. A proportion set that expects the shoulder on the middle plane must move the upper arm, so the proportions are proven to reach the costs. `BipedRigEngineTests` runs the engine's `BipedRig.ClassifyBiped` on the same skeletons built as slots, as the importer runs it on a raw slot hierarchy, and writes that baseline for a corpus of real avatars when `RESONITE_BONE_CORPUS` names one.

`GltfPackageEngineTests` has one test per avoided import finding, on the Resonite.Assets fixture made for it. The author's value is read from the glTF in the test, and the engine default from a component the engine makes. The test fails when the engine holds anything else, and when the two expected values are equal, since such a test could not fail. Every load also checks that each mesh and texture URL names an asset the package holds. `GltfSceneEngineTests` loads whole scenes (the Resonite.Assets scene, primitive, multi-material and mirror fixtures, and variants with rotations, a matrix and an image no material samples) and holds the slot tree, each slot's matrix, the renderers and their material counts, the package's asset count and each mesh, decoded by the engine's own `MeshX`, to the file. Rendering is not proven: these tests show what the engine loads, not how a material looks (docs/gltf-import.md lists what a render would still need).

`LayerStackEngineTests` imports a layered animation as `PackageImporter` imports a package, with each AnimX moved into the local asset store. It sets the Animators' positions and the layer weights, runs frames, and holds every bone's local transform to the blend `LayerFixtures` computes from the clips with System.Numerics. Four mutation tests (a leaking mask, layers in the wrong order, a mask weight left out, reverse mapping left on) are caught by the same comparison. `LayerMeasurementEngineTests` bounds the lag and error of one override channel, set and while playing.

`ListMemberEngineTests` drives `Button.ColorDrivers[0].NormalColor` and a member of the same element the text leaves unset: the written object saves as the engine's and its drives hold the members once loaded. A structure member's id is keyed by its path under the component (`ColorDrivers[0].NormalColor`), so a reference and the member share it, and a member the text leaves unset is written into its structure as `<Member>-ID`, which `Worker.Load` reads for a structure as for a component.

`UixEngineTests` builds a spec with the engine's own `UIBuilder` and compares its save with the written package's, watches a bound slider carry its value to the controls bound to it, then lays out a stack of rows and holds each computed rect to the spec ([docs/uix.md](docs/uix.md)).

`Hands` is held to analytic answers and to the engine. The unit tests build a neutral hand of closed boxes (no real avatar is in this repository): a finger folded under the palm sinks to the depth the box sizes give and crosses on the faces that pass through it, the flat hand touches nothing, turning every bone's rest frame leaves every contact the same, and a finger crossing the palm when flat is a control failure. The hand is also written as a skinned GLB with morph targets and read back through `GltfSkinnedAvatar` and the `finger-curls` command: same bones, same skin, the blend shape weights applied, the command's limits equal to the library's. `HandPoserEngineTests` builds that hand as slots, drives it with the engine's own `HandPoser` and `FingerPoseLerp`, and holds every finger bone's rotation to `HandPoserModel` within 0.01 degrees, on straight and turned rest frames; it also holds the extracted presets to the engine's `FingerPosePresets`. `checks/mutate_finger_contacts.py` breaks the crossing test, the inside test, the depth surface, the measured segments, the clear rule, the control, the glTF mirror, the blend shape weights and the poser's compensation one at a time, and fails unless the tests catch every break.

Outside this repository the fitter was held to Blender on 60 real avatars (6094 finger steps): every palm crossing count equal, every depth within 0.00024 mm. On the three avatars whose recorded in-engine skinning used the same mesh as the file, the offline pose matches the engine's vertices within 0.0013 mm.

`ParticleEngineTests` loads every particle preset. For each one:
- the comparison above;
- the wiring the model says;
- every value the preset sets, as the engine holds it;
- none of them equal to a new component's value;
- particles alive after 60 frames of the engine's own simulation.

It also reads the rules' module tables and defaults from the engine's types, so a table that drifts from the engine fails. Rendering is a live check here too.
