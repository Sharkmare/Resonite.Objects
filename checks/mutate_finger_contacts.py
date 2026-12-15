"""Breaks the finger contact, glTF avatar and hand poser code one way at a time and shows the hand tests catch each break.

Every mutant makes its edits in one source file (each anchor must occur exactly once), runs the suite that should
fail, and restores the file whatever happens. A mutant whose suite still passes is a hole in the tests: exit 1.

    python checks/mutate_finger_contacts.py [--only NAME] [--list] [--out REPORT.json]
"""
import argparse
import json
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HANDS = ROOT / "dotnet/src/Resonite.Objects/Hands"
SUITES = {
    "unit": ["dotnet", "test", str(ROOT / "dotnet/tests/Resonite.Objects.Tests"), "--filter", "FullyQualifiedName~.Hands."],
    "engine": ["dotnet", "test", str(ROOT / "dotnet/tests/Resonite.Objects.EngineTests"), "--filter", "FullyQualifiedName~HandPoserEngineTests"],
}


@dataclass(frozen=True)
class Mutant:
    name: str
    file: str
    edits: tuple[tuple[str, str], ...]
    suite: str


def edit(anchor: str, replacement: str) -> tuple[tuple[str, str], ...]:
    return ((anchor, replacement),)


MUTANTS = [
    Mutant("crossing never overlaps", "TriangleGeometry.cs", edit(
           "return aLow < bHigh && bLow < aHigh;", "return false;"), "unit"),
    # Coplanar pairs are refused twice (SameSide and the degenerate line): breaking one alone is an equivalent mutant.
    Mutant("coplanar counts as crossing", "TriangleGeometry.cs", (
        (" || (d0 == 0 && d1 == 0 && d2 == 0);", ";"),
        ("if (direction.SqrMagnitude <= 1e-30 * normalA.SqrMagnitude * normalB.SqrMagnitude)\n            return false;",
         "if (direction.SqrMagnitude <= 1e-30 * normalA.SqrMagnitude * normalB.SqrMagnitude)\n            return true;"),
    ), "unit"),
    Mutant("inside threshold above one", "FingerContacts.cs", edit(
           "public const double InsideWinding = 0.5;", "public const double InsideWinding = 1.5;"), "unit"),
    Mutant("outside counted as inside", "FingerContacts.cs", edit(
           "if (Math.Abs(surface.WindingNumber(point)) < InsideWinding)",
           "if (Math.Abs(surface.WindingNumber(point)) >= InsideWinding)"), "unit"),
    Mutant("shallowest vertex reported", "FingerContacts.cs", edit(
           "if (deepest < 0 || depth[i] > depth[deepest])", "if (deepest < 0 || depth[i] < depth[deepest])"), "unit"),
    Mutant("finger measured against its own skin", "HandRegions.cs", edit(
           "TrianglesWithin(triangles, v => InArm(v) && !fingerVertexSet.Contains(v))",
           "TrianglesWithin(triangles, v => InArm(v))"), "unit"),
    Mutant("proximal segment measured", "HandRegions.cs", edit(
           "if (segment != Segment.Proximal)", "if (true)"), "unit"),
    Mutant("depth tolerance ignored", "FingerCurlFitter.cs", edit(
           "&& contact.Depth <= flat.Depth + options.DepthTolerance;", ";"), "unit"),
    Mutant("flat hand crossing not a control failure", "FingerCurlFitter.cs", edit(
           "if (contact.Finger != Finger.Thumb && contact.PalmCrossings > 0)",
           "if (contact.Finger != Finger.Thumb && contact.PalmCrossings > 1000)"), "unit"),
    Mutant("bone rotation not mirrored", "SkinnedMesh.cs", edit(
           "new Quat(rotation.X, -rotation.Y, -rotation.Z, rotation.W), scale));", "rotation, scale));"), "unit"),
    Mutant("blend shape weight ignored", "SkinnedMesh.cs", edit(
           "double scale = weights[shape] / frame.Weight;", "double scale = 1 / frame.Weight;"), "unit"),
    Mutant("named blend shape weight ignored", "SkinnedMesh.cs", edit(
           "            weights[shape] = weight;\n", ""), "unit"),
    Mutant("thumb up axis flipped", "HandPoserModel.cs", edit(
           "isLeft ? localRight : -localRight", "isLeft ? -localRight : localRight"), "engine"),
    Mutant("hand compensation dropped", "HandPoserModel.cs", edit(
           "Quat handCompensation = Quat.LookRotation(HandForward, HandUp);",
           "Quat handCompensation = Quat.Identity;"), "engine"),
]


def apply_mutant(source: str, mutant: Mutant) -> str:
    for anchor, replacement in mutant.edits:
        count = source.count(anchor)
        if count != 1:
            raise SystemExit(f"{mutant.name}: anchor occurs {count} times in {mutant.file}, expected once: {anchor!r}")
        source = source.replace(anchor, replacement)
    return source


def run_mutant(mutant: Mutant) -> dict:
    path = HANDS / mutant.file
    original = path.read_bytes()
    mutated = apply_mutant(original.decode("utf-8"), mutant)
    started = time.monotonic()
    try:
        path.write_bytes(mutated.encode("utf-8"))
        completed = subprocess.run(SUITES[mutant.suite], capture_output=True, text=True)
    finally:
        path.write_bytes(original)
    output = completed.stdout + completed.stderr
    compiled = "error CS" not in output
    return {
        "mutant": mutant.name,
        "file": mutant.file,
        "suite": mutant.suite,
        "killed": completed.returncode != 0 and compiled,
        "compile_error": not compiled,
        "summary": next((line.strip() for line in output.splitlines() if "Passed!" in line or "Failed!" in line), ""),
        "seconds": round(time.monotonic() - started, 1),
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--only", help="run the one mutant of this name")
    parser.add_argument("--list", action="store_true", help="list the mutants and exit")
    parser.add_argument("--out", type=Path, help="write the results as JSON")
    arguments = parser.parse_args()

    selected = [m for m in MUTANTS if arguments.only in (None, m.name)]
    if arguments.list or not selected:
        for mutant in MUTANTS:
            print(f"{mutant.suite:6} {mutant.name}")
        return 0 if arguments.list else 2
    for mutant in selected:
        apply_mutant((HANDS / mutant.file).read_text(encoding="utf-8"), mutant)

    results = []
    for mutant in selected:
        result = run_mutant(mutant)
        results.append(result)
        verdict = "killed" if result["killed"] else ("COMPILE ERROR" if result["compile_error"] else "SURVIVED")
        print(f"{verdict:13} {mutant.suite:6} {mutant.name}  ({result['seconds']} s)  {result['summary']}", flush=True)
    killed = sum(r["killed"] for r in results)
    print(f"{killed} of {len(results)} mutants killed")
    if arguments.out:
        arguments.out.write_text(json.dumps({"killed": killed, "total": len(results), "mutants": results}, indent=2) + "\n", encoding="utf-8")
    return 0 if killed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())
