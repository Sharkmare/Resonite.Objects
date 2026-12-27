# Records

Notes on how values are encoded in the records this library writes, where the engine's encoding has a rule the code alone does not explain.

## Strings that start with "@"

`DataTreeValue` stores a `Uri` as `"@"` followed by its text, which is how `SavedGraph.URLNodes` and the package importer find URLs. A string of two or more characters that starts with `"@"` is therefore saved with a second `"@"` (`DataTreeValue.PreprocessString`), so it is not read as a URL. `ValueEncoder` writes `"@x"` as `"@@x"` for that reason.

## Numbers

A number is saved as written, or the write is refused naming where it was written. None is clamped.

- `long` and `ulong` are saved exactly. A `ulong` is saved as the `long` with the same bits, which the engine casts back.
- A `float` rounds to the nearest float, a tiny number to zero. A number past the range of a float, or too large for a `double`, is refused. Negative zero keeps its sign: Resonite Code writes it `-0.0`, and `-0` is zero.
- `decimal` values are not saved.
- A number the glTF writer reads is refused when past the range of a float, naming its node, material or light. Numbers it does not read are not checked.
- Dividing by a number that rounds to zero, or ending a light at intensity 0 by normalizing, is refused.
