# Architecture

## Layout

| Path | Contents |
|---|---|
| `dotnet/src/Resonite.Objects/Saving` | The writer: a checked object to the engine's saved data tree, and the tree to a container. |
| `dotnet/src/Resonite.Objects/Import/Gltf` | The glTF package writer: one mesh of a glTF file as Resonite Code with its materials and textures, saved through the writer above with the mesh and images as package assets. |
| `dotnet/src/Resonite.Objects/AnimationLayers` | Layered animation: a rig, a base clip and override layers with masks and weights, checked as a whole, written as Resonite Code of components only and saved with each clip as an AnimX package asset. |
| `dotnet/src/Resonite.Objects/Reading` | The reader: a saved record to Resonite Code, and the comparison that holds the text's own save to the record. |
| `dotnet/src/Resonite.Objects/Text` | Literals and names written as Resonite Code text, each parsing back to what it was written from. |
| `dotnet/src/Resonite.Objects/Import/Images` | PNG and JPEG decoding through StbImageSharp, at the stored bit depth with no colour conversion. |
| `dotnet/src/Resonite.Objects.Cli` | The `resonite-objects` command line. |
| `dotnet/tests/Resonite.Objects.Tests` | Record layout, value encoding, refusals, container round trips, command line. |
| `dotnet/tests/Resonite.Objects.EngineTests` | Saved packages loaded in the installed engine, offline, and held to their records. |
| `external/Resonite.Code` | The language. The writer consumes its `ObjectModel`, never its syntax tree. |
| `external/Resonite.Assets` | The data tree types and the BRSON and package writers and readers. |
| `fixtures/profiles/` | Save profiles. |
| `fixtures/catalog/gltf-package-catalog.json` | The components, members and enums the glTF package writer uses, read from the decompile and held to the installed engine by `GltfCatalogEngineTests`. |
| `fixtures/images/` | Image fixtures with the values each stores (`images.json`), written by `make_images.py`: PNGs byte by byte, 16-bit included, and a JPEG through Pillow. |
| `fixtures/catalog/animation-layers-catalog.json` | The components a layered animation uses, held to the installed engine by `AnimationCatalogEngineTests`. |
| `fixtures/engine/saved-layout.json` | Key order of a record the engine saved. |
| `examples/` | Objects that must save. |

## Pipeline

1. **Check** (Resonite.Code): `Checker.Check` parses the text and holds it to the catalog. A file with an error is never written. The result holds an `ObjectModel` per object: the slot tree, each component bound to its catalog entry, each member value checked, dynamic variables already turned into their components.
2. **Write the record** (`ObjectRecordWriter`): the model becomes the data tree `Slot.Save` would write. Ids are sequential Guids, as `ReferenceTranslator` gives them, unique within the record. Each slot carries all eight slot fields and its `ParentReference` id. Each component carries only the members the text sets; a member that something references but the text leaves unset is written as `<Member>-ID`, an id with no value, so the reference resolves and the value stays the engine's default (`Worker.Load` reads it that way). Component types go into the type table, with a type version for a component whose version is above 0.
3. **Encode values** (`ValueEncoder`): each value is written the way `DataTreeConverter` writes it: vectors and quaternions as lists of floats, `colorX` with its profile as a fifth item, enums by name (flags joined by `, `), integers by their bits. `euler(x, y, z)` is turned into a quaternion with `floatQ.Euler`'s own single-precision arithmetic.
4. **Write the container** (`ObjectSaver`): a `.brson` file through `DataTreeFile.Write` with Brotli, which the engine's `DataTreeConverter.Load` reads, or a `.resonitepackage` through `ResonitePackageWriter.WriteMainObject`.

A `Uri` is stored as `@` and its text and a string starting with `@` gets a second one (`DataTreeValue.UpdateValue`, `PreprocessString`); the package importer finds the URLs it rewrites by that prefix.

**glTF packages** (`GltfPackageWriter`) run before step 1. The mesh is converted by Resonite.Assets (`GltfToMesh`) and written to the package with every image a material samples. Then each glTF material becomes the Resonite Code of the component that holds what its author wrote (`GltfMaterialText`), from the glTF 2.0 defaults where the file leaves a value out. The object text goes through the same check and writer as any other object. Each rule is keyed by the Resonite.Assets finding id it avoids (`GltfFindings`); `GltfPackageOptions.LeaveAtEngineDefault` turns a rule off. Where no component can hold the file's value, `GltfPackageException` names the reason and the id that accepts the loss.

**Layered animation** (`LayerStackPackageWriter`) also runs before step 1:
- `LayerPlan` checks the whole stack and resolves, per bone member, the stages that write it in order.
- `LayerStackText` writes each stage as components. An Animator writes a clip's tracks by index. An override is a linear mapper between the value below and the layer's pose, by the layer's weight variable, and a mask weight sets the mapper's input range. Additive layers are planned, after ProtoFlux in saved records.
- The clips go into the package as AnimX through Resonite.Assets, and the text through the same check and writer.

The decompiled types each rule rests on (`Animator`, `LinearRotationMapper`, `LinearMapper3D`, `SyncPlayback`) are named in [docs/animation-layers.md](docs/animation-layers.md).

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
- a drive keeps its target on a `FieldDriveBase<T>+Proxy` or `ReferenceDrive<T>+Proxy` component beside the node: a field of the object, or the member another node's companion holds;
- a global port points at a companion beside the node, `GlobalReference<T>` holding an element (or nothing, for a drive to fill) or `GlobalValue<T>` holding a constant.

This is how `Slot.SaveObject` saves a graph the engine built itself; `GraphRecordEngineTests` holds the two equal and watches the written graph run, and `DoorFromTextEngineTests` does the same for Resonite.Code's sliding door saved from its text, pressing its button. The record's feature flags, copied from the save profile, include `ProtoFlux`, so the engine does not run its legacy converter on it.

**Member kinds** (`ObjectRecordWriter.Members`) are saved as `ISyncMember.Save` saves them. A sync element is `{ ID, Data }` with Data from its `InternalSave`; a structure is a `SyncObject`, saved as a Worker, `{ ID, members }`, with only the members the text sets, as for a component. In Data:
- a type is its index in the record's type table, or -1 for none (`SyncType`, `SaveControl.SaveType`);
- an array holds bare values (`SyncArrayBase`); a keyframe array holds `{ Time, Value }` (`SyncLinear`) or `{ Time, Value, LeftTangent, RightTangent }` (`SyncCurve`);
- a dictionary keys each entry by `Coder<K>.EncodeToString` (an enum by its name, a string as it is, a number by its invariant text) and saves each value as a member (`SyncDictionary`);
- a list of structures holds one structure per element (`SyncList`);
- a delegate is `{ Target, Method }`, or `{ Target }` empty for none (`SyncDelegate`); a list of delegates or of types holds each as a member of its own;
- a playback is `{ Play, Loop, RawPosition, Speed, MaxError, MaxDeviation }` (`SyncPlayback`): the text's `Position` is `RawPosition`, a part the text leaves out is written as a new playback holds it (`InternalLoad` reads the first four with no default), and `MaxError` and `MaxDeviation` are `DEFAULT_MAX_ERROR`. `Play = true` loads playing from that position.

`MemberRecordEngineTests` holds an object with every one of these kinds equal to the object the engine builds with the members' own calls, and checks each delegate resolved to the method it names. `PlaybackEngineTests` holds a stopped Animator's playback equal to the one Animator's own properties set, and watches one saved playing advance its clip with world time.

Nothing is left out silently. What version 1 cannot save stops the save with `ObjectSaveException` naming it: a graph Resonite.Code does not lower, an impulse into a node with several operations that names none, a list port, an `external`, a reference into a structure, a dictionary key of several flags, a member kind without a writer.

## Sources

The saved format comes from the decompiled engine of the build the profile names: `Slot.Save`, `Worker.Save` and `Worker.Load`, `WorkerBag`, `SyncElementList`, `SaveControl.RegisterTypeVersion`, `ReferenceTranslator`, `DataTreeConverter.WriteValue`, `floatQ.EulerRad` and `Engine.FeatureFlags`. Code comments name the type a rule comes from. `fixtures/engine/saved-layout.json` records the key order of a record the engine wrote, so the writer is held to the engine's output and not to a reading of it.

## Proof

The unit tests read every saved container back through Resonite.Assets, an independent reader, and compare it with the tree that was written. They check the key order against the engine's layout, that ids are unique and every reference lands on the element the text names, the value encodings, the defaults of unset slot properties and the refusals. Each test was checked to fail when the code it covers is broken.

The engine tests are the proof against the engine itself. `OfflineEngine` stands up FrooxEngine's own `World` in the test process without `Engine.Initialize`: the engine object is made uninitialized and given only what a world and `Slot.LoadObject` dereference (a real audio simulator with no device, a cloud interface signed in to nothing whose HTTP clients refuse and record every URL, a local database and asset manager in the test output), the data model is initialized by `EngineInitializer.InitializeFrooxEngine` as the engine does it, and world time advances at a fixed step. A package is loaded as `Slot.LoadObject` loads one. `RecordComparison` then walks the record and the built slots together. A test fails on any difference, on an exception the engine caught and logged during the frames, and on any download the load attempted. A control test saves a reference the engine cannot hold and checks the comparison reports it.

`GltfPackageEngineTests` has one test per avoided import finding, on the Resonite.Assets fixture made for it. The author's value is read from the glTF in the test, and the engine default from a component the engine makes. The test fails when the engine holds anything else, and when the two expected values are equal, since such a test could not fail. Every load also checks that each mesh and texture URL names an asset the package holds. Rendering is not proven: these tests show what the engine loads, not how a material looks.

`LayerStackEngineTests` imports a layered animation as `PackageImporter` imports a package, with each AnimX moved into the local asset store. It sets the Animators' positions and the layer weights, runs frames, and holds every bone's local transform to the blend `LayerFixtures` computes from the clips with System.Numerics. Four mutation tests (a leaking mask, layers in the wrong order, a mask weight left out, reverse mapping left on) are caught by the same comparison. `LayerMeasurementEngineTests` bounds the lag and error of one override channel, set and while playing.
