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

Slots with every slot property, components with the members the text sets, references and drives between them, lists, and dynamic variable spaces and variables. A record is written the way the engine's `Slot.Save` writes one: the same keys in the same order, a type table with type versions, and the feature flags of the build it is for.

Version 1 refuses what it cannot save yet instead of leaving it out: a ProtoFlux graph and an `external` stop the save with a message. Assets inside the package (meshes, textures, materials made from imported files, animations) come with the import milestone; see [ROADMAP.md](ROADMAP.md).

## The command line

`resonite-objects save FILE.rcode --out OUT --profile PROFILE.json [--catalog CATALOG.json] [--object NAME]`

- `--out` ends in `.resonitepackage` or `.brson`, which picks the container.
- `--profile` names the engine version and feature flags the record is written for. [fixtures/profiles/](fixtures/profiles/) holds the profile of the build the tests are written against. A record without a feature flag is loaded through the engine's legacy converters, so the profile must match the build that will load it.
- `--catalog` (or the `RESONITE_CODE_CATALOG` environment variable) is the Resonite Code catalog; this repository ships none, the tests use the test catalog of the Resonite.Code submodule.
- `--object` picks one object from a file that holds several.

Exit codes: 0 saved, 1 the file has errors or holds something version 1 cannot save, 2 misuse.

## Layout

| Path | Contents |
|---|---|
| `dotnet/` | library `Resonite.Objects`, command line `resonite-objects`, unit tests and engine tests |
| `external/Resonite.Assets` | submodule: data tree, BRSON and package reading and writing |
| `external/Resonite.Code` | submodule: the language, its parser and checker, the test catalog |
| `fixtures/profiles/` | save profiles: engine version and feature flags |
| `fixtures/engine/` | the layout of a record the engine saved, which written records are held to |
| `examples/` | objects that must save |
| `checks/` | test groups: `python checks/changed_tests.py` runs the tests for what changed |

See [ARCHITECTURE.md](ARCHITECTURE.md) for how the code is layered, [CONTRIBUTING.md](CONTRIBUTING.md) for changes and [AI_POLICY.md](AI_POLICY.md) for using AI tools.

## Requirements

- .NET SDK 11
- the submodules: `git submodule update --init`

## Testing

```powershell
dotnet test dotnet/Resonite.Objects.slnx
```

The unit tests save every example and the test objects, read each container back with Resonite.Assets and hold the record to the engine's layout.

The engine tests (`dotnet/tests/Resonite.Objects.EngineTests`) load every example package in the installed engine's own `World`, offline: no renderer, network, cloud session or audio device. After frames run they hold what the engine built to the record (slot tree, component types in order, every reference on the element it names) and read values the running engine holds, such as a `ValueCopy` that has copied. They are compiled against and loaded from the install's `Headless` folder (`RESONITE_DIR`, default the Steam install); without one each reports Skipped. Nothing of the engine is copied into this repository or beside the tests.

## License

MIT, see [LICENSE](LICENSE).
