# Architecture

## Layout

| Path | Contents |
|---|---|
| `dotnet/src/Resonite.Objects/Saving` | The writer: a checked object to the engine's saved data tree, and the tree to a container. |
| `dotnet/src/Resonite.Objects.Cli` | The `resonite-objects` command line. |
| `dotnet/tests/Resonite.Objects.Tests` | Record layout, value encoding, refusals, container round trips, command line. |
| `external/Resonite.Code` | The language. The writer consumes its `ObjectModel`, never its syntax tree. |
| `external/Resonite.Assets` | The data tree types and the BRSON and package writers and readers. |
| `fixtures/profiles/` | Save profiles. |
| `fixtures/engine/saved-layout.json` | Key order of a record the engine saved. |
| `examples/` | Objects that must save. |

## Pipeline

1. **Check** (Resonite.Code): `Checker.Check` parses the text and holds it to the catalog. A file with an error is never written. The result holds an `ObjectModel` per object: the slot tree, each component bound to its catalog entry, each member value checked, dynamic variables already turned into their components.
2. **Write the record** (`ObjectRecordWriter`): the model becomes the data tree `Slot.Save` would write. Ids are sequential Guids, as `ReferenceTranslator` gives them, unique within the record. Each slot carries all eight slot fields and its `ParentReference` id. Each component carries only the members the text sets; a member that something references but the text leaves unset is written as `<Member>-ID`, an id with no value, so the reference resolves and the value stays the engine's default (`Worker.Load` reads it that way). Component types go into the type table, with a type version for a component whose version is above 0.
3. **Encode values** (`ValueEncoder`): each value is written the way `DataTreeConverter` writes it: vectors and quaternions as lists of floats, `colorX` with its profile as a fifth item, enums by name (flags joined by `, `), integers by their bits. `euler(x, y, z)` is turned into a quaternion with `floatQ.Euler`'s own single-precision arithmetic.
4. **Write the container** (`ObjectSaver`): a `.brson` file through `DataTreeFile.Write` with Brotli, which the engine's `DataTreeConverter.Load` reads, or a `.resonitepackage` through `ResonitePackageWriter.WriteMainObject`.

Nothing is left out silently. What version 1 cannot save (a graph, an `external`, a reference into a structure, a member kind without a writer) stops the save with `ObjectSaveException` naming it.

## Sources

The saved format comes from the decompiled engine of the build the profile names: `Slot.Save`, `Worker.Save` and `Worker.Load`, `WorkerBag`, `SyncElementList`, `SaveControl.RegisterTypeVersion`, `ReferenceTranslator`, `DataTreeConverter.WriteValue`, `floatQ.EulerRad` and `Engine.FeatureFlags`. Code comments name the type a rule comes from. `fixtures/engine/saved-layout.json` records the key order of a record the engine wrote, so the writer is held to the engine's output and not to a reading of it.

## Proof

The unit tests read every saved container back through Resonite.Assets, an independent reader, and compare it with the tree that was written. They check the key order against the engine's layout, that ids are unique and every reference lands on the element the text names, the value encodings, the defaults of unset slot properties and the refusals. Each test was checked to fail when the code it covers is broken.
