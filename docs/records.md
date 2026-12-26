# Records

Notes on how values are encoded in the records this library writes, where the engine's encoding has a rule the code alone does not explain.

## Strings that start with "@"

`DataTreeValue` stores a `Uri` as `"@"` followed by its text, which is how `SavedGraph.URLNodes` and the package importer find URLs. A string of two or more characters that starts with `"@"` is therefore saved with a second `"@"` (`DataTreeValue.PreprocessString`), so it is not read as a URL. `ValueEncoder` writes `"@x"` as `"@@x"` for that reason.

## Numbers

A number is saved as written, or the write is refused naming where it was written. None is clamped or turned into zero.

- `long` and `ulong` are saved exactly. A `ulong` is saved as the `long` with the same bits, which the engine casts back.
- A `float` rounds to the nearest float. A number beyond its range, or a non-zero one that would round to zero, is refused, as is a number too large for a `double`. Negative zero keeps its sign.
- `decimal` values are not saved.
- A glTF file's numbers are held to the float range and refused by their JSON path. `extras` and accessor `min` and `max` are not read.
