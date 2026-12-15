# Hands

Details of the finger contact measure and the posed-hands input, which the comments in `dotnet/src/Resonite.Objects/Hands` name rather than repeat. [ARCHITECTURE.md](../ARCHITECTURE.md) says how the fitter is proven.

## FingerContact

`Depth` is the finger's deepest vertex inside the hand and arm skin, where inside means a generalized winding number of at least one half. `DepthInto` is the finger that owns the nearest skin, or null when it is the palm. `TipTriangles` counts the tip triangles that cross the palm.

## PosedHands arrays

`PosedHands.Write` writes an `.npz` with these arrays. A per-vertex index is -1 where the vertex is in no such set.

| Array | Shape | Holds |
|---|---|---|
| `steps` | step | the curl value each step is posed at |
| `positions` | step, vertex, 3 | the posed vertex positions |
| `triangles` | triangle, 3 | the skin's vertex indices |
| `region` | vertex | for palm and fingertip vertices, an index into `regions` |
| `regions` | JSON | one `{side, part}` per region, part `palm` or a finger name |
| `moving` | vertex | for a finger's vertices, the region of the finger that moves them |
| `measured` | vertex | for a finger's measured vertices, that finger's region |
| `arm` | vertex | for arm vertices, an index into `hand_sides` |
| `hand_sides` | JSON | the side of each hand |
| `hand_frames` | step, hand, 4, 4 | each hand's frame matrix per step |

`moving`, `measured`, `arm` and `hand_sides` are written together or not at all, and `hand_frames` only when the frames were recorded.
