"""Writes a test catalog holding only the components and nodes a selection names, copied from a full catalog that
Resonite.Code's generator wrote from a Resonite install (`resonite-code catalog`), with every type their members and
ports name.

    python fixtures/catalog/extract_catalog.py --full FULL.json --selection graph-catalog.selection.json --out graph-catalog.json
"""
import argparse
import json
import re
from pathlib import Path

TYPE_WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")


def type_words(text: str) -> set[str]:
    return set(TYPE_WORD.findall(text or ""))


def referenced_types(entry: dict) -> set[str]:
    words: set[str] = set()
    for section in ("inputs", "references", "outputs", "typeConstraints"):
        for port_type in (entry.get(section) or {}).values():
            words |= type_words(port_type)
    for member in (entry.get("members") or {}).values():
        words |= type_words(member.get("type", "")) | type_words(member.get("target", ""))
    return words


def extract(full: dict, selection: dict) -> dict:
    out = {key: full[key] for key in ("format", "formatVersion", "engineVersion", "componentBase") if key in full}
    out["components"] = {name: full["components"][name] for name in selection["components"]}
    out["nodes"] = {name: full["nodes"][name] for name in selection["nodes"]}
    wanted: set[str] = set(selection.get("types", []))
    for entry in list(out["components"].values()) + list(out["nodes"].values()):
        wanted |= referenced_types(entry)
    wanted |= referenced_types({"members": (full.get("componentBase") or {}).get("members", {})})
    out["types"] = {name: full["types"][name] for name in sorted(wanted) if name in full["types"]}
    return out


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--full", type=Path, required=True)
    parser.add_argument("--selection", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    arguments = parser.parse_args()
    full = json.loads(arguments.full.read_text(encoding="utf-8"))
    selection = json.loads(arguments.selection.read_text(encoding="utf-8"))
    missing = [name for kind in ("components", "nodes") for name in selection[kind] if name not in full[kind]]
    if missing:
        raise SystemExit(f"the full catalog has no {', '.join(missing)}")
    catalog = extract(full, selection)
    arguments.out.write_text(json.dumps(catalog, indent=1) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {len(catalog['components'])} components, {len(catalog['nodes'])} nodes, {len(catalog['types'])} types to {arguments.out}")


if __name__ == "__main__":
    main()
