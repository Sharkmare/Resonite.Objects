"""Copies the components, nodes, types and structures a selection names out of a catalog `resonite-code catalog` wrote.

    python fixtures/catalog/extract_catalog.py --full FULL.json --selection graph-catalog.selection.json --out graph-catalog.json
"""
import argparse
import json
import re
from pathlib import Path

# A nested type is keyed through its declaring type, as `RootSpace.DefaultSpace`.
TYPE_WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*")


def type_words(text: str) -> set[str]:
    return set(TYPE_WORD.findall(text or ""))


def member_types(member: dict) -> set[str]:
    words: set[str] = set()
    for key in ("type", "target", "keyType", "signature"):
        words |= type_words(member.get(key, ""))
    if member.get("value"):
        words |= member_types(member["value"])
    return words


def referenced_types(entry: dict) -> set[str]:
    words: set[str] = set()
    for section in ("inputs", "references", "outputs", "typeConstraints"):
        for port_type in (entry.get(section) or {}).values():
            words |= type_words(port_type)
    for member in (entry.get("members") or {}).values():
        words |= member_types(member)
    return words


def structure_names(member: dict) -> set[str]:
    names = {member["type"].split("<")[0]} if member.get("kind") == "struct" and member.get("type") else set()
    if member.get("value"):
        names |= structure_names(member["value"])
    return names


# A struct member's type is its sync object's key with the arguments filled in, so it is matched by name alone.
def referenced_structures(full: dict, entries: list[dict]) -> dict:
    by_base_name = {key.split("<")[0]: key for key in full.get("syncObjects", {})}
    pending = [name for entry in entries for member in (entry.get("members") or {}).values() for name in structure_names(member)]
    found: dict = {}
    while pending:
        key = by_base_name.get(pending.pop())
        if key is None or key in found:
            continue
        found[key] = full["syncObjects"][key]
        pending.extend(name for member in found[key]["members"].values() for name in structure_names(member))
    return dict(sorted(found.items()))


def extract(full: dict, selection: dict) -> dict:
    out = {key: full[key] for key in ("format", "formatVersion", "engineVersion", "componentBase") if key in full}
    out["components"] = {name: full["components"][name] for name in selection["components"]}
    out["nodes"] = {name: full["nodes"][name] for name in selection["nodes"]}
    wanted: set[str] = set(selection.get("types", []))
    entries = list(out["components"].values()) + list(out["nodes"].values())
    structures = referenced_structures(full, entries)
    if structures:
        out["syncObjects"] = structures
    for entry in entries + list(structures.values()):
        wanted |= referenced_types(entry)
    wanted |= referenced_types({"members": (full.get("componentBase") or {}).get("members", {})})
    # A type nested in a generic is keyed with its parameters, as `Slider.Direction<T>`.
    nested = {name for name in full["types"] if "." in name.split("<")[0] and name.split("<")[0] in wanted}
    out["types"] = {name: full["types"][name] for name in sorted(wanted | nested) if name in full["types"]}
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
    print(f"wrote {len(catalog['components'])} components, {len(catalog['nodes'])} nodes, {len(catalog.get('syncObjects', {}))} structures, "
          f"{len(catalog['types'])} types to {arguments.out}")


if __name__ == "__main__":
    main()
