### Performance

All figures below were measured in the Unity `6000.5.11f1` Editor on Windows 11 with `19` Job System worker threads (`Intel Core i7-12700K`, `20` hardware threads). Compiled player builds typically outperform Editor runs because safety checks and Editor overhead are stripped.

### Section build throughput and greedy reduction

Each section build runs `BlockStorage.CopyNeighborhood` (`64 KB`), Burst `LightJob`, Burst `MeshJob`, and GPU upload (`Mesh.ApplyAndDisposeWritableMeshData` + `UploadMeshData(true)`). Per-build native working memory (`SectionBuild.MemoryBytes`) is `230,428` bytes (`225 KB`, down `49.5%` from `456,300` bytes in `1.0.0`).

| Section scenario | Greedy vertices | Non-greedy vertices | Burst 1-thread (ms) | Burst 19 workers (ms) | Without Burst (ms) |
| --- | --- | --- | --- | --- | --- |
| Hills surface | `2,416` | `2,588` | `0.427` | `0.087` | `0.94` |
| Caves | `5,064` | `5,640` | `0.503` | `0.100` | `1.14` |
| Colored lamps | `56` | `2,096` | `0.338` | `0.078` | `0.79` |
| Checkerboard (worst case) | `49,152` | `49,152` | `1.371` | `0.206` | `4.17` |

1. On flat interior rooms (`Colored lamps`), lossless hybrid greedy meshing cuts vertex count by `97.3%` (`56` vs `2,096` vertices) with identical smooth lighting and ambient occlusion.
2. On worst-case `Checkerboard` geometry (zero mergeable faces), direct `64 KB` neighborhood copying and fixed-point color math reduce parallel build time from `0.64 ms` (`1.0.0`) to `0.206 ms` (`3.1x` faster) and single-threaded Burst time from `1.73 ms` to `1.371 ms`.

### Column generation

Each column holds `16 x 256 x 16` (`65,536`) blocks and runs `ClearBlocksJob -> NoiseTerrainJob -> ColumnSummaryJob` on a single Burst worker thread.

| Generator profile | Burst 1-thread (ms/column) |
| --- | --- |
| Hills only | `0.194` |
| Hills with 3D caves | `0.742` |

### Memory footprint at view radius 8

Endless hills without caves, `256` blocks tall, view radius `8` columns (`293` loaded columns, `509` mixed sections, `309` GPU meshes, `309` draw calls, `181.8k` triangles), streamed in `128 ms` across `19` worker threads:

| Memory pool | Active size (MB) | Notes |
| --- | --- | --- |
| Block storage | `4.12` | Uniform sections store a single `ushort` (`0 B` array); mixed sections pool `8 KB` arrays |
| GPU meshes | `5.20` | `12`-byte vertices, `16`-bit indices where fits, `0 B` CPU mesh copy after upload |
| Transient work buffers | `6.78` | Down `38.4%` from `11.0 MB` in `1.0.0`; trimmed to `1` buffer per pool after `3 s` idle |
| Total active | `16.10` | Drops to `~9.9 MB` after `3 s` idle trimming |

### Play Mode streaming frame budget and WebGL parity

Measured in Play Mode at view radius `6`, `256` blocks tall, `4.0 ms` main-thread frame budget, flying continuously at `20` blocks/s. Times report the package's main-thread execution per frame (`Landscape.Clock`).

| Threading mode | First view load | Load peak frame (ms) | Flying average (ms/frame) | Flying peak (ms/frame) |
| --- | --- | --- | --- | --- |
| `19` worker threads | `19` frames (`0.05 s`) | `4.04` | `0.06` | `1.61` |
| `0` worker threads (WebGL single-threaded) | `41` frames (`0.19 s`) | `4.58` | `0.06` | `4.18` |

1. Steady-state managed heap allocation is `0 B` per frame, verified by `SteadyStateStreamingTickAllocatesZeroManagedBytes` using `GC.GetAllocatedBytesForCurrentThread()`.
2. `SectionBuildScheduler.BuildUrgent()` harvests only urgent edit sections (`<= 2` blocks from `SetBlock`) so player edits never stall on background streaming builds.
3. PhysX mesh collider cooking (`CookColliderJob`) runs on the main thread when `JobsUtility.JobWorkerCount == 0` and obeys `FrameBudgetMilliseconds` in `LateUpdate`.
4. `BlockStorage`, `SectionBuildScheduler`, and `LandscapeStreamer` cap idle pooled arrays, `SectionObject`s (`64` max, trimmed to `16` idle), and work buffers (trimmed after `3 s` idle), with explicit `MaxConcurrentBuilds` and `MaxConcurrentGenerations` ceilings for mobile browsers.

### Reproducing benchmarks

1. Add `com.reromanlee.blockymesher` to `testables` in `Packages/manifest.json` (already configured in `UnityProject/Packages/manifest.json`).
2. Run the `[Category("Benchmark")]` tests in Unity Test Runner (`Benchmarks.SectionBuilds`, `Benchmarks.ColumnGeneration`, `Benchmarks.MemoryAtViewRadius8` in EditMode, and `FrameBenchmarks.StreamingFrameCost` in PlayMode).
3. Attach `LandscapeMetricsOverlay` in player builds (including mobile WebGL) to inspect live FPS, main-thread milliseconds, section/column throughput, draw calls, and per-pool memory.
