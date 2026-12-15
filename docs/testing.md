# Testing against the engine

The engine tests in `dotnet/tests/Resonite.Objects.EngineTests` load what this library writes into FrooxEngine itself, with no client running. This page records how that offline engine is put together, since the comments in `OfflineEngine.cs` name it rather than repeat it.

## The offline engine

`OfflineEngine` runs FrooxEngine's own `World`, slots and components in the test process without `Engine.Initialize`, which would bring up a renderer, a cloud session, an audio device and the network. The `Engine` object is made uninitialized and given, one member at a time, what a `World` and `Slot.LoadObject` dereference (the members set in `OfflineEngine.Boot`). The data model is initialized as `Engine.Initialize` does it, and world time advances at a fixed 1/60 s step, so whatever reads `WorldTime` is deterministic.

The cloud is signed in to nothing. `Slot.LoadObject` rewrites asset URLs through the cloud's `Platform` and `Assets`, and `WorldConfiguration` and `User` read `Session` and `Status` every update, so those are stubbed. Every HTTP client is answered by a handler that records the URL in `RefusedDownloads` and refuses it.

The world runs the steps of `World.LocalWorld` except `CreateHostUser` and `StartRunning`, which read the cloud session, the machine id and the moderation hooks. Instead it gets a host user with fixed identity values in a running, focused world.

`OfflineEngine.ImportPackage` moves every `packdb` asset the record names into the local database and rewrites its URL, as `PackageImporter.ImportPackage` does, so the engine loads the asset the package holds. `OfflineEngine.LoadPackage` leaves the URLs as they are.

The engine catches what a component throws in its startup or update, logs it and carries on, so a broken object shows up only as log text. `OfflineEngine.SwallowedExceptions` collects those log lines, and the tests hold it empty.

The engine assembly resolvers are installed by a module initializer when the test assembly loads, before any engine type is touched. Engine types are kept in separate static classes because xUnit reflects over the test classes before the resolvers run.

## What the catalog tests hold

`GltfCatalogEngineTests` holds the hand-written glTF package catalog to the installed engine: every component type, every member's name and kind, every field's value type, every enum's values and every type version, read from the engine's own types.
