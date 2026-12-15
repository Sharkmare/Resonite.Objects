# Roadmap

## Done

- **Milestone 1: slots to BRSON.** An object text of slots and components, checked by Resonite.Code, saved as a BRSON record or a ResonitePackage that Resonite.Assets reads back unchanged.
- **Engine tests.** Every example package loaded in the installed engine, offline, and held to its record: slot tree, component types, references landing on the right member, and the effect of what was wired after frames run.
- **glTF materials in a package.** One unskinned glTF mesh written as a package whose materials, textures and renderer follow the file where the engine's import does not (the Resonite.Assets findings with package route `format-can`), each proven in the engine.

## Next

- **ProtoFlux in saved records.** Save the graphs of an object: nodes as components, wires as references, with the feature flags that keep the engine from running its legacy converters on them.
- **Externals.** Resolve an `external` at install time instead of refusing it.
- **Import into a package.** Bring the rest of a model into the package: the node tree with its transforms, skins and their bone slots, every mesh and image, animations, and FBX and `.blend`. A metallic-roughness texture needs Resonite.Assets to repack it into Resonite's layout before a material can use it.
- **Read back.** Turn a saved record into Resonite Code text.
- **Python and Rust ports**, held to the same tests.
