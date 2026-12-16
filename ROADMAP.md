# Roadmap

## Done

- **Milestone 1: slots to BRSON.** An object text of slots and components, checked by Resonite.Code, saved as a BRSON record or a ResonitePackage that Resonite.Assets reads back unchanged.
- **Engine tests.** Every example package loaded in the installed engine, offline, and held to its record: slot tree, component types, references landing on the right member, and the effect of what was wired after frames run.
- **Read back, slots and components.** A saved record turned into Resonite Code that saves back to the same record, proven again in the engine by comparing what it saves of both.
- **ProtoFlux in saved records, the writer.** A graph lowered to nodes and laid out by Resonite.Code is written as the engine saves one: a slot per node at its layout position, each node a component, wires as references, a drive's target on its proxy and a global port on a GlobalReference. Held in the engine to the same graph built with the engine's own calls, and seen to run.
- **ProtoFlux in saved records, from text.** A graph block of an object text is lowered and laid out by Resonite.Code and saved with the object. Resonite.Code's sliding door saved from its text equals the door the engine builds, and opens in the engine when its button is pressed.
- **Every member kind the language writes.** Types and lists of them, arrays, linear and curve keyframes, dictionaries, structures and lists of them, delegates and lists of them, playbacks, saved as the engine saves each one, and held in the engine to the same object built with the members' own calls.
- **glTF materials in a package.** One unskinned glTF mesh written as a package whose materials, textures and renderer follow the file where the engine's import does not (the Resonite.Assets findings with package route `format-can`), each proven in the engine.
- **Static glTF scenes in a package.** The default scene's node tree as slots with each transform mirrored as the import mirrors it, every mesh and primitive, and every image as a package asset, the metallic-roughness texture repacked into Resonite's metallic map. Skins, animations, cameras and lights are refused by name. Held in the engine to the file: slots, transforms, renderers, asset count and mesh data.
- **Layered animation.** A rig, a base clip, and override layers with masks per bone or member and blend weights, written from components alone with each clip as an AnimX asset, and posed in the engine to the blend computed from the clips. Behaviour drives the weights and playback through Resonite.Code (see docs/animation-layers.md).
- **Particle systems.** A model, rules, writer, reader and six presets (fire, smoke, sparks, magic, dust, trails) for PhotonDust effects. Each preset is proven on the offline engine: wiring, values, no restated defaults, particles alive.

- **UIX, layout.** A canvas with panels, stacks, grids, scroll areas, spacers, texts and images written from a JSON spec as the engine's `UIBuilder` makes them, with the default font and text material held in the object (see docs/uix.md).
- **UIX controls with their binds.** Buttons, sliders, checkboxes, text fields, progress bars, radios and repeats, bound to a field of the object or a dynamic variable, with the sprites RadiantUI shares held in the object. Tabs and dropdowns hold their state without their presses. Under the radiant preset, labels fade through a colour driver in `Direct` mode.

## Next

- **ProtoFlux list ports.** Save a node whose input is a list port, which the writer refuses today.
- **Additive animation layers.** Layers that add their clip's change to the pose below by a weight, composed by ProtoFlux saved with the object.
- **Externals.** Resolve an `external` at install time instead of refusing it.
- **Import into a package.** Bring the rest of a model into the package: skins and their bone slots, animations, cameras and lights, and FBX and `.blend`.
- **Negative scale.** A glTF package keeps a node's negative scale on its slot, which the engine's model import drops (Resonite.Assets finding RASSET-30). A node render shows the kept scale drawing the faces the same scene draws with its transforms baked into the vertices (`testing/engine_probes/gltf_render`, check `mirror`). Left: a toggle that bakes the reflection into the MeshX instead.
- **Read back graphs.** Write the ProtoFlux nodes of a record as graphs instead of refusing them. This needs the catalog's node encodings (Resonite.Code's generated catalog), and it reads records the engine saved with that catalog.
- **UIX actions.** What a press does, written by Resonite.Code at the seam each control leaves (RCODE-18), tabs and dropdowns included; the spec read from Code's `ui` syntax as well as JSON.
- **UIX, match the in-game save.** An opt-in mode that puts the default font and text material in the record's top-level Assets, as an in-game save does, once Resonite.Code writes top-level record assets. A text with no font stays a refusal.
- **Animated atlases.** An animated image as an object: AtlasInfo and UVAtlasAnimator timed by an Animator playing an AnimX clip, each frame at its own delay; a world-time driver as an option. A world form on a quad and a UIX form on a RawImage.
- **HTML to UIX.** A module users opt into that turns an HTML page into UIX through the builder, with its measured limits and its diff check.
- **Read particle systems from a live world.** Read a running PhotonDust system into the particle model through its object text, and hold structure and array members (simulation spaces, gradients) once the record writer writes them.
- **Avatar setup.** A full avatar written as a record or package: biped rig, IK, measured references, dynamic bones, blendshape drives, context menu and materials, on neutral fixtures.
- **Relational bone mapping.** A humanoid mapped from the skeleton's structure and relations as well as its bone names.
- **Finger curls without clipping.** Finger poses fitted to the avatar's own geometry so fingers close without passing through each other or the palm.
- **Avatar materials.** Change an avatar's shaders, textures and values, keeping every value as the user set it.
- **Avatars from Unity packages.** Find an avatar and its setup in a Unity package scene or prefab and build the Resonite avatar from it.
- **Python and Rust ports**, held to the same tests.
