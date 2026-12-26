import sys

import mutate_finger_contacts as runner

runner.HANDS = runner.ROOT / "dotnet/src/Resonite.Objects"
runner.SUITES = {
    "unit": ["dotnet", "test", str(runner.ROOT / "dotnet/tests/Resonite.Objects.Tests"), "--filter", "FullyQualifiedName~NumberEdgeTests"],
}


def mutant(name: str, file: str, anchor: str, replacement: str) -> runner.Mutant:
    return runner.Mutant(name, file, runner.edit(anchor, replacement), "unit")


runner.MUTANTS = [
    mutant("float literal overflow saved", "Saving/ValueEncoder.cs",
           "return float.IsFinite(narrowed) && (narrowed != 0 || number == 0) ? narrowed", "return true ? narrowed"),
    mutant("ui number narrowed unchecked", "Uix/UixValues.cs",
           "return float.IsFinite(narrowed) && (narrowed != 0 || node.GetValue<double>() == 0) ? narrowed", "return true ? narrowed"),
    mutant("ui fraction truncated", "Uix/UixWriter.cs",
           "bool whole = value == Math.Truncate(value);", "bool whole = true;"),
    mutant("progress clamped silently", "Uix/UixWriter.cs",
           "if (value is < 0f or > 1f)", "if (false)"),
    mutant("tiny mask weight written", "AnimationLayers/LayerPlan.cs",
           "else if (weight > 0f && !float.IsFinite(1f / weight))", "else if (weight > 2f)"),
    mutant("layer spec number narrowed", "AnimationLayers/LayerStackSpec.cs",
           "return float.IsFinite(narrowed) && (narrowed != 0 || node.GetValue<double>() == 0) ? narrowed :", "return true ? narrowed :"),
    mutant("infinite atlas width", "Atlas/AtlasObjectWriter.cs",
           "if (!float.IsFinite(width) || width <= 0f)", "if (false)"),
    mutant("skeleton number narrowed", "Avatars/BoneMapping/BoneMappingJson.cs",
           "return float.IsFinite(narrowed) && (narrowed != 0 || number == 0) ? narrowed", "return true ? narrowed"),
    mutant("unmeasurable node kept", "Avatars/BoneMapping/Skeleton.cs",
           "if (!measurable)", "if (false)"),
    mutant("proportions unchecked", "Avatars/BoneMapping/BipedMapper.cs",
           "proportions?.Validate();", ""),
    mutant("gltf numbers unchecked", "Import/Gltf/GltfNumbers.cs",
           "if (!float.IsFinite(narrowed) || (narrowed == 0 && writtenNonZero))", "if (written.Length == 0)"),
    mutant("fit options unchecked", "Hands/FingerCurlFitter.cs",
           "if (!double.IsFinite(value))", "if (false)"),
    mutant("still animation written", "Atlas/AtlasObjectWriter.cs",
           "if (atlas.Timing.Total.Seconds <= 0)", "if (atlas.Timing.Total.Seconds < 0)"),
    mutant("fractional UV set truncated", "Import/Gltf/GltfMaterialText.cs",
           "if (written != MathF.Truncate(written) || written is < 0 or > int.MaxValue)", "if (written < 0)"),
    mutant("light normalized to nothing", "Import/Gltf/GltfLightText.cs",
           "if (intensity == 0 && authored != 0)", "if (intensity < 0)"),
]


if __name__ == "__main__":
    sys.exit(runner.main())
