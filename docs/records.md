# Records

Notes on how values are encoded in the records this library writes, where the engine's encoding has a rule the code alone does not explain.

## Strings that start with "@"

`DataTreeValue` stores a `Uri` as `"@"` followed by its text, which is how `SavedGraph.URLNodes` and the package importer find URLs. A string of two or more characters that starts with `"@"` is therefore saved with a second `"@"` (`DataTreeValue.PreprocessString`), so it is not read as a URL. `ValueEncoder` writes `"@x"` as `"@@x"` for that reason.
