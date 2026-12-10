### Performance

All figures below were measured in Unity `6000.5.11f1` on Windows 11 with `19` Job System worker threads (`Intel Core i7-12700K`, `20` hardware threads). Compiled IL2CPP and WebGL/Android release player builds typically outperform Editor runs because safety checks and Editor overhead are stripped.

### Section build throughput and greedy reduction

Each section build runs `BlockStorage.CopyNeighborhood` (`64 KB` at default `7` light levels), Burst `LightJob`, Burst `MeshJob`, and GPU upload (`Mesh.ApplyAndDisposeWritableMeshData` + `UploadMeshData(true)`). Per-build native working memory (`SectionBuild.MemoryBytesFor(7)`) is `295,964` bytes (`289.0 KB`, `int` queue supporting up to `15` light levels).

| Section scenario | Greedy vertices | Non-greedy vertices | Burst 1-thread (ms) | Burst 19 workers (ms) | Without Burst (ms) |
| --- | --- | --- | --- | --- | --- |
| Hills surface | `2,490` | `2,588` | `0.425` | `0.098` | `0.94` |
| Caves | `5,200` | `5,640` | `0.603` | `0.120` | `1.21` |
| Colored lamps | `176` | `2,096` | `0.343` | `0.076` | `0.74` |
| Checkerboard (worst case) | `49,152` | `49,152` | `2.335` | `0.599` | `5.52` |

1. On flat interior rooms (`Colored lamps`), watertight hybrid greedy meshing cuts vertex count by `91.6%` (`176` vs `2,096` vertices) with identical smooth lighting, ambient occlusion, and zero T-junction pinhole cracks.
2. Direct neighborhood slicing eliminates the intermediate `GatherJob` and `216 KB` staging array across all scenarios.

### Configurable light levels scaling (`LightLevelScaling`)

Measured on the `Caves` section (`CopyNeighborhood + LightJob + MeshJob + GPU upload`) as `Landscape.LightLevels` scales from `7` (default `32^3` box) to `15` (Minecraft-equivalent `48^3` box):

| Light levels | Box size | Native buffer (KB) | Burst 1-thread (ms) | Burst 19 workers (ms) |
| --- | --- | --- | --- | --- |
| `7` (default) | `32^3` | `289.0` | `0.502` | `0.107` |
| `11` | `40^3` | `564.1` | `0.916` | `0.173` |
| `15` (max) | `48^3` | `974.3` | `1.207` | `0.241` |

1. `SectionVertex` stays `12` bytes regardless of `LightLevels` (skylight is normalized into `UNorm8`), so GPU mesh VRAM, vertex count, and draw-call cost remain `0%` higher at `11` or `15` light levels.
2. `BlockRegistry.DarkestLightColor`, `BlockLighting.DarkestLightColor`, and `BlockRegistry.LightFalloff` execute purely as branchless ALU instructions in the shader with `0` extra mesh rebuilds and `0` CPU cost.

### Surface variation and sub-biome tinting (`SurfaceStyleMeshingOverhead`)

Measured on `Hills surface` comparing an unstyled baseline against full `RotateAndMirror` + `hasTexelOffset` + `4` variant slices + `brightnessJitter` + seeded `subBiomeTint` (`SectionVertex` remains `12 B`, `BlockStorage` adds `0 B`):

| Mode | Greedy vertices | Burst 1-thread (ms) | Burst 19 workers (ms) |
| --- | --- | --- | --- |
| Unstyled baseline | `2,490` | `0.428` | `0.091` |
| Varied + tinted | `2,490` | `0.425` | `0.092` |

1. Greedy meshing preserves `100%` of quad merging (`2,490` vs `2,490` vertices, `0.0%` VRAM growth) because `StyleIndex` packs into the 12th byte of `SectionVertex` and free bits `48..55` of `MeshJob.mergeKeys`.
2. Style metadata is fetched once per vertex (`_SurfaceStyleData`, `2 x N` `Point` LUT, `< 2 KB`), and disabling `IsTextureVariationEnabled` / `IsSubBiomeTintEnabled` (or global `BlockSurface` overrides, or registries with no styled blocks) strips `_BLOCK_VARIATION_ON` and `_BLOCK_TINT_ON` shader variants to `0` GPU ALU and `0` LUT texture fetches.

### 3D extruded item meshing (`ItemMeshWorkspace`)

Measured over `100` warm builds of a diagonal sword silhouette into a reusable `Mesh` (`ItemBuilds` benchmark):

| Item resolution | Solid pixels | Greedy vertices | Naive cube vertices | Vertex reduction | Burst build (ms) |
| --- | --- | --- | --- | --- | --- |
| `16 x 16` | `62` | `280` | `1,488` | `81.2%` | `0.006` |
| `32 x 32` | `230` | `664` | `5,520` | `88.0%` | `0.016` |
| `64 x 64` | `882` | `1,376` | `21,168` | `93.5%` | `0.048` |

1. Steady-state rebuilds through `ItemMeshWorkspace` allocate `0 B` on the managed heap (`ItemTests.WorkspaceSteadyStateRebuildAllocatesZeroManagedBytes`).
2. Opaque `ZWrite On` geometry eliminates alpha-clip discard overdraw on tile-based mobile GPUs (Android Adreno/Mali) and WebGL2, while `BlockyItem` shares one GPU-instanced material per atlas texture.

### Animated volumetric and flat sky clouds (`CloudMeshWorkspace`)

Measured over `100` cell-crossing rebuilds against the bundled `256 x 256` `CloudPattern.png` (`CloudBuilds` benchmark):

| Render mode | View radius (cells) | Span at `12 m` cell (m) | Vertices | Triangles | Burst rebuild (ms) |
| --- | --- | --- | --- | --- | --- |
| `Volumetric` | `16` | `384` | `624` | `312` | `0.030` |
| `Volumetric` | `24` | `576` | `1,424` | `712` | `0.057` |
| `Volumetric` | `32` | `768` | `1,936` | `968` | `0.096` |
| `Flat` | `16` | `384` | `120` | `60` | `0.012` |
| `Flat` | `24` | `576` | `292` | `146` | `0.020` |
| `Flat` | `32` | `768` | `400` | `200` | `0.033` |

1. During steady-state drifting between cell crossings (`~99%` of frames at `1.6 m/s` and `12 m` cells -> `1` rebuild every `7.5 s`), `CloudLayer.Step()` performs `0` mesh rebuilds and allocates `0 B` of managed memory (`CloudTests.CloudLayerRebuildsOnlyOnCellCrossingsAndAllocatesZeroBytesInSteadyState`).
2. All visible clouds render from a single `16`-byte-vertex mesh in `1` renderer draw sequence (`2` lightweight passes for depth prepass + alpha blend).

### Column generation

Each column holds `16 x 256 x 16` (`65,536`) blocks and runs `ClearBlocksJob -> NoiseTerrainJob -> ColumnSummaryJob` on a single Burst worker thread:

| Generator profile | Burst 1-thread (ms/column) |
| --- | --- |
| Hills only | `0.193` |
| Hills with 3D caves | `0.780` |

### Memory footprint at view radius 8

Endless hills without caves, `256` blocks tall, view radius `8` columns (`293` loaded columns, `509` mixed sections, `309` GPU meshes, `309` draw calls, `181.8k` triangles), streamed in `96 ms` across `19` worker threads:

| Memory pool | Active size (MB) | Notes |
| --- | --- | --- |
| Block storage | `4.12` | Uniform sections store a single `ushort` (`0 B` array); edited sections auto-compact back to uniform |
| GPU meshes | `5.20` | `12`-byte vertices, `16`-bit indices where fits, `0 B` CPU copy; `SectionPresenter.Hide()` frees VRAM immediately |
| Transient work buffers | `6.78` | Trimmed to `1` buffer per pool after `3 s` idle |
| Total active | `16.10` | Drops to `~9.9 MB` after `3 s` idle trimming |

### Play Mode streaming, WebGL, and Android budgets

1. Steady-state managed heap allocation is `0 B` per frame across `LandscapeStreamer` streaming ticks, `ItemMeshWorkspace` item rebuilds, and `CloudLayer` animated drift ticks.
2. Stationary frames skip `LandscapeStreamer` full-disk column scans via focus-cell and storage-revision guards plus squared-distance math (zero `math.sqrt` in column loops), lowering idle CPU and mobile battery draw on Android and WebGL.
3. `SectionBuildScheduler.BuildUrgent()` harvests only urgent edit sections (`<= 2` blocks from `SetBlock`) so player edits never stall on background streaming builds.
4. PhysX mesh collider cooking (`CookColliderJob`) runs inside `FrameBudgetMilliseconds` in `LateUpdate` on single-threaded WebGL; `ColliderMode.Boxes` avoids mesh cooking entirely.

### Reproducing benchmarks

1. Add `com.reromanlee.blockymesher` to `testables` in `Packages/manifest.json` (already configured in `UnityProject/Packages/manifest.json`).
2. Run the `[Category("Benchmark")]` tests in Unity Test Runner (`Benchmarks.SectionBuilds`, `Benchmarks.LightLevelScaling`, `Benchmarks.SurfaceStyleMeshingOverhead`, `Benchmarks.ColumnGeneration`, `Benchmarks.MemoryAtViewRadius8`, `Benchmarks.ItemBuilds`, `Benchmarks.CloudBuilds` in EditMode, and `FrameBenchmarks.StreamingFrameCost` in PlayMode).
3. Attach `LandscapeMetricsOverlay` in player builds (including WebGL and Android) to inspect live FPS, main-thread milliseconds, section/column throughput, draw calls, and per-pool memory.
