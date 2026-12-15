# Roadmap

## Done

- **Milestone 1: slots to BRSON.** An object text of slots and components, checked by Resonite.Code, saved as a BRSON record or a ResonitePackage that Resonite.Assets reads back unchanged.

## Next

- **Engine tests.** A test project that loads each saved package in the engine itself and compares what the engine built with the text: slot tree, component types, references landing on the right member, and the effect of what was wired after frames run.
- **ProtoFlux in saved records.** Save the graphs of an object: nodes as components, wires as references, with the feature flags that keep the engine from running its legacy converters on them.
- **Externals.** Resolve an `external` at install time instead of refusing it.
- **Import into a package.** Bring a glTF, FBX or `.blend` model into the package with every image, material and animation it holds, as package assets the object references, without lowering any of them.
- **Read back.** Turn a saved record into Resonite Code text.
- **Python and Rust ports**, held to the same tests.
