### Architecture

`BlockyMesher` `2.0.0` organizes `UnityPackage/Runtime/` as a strict downward `CompositeHierarchy` inside a single runtime assembly (`reromanlee.BlockyMesher.asmdef`): shared zero-dependency sinks (`Common/`, `Contracts/`) sit beneath five isolated domain branches (`Blocks/`, `Storage/`, `Meshing/`, `Rendering/`, `Generation/`), which root orchestrators (`Landscape`, `LandscapeStreamer`, `SectionBuildScheduler`, `LandscapeMetricsOverlay`) wire together without sibling-to-sibling or upward dependencies.

### Runtime module hierarchy

1. `Common/` (`Coordinates/`, `Compression/`, `Lifecycle/`): grid indexing (`SectionGrid`, `NeighborhoodGrid`, `FaceDirection`, `FaceFrame`), bit-packed palette codec (`BlockPaletteCodec`, `Crc32Checksum`), and lifecycle utilities (`UnityMainThread`, `UnityObjectLifecycle`, `FrameBudgetClock`, `ThroughputMeter`).
2. `Contracts/`: behavior-free data structures, enums, and decoupling interfaces (`BlockFlags`, `RenderPass`, `ColliderMode`, `BlockDescriptor`, `FaceTextureIndices`, `BlockDefinition`, `BlockHit`, `BlockEditResult`, `ColumnContext`, `BuildSettings`, `LandscapeMetrics`, `ISectionBuildPolicy`, `IMetricsContributor`, `ILandscapeMetricsSource`).
3. `Blocks/`: `BlockLookupTable` (flat native `BlockDescriptor`, `byte` `FaceTextureLayers`, and `Color32` light palette arrays) and `BlockRegistry` (validation, `WrapMode.Repeat` checks, and shared render-pass material cache with `GraphicsDeviceType.Null` guards).
4. `Storage/`: `SectionBlocks` (`8 KB` pooled arrays or uniform `ushort` ID), `BlockColumn` (sections + `512 B` `SkyStartY` heightmap), `ColumnSummaryJobs`, `BlockStorage` (bounded idle-trimmed pools and direct `64 KB` `CopyNeighborhood`), `EditJournal` (`"BMED"` `v2` framed binary diffs with CRC-32 and atomic rollback), and `BlockPattern`.
5. `Meshing/`: `SectionVertex` (`12` bytes), `LightConnectionTable` (`8` `ulong` words), `LightJob`, `MeshJob`, `CollisionJobs`, `SectionBuild` (`230,428` bytes total native working memory), and `SectionObject`.
6. `Rendering/`: `BlockLighting` (`SubsystemRegistration` and Editor-load reset), `CrackOverlay`, dual-RP HLSL shaders (`BlockShader.shader`, `CrackShader.shader`), and baked `Texture2DArray` assets.
7. `Generation/`: deterministic Burst column generators (`GenerationStep`, `TerrainGenerator`, `NoiseTerrainStep`).
8. Root orchestrators: `Landscape` (`DefaultExecutionOrder(-10)`), `LandscapeStreamer` (`DefaultExecutionOrder(-20)` implementing `ISectionBuildPolicy` and `IMetricsContributor`), `SectionBuildScheduler`, and `LandscapeMetricsOverlay`.

### Section build and meshing pipeline

Every dirty `16 x 16 x 16` section runs an isolated chain of single-threaded Burst jobs so chains execute in parallel across Job System workers without parallel writers (avoiding multithreaded WebGL parallel-writer corruption) and degrade deterministically onto the main thread when `JobsUtility.JobWorkerCount == 0`.

![BlockyMesher meshing pipeline](Assets/meshing-pipeline.svg)

1. Direct neighborhood copy (`BlockStorage.CopyNeighborhood`): copies only the overlapping `32 x 32 x 32` region (`64 KB`, the section plus an `8`-block light border) and `32 x 32` skylight start heights (`1 KB`) from up to `27` surrounding sections straight into `SectionBuild`'s native buffers. Once copied, the main thread can continue mutating storage concurrently.
2. Recomputed light propagation (`LightJob`): computes skylight and up to `16` distinct block light colors (`0..7` attenuation, brightest-first BFS per level) across the `32 x 32 x 32` neighborhood. Nothing is stored persistently between rebuilds.
3. Lossless hybrid greedy meshing (`MeshJob`): visits exposed faces per axis slice (`X`, `Y`, `Z`). Smooth corner light averages up to `4` reachable neighbors gated by `LightConnectionTable` (`64`-case precomputed connectivity mask), splitting quads along the flatter lighting diagonal. When `BuildSettings.IsGreedyMeshingEnabled` is enabled, coplanar faces with `Occlusion == 0`, matching render pass, matching texture layer, and uniform four-corner sky and block light merge into maximal rectangles. Occluded faces (`Occlusion != 0`) and gradient faces remain `1 x 1` quads, guaranteeing bit-exact visual equivalence with non-greedy meshing.
4. Collider jobs (`CollisionMeshJob`, `CookColliderJob`, `BoxMergeJob`): `ColliderMode.Mesh` builds `16`-bit slice bitmasks and merges coplanar collidable faces into a collision mesh cooked in `CookColliderJob` inside `LateUpdate` budget; `ColliderMode.Boxes` merges solid volumes into minimal `BoxCollider` AABBs with pooled component caps.
5. Zero-copy GPU presentation (`SectionBuild.Apply` and `SectionObject`): writes directly into `Mesh.MeshData` with `16`-bit indices when `vertexCount <= 65535`, computes tight section `Bounds` inside `MeshJob`, skips `GameObject.name` formatting in player builds, caches `lastPassMask` to avoid redundant `sharedMaterials` assignment, and calls `UploadMeshData(true)` to release the CPU mesh copy.

### Streaming, frame budget, and visual outputs

`LandscapeStreamer` maintains endless hills and caves by scheduling `ClearBlocksJob -> GenerationSteps -> ColumnSummaryJob` per column nearest-first and camera-forward within the shared `FrameBudgetClock`, replaying `EditJournal` entries onto newly generated columns before allowing section builds once all `8` neighbor columns exist.

![Endless terrain with hills and caves](Assets/terrain.jpg)

`SectionBuildScheduler` tracks dirty sections in a binary min-heap keyed by squared distance to focus, schedules up to `MaxConcurrentBuilds` concurrent chains, and isolates urgent player edits (`SetBlock` within `2` blocks) so `BuildUrgent()` completes only urgent sections without blocking on background streaming jobs.

![Red and blue lamps illuminating an interior room](Assets/colored-light.jpg)

Each `BlockRegistry` supports up to `16` distinct block light colors (`3`-bit level plus `4`-bit palette index packed per voxel in `LightJob`) blended per channel against `vertexSky * _BlockySkyColor`, allowing continuous day/night transitions via `BlockLighting.SkyColor` with `0` mesh rebuilds.

![Prebaked ambient occlusion shadows along block corners](Assets/ambient-occlusion.jpg)

`AmbientOcclusionBaker` precomputes `256` `16 x 16` tiles covering every `8`-neighbor solid mask into `BlockOcclusion.png`. In `BlockShader.shader`, `UnpackVertex` decodes `CornerAndFace` (`corner` bits `0..1`, `faceIndex` bits `2..4`, `isGreedy` bit `5`), projects tiling UVs for greedy quads (`WrapMode.Repeat`) or `0..1` UVs for `1 x 1` AO quads, and bypasses `SAMPLE_TEXTURE2D_ARRAY(_Occlusion, ...)` entirely whenever `Occlusion == 0`.

![Standalone raft floating on water with merged box colliders](Assets/raft.jpg)

Standalone landscapes such as the bundled `Raft` sample run without `LandscapeStreamer`, attaching `ColliderMode.Boxes` to a `Rigidbody` so edits dynamically reshape the vessel's collision boxes and buoyancy in real time.

### Dual render pipeline shaders and headless safety

1. `BlockShader.shader` and `CrackShader.shader` target `#pragma target 3.5` with `#pragma require 2darray` (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12).
2. SubShader 1 declares `PackageRequirements { "com.unity.render-pipelines.universal": "14.0.0" }` with `UniversalForward` (and `DepthOnly` on `BlockShader`) using SRP-Batcher `UnityPerMaterial` constant buffers and URP fog.
3. SubShader 2 compiles unconditionally against `UnityCG.cginc` for Built-in Render Pipeline projects with identical packed vertex decoding, greedy UV projection, `_OcclusionStrength`, `_DirectionalShading`, `_MinimumLight`, `_Cutoff`, and `_BlockySkyColor` behavior.
4. When `SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null`, `BlockRegistry`, `SectionObject`, `CrackOverlay`, and `BlockLighting` bypass GPU material, shader-global, and `MeshRenderer` allocation so dedicated servers and headless CI tests execute storage, generation, raycasting, and physics without graphics errors.

### Memory model and pooling bounds

| Structure | Representation | Pool and trim policy |
| --- | --- | --- |
| Uniform section (air or solid) | Single `ushort` ID (`0` array allocated) | None |
| Mixed section | `16 x 16 x 16` `ushort` array (`8,192 B`) | Pooled up to `BlockStorage` cap; trimmed after idle |
| Column skylight heights | `16 x 16` `ushort` array (`512 B`) | Pooled with `BlockColumn`; trimmed after idle |
| `SectionBuild` work buffers | `230,428 B` (`64 KB` blocks, `64 KB` light, scratch) | Pooled across workers; trimmed to `1` after `3 s` idle |
| `SectionObject` pool | Pooled child `GameObject` + `MeshFilter`/`MeshRenderer` | Capped at `64` idle objects; trimmed to `16` after `3 s` idle |
| `SectionVertex` | `12 B` (`UNorm8x4` x `3`), GPU-only after upload | `0 B` CPU copy post `UploadMeshData(true)` |
| `EditJournal` (`v2`) | Sparse `Dictionary<ushort, ushort>` (`<= 128` edits) or bit-packed copy | Framed `"BMED"` + version + CRC-32; atomic rollback on load |
