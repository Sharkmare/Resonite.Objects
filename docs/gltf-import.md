# glTF import

The rules of the glTF package writer that come from the formats on either side, which the comments in `GltfMaterialText.cs` and `GltfNodeTransform.cs` name rather than repeat.

## Metallic and roughness

Resonite reads metallic from the red channel and smoothness from alpha, while glTF packs metal in blue and roughness in green. Repacking the image is a conversion that belongs to Resonite.Assets. Its `MetallicMap.FromGltfMetallicRoughness` repacks the pixels, but Resonite.Assets has no way yet to write the repacked map back as image bytes, so a `metallicRoughnessTexture` is refused instead of misread.

## Node transforms

The engine's import mirrors a glTF scene on X into its left-handed space, and Resonite.Assets converts meshes the same way, so each node's transform is mirrored to match: a translation's x and a rotation's y and z change sign, a scale is kept. These are sign changes, so the slot holds the file's bits. The engine normalizes a rotation as it sets one (`Slot.LocalRotation` keeps `value.FastNormalized`), so a loaded slot holds the file's rotation normalized.

A matrix is mirrored the same way and decomposed into position, rotation and scale in double precision. A matrix whose last row is not `0, 0, 0, 1`, that flattens an axis to zero, or whose axes are more than 1e-5 off perpendicular unit length is refused: a slot holds no shear or projection. A mirroring matrix puts its mirror on X, the axis the engine's `float4x4.Decompose` rebuilds from Y and Z. The decomposed parts are stored as floats, so the slot's matrix can differ from the file's by float rounding: the writer refuses one that is more than 1e-6 of its largest element off, and the engine tests hold every loaded slot's `TRS` to the file's matrix within that bound.

## Scene

The package holds the default scene (`scene`, else the first). A file with no scene holds every node without a parent. A second scene and a node in no scene are refused, since one object holds one tree. Every mesh of the file is a package asset, placed by a `MeshRenderer` (a `SkinnedMeshRenderer` for a mesh with blendshapes) on each node that names it. A mesh no node places is an asset with no renderer. An image no material samples gets a `StaticTexture2D` at the engine's defaults, so the object holds it. The assets sit under `Assets/Meshes`, `Assets/Materials` and `Assets/Textures`.

## What rendering would still need

The engine tests load each package in the offline engine, which has no renderer. They prove the slots, transforms, components, asset count and mesh data the engine holds. They do not prove:

- that a material looks as the file's author meant: the shader output of each PBS, dual-sided, multi-UV and unlit material, in a live client;
- that a negative scale draws with the right faces: a mirrored transform turns its triangles' winding around, and only a renderer shows which faces it culls;
- that each image decodes in the engine's texture pipeline: the tests check every texture names an asset the package holds, not that the engine decodes it;
- that a large scene stays affordable: draw calls, texture memory and frame time.
