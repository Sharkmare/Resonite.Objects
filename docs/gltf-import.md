# glTF import

A rule of the glTF package writer that comes from the formats on either side, which the comment in `GltfMaterialText.cs` names rather than repeats.

## Metallic and roughness

Resonite reads metallic from the red channel and smoothness from alpha, while glTF packs metal in blue and roughness in green. Repacking the image is a conversion that belongs to Resonite.Assets, so until it exists a `metallicRoughnessTexture` is refused instead of misread.
