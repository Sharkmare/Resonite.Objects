# FBX import

`resonite-objects import-fbx FILE.fbx --out OUT.resonitepackage --profile PROFILE.json` writes an FBX scene as a package, over the scene reader in Resonite.Assets (`FbxSceneFile`, see its `docs/formats/fbx.md`). The text of the object is checked against the catalog before it is saved, and `--text` keeps it.

## What is written

- Every model is one slot named for it, holding the model's whole local transform (pivots, offsets, pre and post rotation composed) after the engine's X mirror, as `EngineTransform` gives it. A model with shear is refused by name, and so is a geometric transform on a mesh model, which moves the geometry and not the children.
- Every mesh model gets a `MeshRenderer`, or a `SkinnedMeshRenderer` when its mesh has bones. The bones are the joint models of the skin's clusters, in cluster order, and the renderer lists one weight for each blendshape.
- Every animation stack is a `StaticAnimationProvider` under `Assets/Animations`, in seconds. The root `Animator` plays the first stack and binds one slot member for each track, in track order: `Position`, `Rotation` and `Scale` of the model's own slot, and `BlendShapeWeights[N]` of a mesh model's renderer. A blendshape track for a channel the mesh does not hold is refused by name.

## Materials

The package does not write FBX materials yet. A file with a mesh is refused unless `--leave-out materials` is given, which gives every submesh one default material. Cameras and lights are refused the same way unless `--leave-out cameras-lights` is given, which keeps only their slots.

## Losses

The mesh and animation losses of Resonite.Assets are refused by name. `--allow-mesh-loss` and `--allow-animation-loss` accept them by the same names.

## Differences from the engine's own import

Each is a finding id on the report, printed as a warning.

- `fbx-animation-on-model-slot`: the engine splits a model with pivots into a chain of slots named `Model_$AssimpFbx$_Part`, puts the keys on the last slot of the chain and leaves the other slots at their file values. The package has one slot per model, and its keys hold the whole local transform.
- `fbx-animation-tracks-only-those-animated`: the engine makes position, rotation and scale tracks for every animated model and adds a key before each constant key. The package has the tracks and keys the file has.
- `fbx-animation-in-seconds`: the engine reads FBX animation times as milliseconds, so its clip plays 1000 times too fast. The package keeps the file's seconds.
- `animator-saved-stopped`: the Animator is saved stopped at position 0 and not looping, which the engine's import sets looping.
- `animation-only-first-plays`: the Animator plays the first of several stacks, and the others are assets.

## Proof

`testing/engine_probes/fbx_package_live.py` in the workspace saves each file, spawns the package beside the engine's own import of the same file on the SERAPHIM node client, and compares every model's slot with the product of the engine's chain for it. It then sets the package Animator to each key time and compares every driven slot member with the clip's own keys, read through the engine. The engine tests `FbxPackageEngineTests` do the same offline.
