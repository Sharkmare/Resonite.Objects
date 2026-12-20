namespace Resonite.Objects.Tests;

/// <summary>An override giving the one material a toon material, every texture role and a panner.</summary>
internal static class GltfMaterialOverrideFixtures
{
    internal const string ToonOverride = """
        {
          "format": "resonite-objects-material-overrides",
          "formatVersion": 1,
          "materials": {
            "0": {
              "type": "XiexeToonMaterial",
              "members": {
                "Color": {"color": [0.25, 0.5, 0.75, 1]},
                "MainTexture": {"texture": 0},
                "MetallicGlossMap": {"texture": 0, "as": "metallic-gloss"},
                "OcclusionMap": {"texture": 0, "as": "linear"},
                "Glossiness": 0.375,
                "RimIntensity": 0.625,
                "Outline": "Lit",
                "OutlineWidth": 0.2,
                "UseVertexColors": true
              },
              "drivers": [
                {"type": "Panner2D", "drive": "_target", "target": "MainTextureOffset", "members": {"_speed": {"float2": [0.5, -0.25]}}}
              ]
            }
          }
        }
        """;
}
