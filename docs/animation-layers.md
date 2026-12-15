# Layered animation

Resonite's `Animator` plays one clip into a list of fields. It has no layers, masks or blend weights. This module writes those out of ordinary components, so an object can stack clips the way an animation controller does:

- a **base clip** that poses the rig;
- **override layers**, each blending its own pose over what is below it by a weight;
- a **mask** per layer that picks the bones, or single members of bones, it touches, each at its own weight.

Everything is a drive computed on every client from synced values. No ProtoFlux graph is written, so the object saves with this repository's writer as it is today.

Additive layers are planned. Composing a delta with the value below takes a multiplication no component does, so they wait for ProtoFlux in saved records (see [ROADMAP.md](../ROADMAP.md)). A spec that names one is refused.

## Writing one

From .NET, build a `LayerStack` (`Resonite.Objects.AnimationLayers`) and write it with `LayerStackPackageWriter.Write`. From the command line, describe it in JSON:

```json
{
  "name": "Layered Arm", "space": "Arm",
  "bones": [
    { "name": "Shoulder", "parent": null, "position": [0, 1, 0], "rotation": [0, 0, 0.258819, 0.965926] },
    { "name": "Elbow", "parent": "Shoulder", "position": [0, 0.3, 0] }
  ],
  "base": "clips/base.animx",
  "layers": [
    { "name": "Reach", "blend": "override", "clip": "clips/reach.animx", "mask": { "Shoulder": 1, "Elbow.Rotation": 0.5 } },
    { "name": "Brace", "blend": "override", "clip": "clips/brace.animx", "weight": 0.5 }
  ]
}
```

```powershell
dotnet run --project dotnet/src/Resonite.Objects.Cli -- layers arm.json --out arm.resonitepackage --profile fixtures/profiles/2026.12.15.39.json --catalog fixtures/catalog/animation-layers-catalog.json --text arm.rcode
```

- `bones` is the rig, written under the object's `Skeleton` slot. Position, rotation (x, y, z, w) and scale default to zero, identity and one.
- Clips are AnimX files, paths relative to the JSON file. Each track's node is a bone name and its property is `Position`, `Rotation` or `Scale`. They go into the package as assets, written by Resonite.Assets.
- A mask key is a bone name (every member the clip animates on it) or `Bone.Member`. The more specific key wins. A channel the mask does not name is left to the layers below. Leave the mask out to take every channel of the clip.
- `blend` is `override`, the one blend written so far.
- `weight` is the starting weight, 0 to 1, default 1.

The writer checks the whole stack before it writes anything and lists every problem it finds. Examples: a track naming no bone, a track of the wrong value type, a mask naming a channel the clip does not animate, a mask that leaves a layer nothing, a weight out of range, two layers with one name.

## What is written

```
Layered Arm                      DynamicVariableSpace "Arm"
  Skeleton
    Shoulder                     the bones
      Elbow
  Animation
    Base Layer                   StaticAnimationProvider, Animator (Fields = the first stage of each channel)
    Reach Layer                  weight variable Arm/ReachWeight, provider, Animator
      Channels                   one mapper per channel the layer touches
    Brace Layer
      Channels
```

An Animator writes track i of its clip into `Fields[i]` (`Animator.GenerateFieldMappers`). A track a layer's mask leaves out keeps its place with a `null` field, which the Animator passes over.

Per channel, each override is a `LinearRotationMapper` (rotation) or `LinearMapper3D` (position, scale):

- `TargetMin` is the value from below;
- `TargetMax` is the layer's pose, written by the layer's Animator;
- `Source` is the layer's weight variable;
- `Target` drives the next stage, or the bone.

The mapper writes `Slerp` or `Lerp(TargetMin, TargetMax, Clamp01(InverseLerp(SourceMin, SourceMax, weight)))`. A mask weight m is written as `SourceMax = 1/m`, which gives `weight * m` with no extra component. `AllowReverseMapping` is written `false`: left on, a write to the driven field (by IK, or by a user moving the bone) would write the weight back.

Overrides on one channel chain: each mapper's `Target` is the next layer's `TargetMin`, and the last one drives the bone.

## The seam to Resonite.Code

This module writes structure. Playing clips, state machines and fading weights over time are behaviour, and belong in [Resonite.Code](https://github.com/Sharkmare/Resonite.Code). The seam is:

- **Weights**: one `DynamicValueVariable<float>` per layer, `<Space>/<Layer>Weight` (the layer name in PascalCase, then `Weight`). Every mapper of the layer reads it. Behaviour writes the variable by name. It never needs a reference into the object.
- **Playback**: each layer's `Animator` is saved stopped at position 0. Its playback state (`SyncPlayback`: play, loop, position, speed) is a structured member that Resonite Code version 1 cannot write, so behaviour starts, loops and scrubs the Animators at run time. A looping Animator wraps its end back to its start (`SyncPlayback.ProcessRawPosition`).

## Limits

- **Override only.** Additive layers are planned (above).
- **Settling.** A change of clip time or weight reaches the bone on the next update, and while the clips play each update holds the blend of that update's own clip time. `LayerMeasurementEngineTests` holds both to bounds.
- **One rig per object.** The rig is written by this module. Layering onto the skeleton of an imported model waits for the import milestone (see [ROADMAP.md](../ROADMAP.md)).

## Proof

`LayerStackTests` (unit) checks the written text and record: which tracks get fields, the masks, the weight variables, the chain of overrides on one channel, every refusal, the package's AnimX assets and the command line.

`LayerStackEngineTests` imports the package into the offline engine with its clips moved into the local asset store, as `PackageImporter` does. It then sets each Animator's position and the weight variables, runs frames, and holds every bone's local position, rotation and scale to the pose `LayerFixtures` computes from the clips with `System.Numerics`. Tolerances are 0.01 degrees and 0.00001 in length. The fixture is a neutral three-bone arm with three clips, one layer overriding the other on the shoulder. It covers six combinations of clip time and weights. Four mutation tests write a known fault and must be caught by the same comparison:

- a mask that leaks;
- layers composed in the wrong order;
- a mask weight left out;
- reverse mapping left on.

`LayerMeasurementEngineTests` measures one rotation channel. Over 175 combinations of rotation and weight, a change of clip time and weight together must reach the bone within one update. While the clips play, over weights 0 to 1 and a rotation sweeping to 180 degrees, the bone must hold every update's own blend with no lag. The error in both must stay under 0.001 degrees, against about 0.00001 measured.

The playing-clip test holds each update to the blend for its own clip time and for earlier updates' times, to count how many updates the bone trails. The layer's rotation sweeps 0 to 180 degrees about a slanted axis, keyed every 15 degrees and then at 179, 179.9 and 180, and the value below it turns about another axis. Its inputs are sampled from the engine's own loaded clips. The 0.001 degree bound sits three orders of magnitude above the engine's measured noise and far below a visible error.

`OfflineEngineImportTests` checks the import the engine tests use: the clips land in the local database and load, where a package loaded as it is keeps its `packdb` URLs.

`AnimationCatalogEngineTests` holds the catalog fixture to the installed engine.
