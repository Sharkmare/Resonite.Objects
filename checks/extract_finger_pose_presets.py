"""Transcribe the engine's finger pose presets from a decompiled FrooxEngine into the JSON the hands library embeds.

    python checks/extract_finger_pose_presets.py --source DECOMPILE/FrooxEngine/FrooxEngine/FingerPosePresets.cs
        --build 2026.12.15.39 [--out dotnet/src/Resonite.Objects/Hands/finger-pose-presets.json]

FingerPosePresets' static constructor sets every joint of Idle, Fist and Point with SetPose(BodyNode, float3, floatQ).
Each literal is rounded to float32 as the C# compiler rounds it; a constant the decompiler wrote as an expression
(`MathF.PI * -52f / 165f`) is evaluated in float32 one operation at a time. The engine test
FingerPosePresetEngineTests holds the result to the installed engine's own preset values.
"""
import argparse
import json
import os
import re
import struct

SET_POSE = re.compile(r"(\w+)\.SetPose\(BodyNode\.(\w+), new float3\(([^)]*)\), new floatQ\(([^)]*)\)\);")
DEFAULT_OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "dotnet", "src", "Resonite.Objects",
                           "Hands", "finger-pose-presets.json")


def float32(value):
    return struct.unpack("<f", struct.pack("<f", value))[0]


def literal(text):
    """One float argument: a literal like -0.0063486164f, or a product and quotient of literals and MathF.PI."""
    tokens = re.findall(r"MathF\.PI|-?\d+(?:\.\d+)?(?:[eE]-?\d+)?f?|[*/]", text.replace(" ", ""))
    if "".join(tokens) != text.replace(" ", ""):
        raise ValueError(f"cannot read the float expression {text!r}")
    value, operator = None, None
    for token in tokens:
        if token in "*/":
            operator = token
            continue
        operand = float32(3.141592653589793) if token == "MathF.PI" else float32(float(token.rstrip("f")))
        if value is None:
            value = operand
        else:
            value = float32(value * operand if operator == "*" else value / operand)
    return value


def presets_from(source):
    presets = {}
    for preset, node, position, rotation in SET_POSE.findall(source):
        side = "Left" if node.startswith("Left") else "Right"
        joints = presets.setdefault(preset, {}).setdefault(side, [])
        joints.append({"node": node[len(side):],
                       "position": [literal(v) for v in position.split(",")],
                       "rotation": [literal(v) for v in rotation.split(",")]})
    return presets


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--source", required=True, help="the decompiled FingerPosePresets.cs")
    parser.add_argument("--build", required=True, help="the engine build the decompile is of")
    parser.add_argument("--out", default=DEFAULT_OUT)
    args = parser.parse_args()
    with open(args.source, encoding="utf-8") as handle:
        presets = presets_from(handle.read())
    for name, sides in presets.items():
        for side, joints in sides.items():
            if len(joints) != 24:
                raise SystemExit(f"{name} {side}: {len(joints)} joints, expected 24")
    document = {"source": "FrooxEngine.FingerPosePresets", "build": args.build,
                "units": "metres and quaternions (x, y, z, w) in the engine's canonical hand space",
                "presets": presets}
    with open(args.out, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(document, handle, indent=1)
        handle.write("\n")
    print(f"{len(presets)} presets ({', '.join(presets)}) -> {args.out}")


if __name__ == "__main__":
    main()
