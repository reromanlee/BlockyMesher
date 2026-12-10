### Architecture

`BlockyMesher` `3.2.0` organizes `UnityPackage/Runtime/` as a strict downward `CompositeHierarchy` inside a single runtime assembly (`reromanlee.BlockyMesher.asmdef`): zero-dependency sinks (`Common/`, `Contracts/`) sit beneath seven isolated domain branches (`Blocks/`, `Storage/`, `Meshing/`, `Rendering/`, `Generation/`, `Items/`, `Clouds/`), which root orchestrators (`Landscape`, `LandscapeStreamer`, `SectionBuildScheduler`, `LandscapeMetricsOverlay`, `BlockyItem`, `CloudLayer`) compose with zero sibling-to-sibling or upward dependencies.

### Runtime module hierarchy

1. `Common/` (`Coordinates/`, `Compression/`, `Lifecycle/`): grid indexing (`SectionGrid`, `NeighborhoodGrid`, `FaceDirection`, `FaceFrame`), bit-packed palette codec (`BlockPaletteCodec`, `Crc32Checksum`), and lifecycle utilities (`UnityMainThread`, `UnityObjectLifecycle`, `FrameBudgetClock`, `ThroughputMeter`).
2. `Contracts/`: behavior-free data structures, enums, and decoupling interfaces (`BlockFlags`, `BlockFaceMask`, `BlockVariationMode`, `BlockTextureVariation`, `BlockSubBiomeTint`, `RenderPass`, `ColliderMode`, `BlockDescriptor`, `FaceTextureIndices`, `BlockDefinition`, `BlockHit`, `BlockEditResult`, `ColumnContext`, `BuildSettings`, `LandscapeMetrics`, `ItemBuildSettings`, `CloudRenderMode`, `CloudSettings`, `ISectionBuildPolicy`, `IMetricsContributor`, `ILandscapeMetricsSource`).
3. `Blocks/`: `BlockLookupTable` (flat native `BlockDescriptor`, `byte` `FaceTextureLayers`, `byte` `FaceSurfaceStyles`, and `Color32` light palette arrays) and `BlockRegistry` (validation including multi-tile slice and `255`-style ceilings, `WrapMode.Repeat` checks, deduplicated `_SurfaceStyleData` `2 x N` `Point` and `_TintGradients` `64 x M` `Bilinear` LUT baking, `_BLOCK_VARIATION_ON`/`_BLOCK_TINT_ON` keyword control, public shader knobs `OcclusionStrength`/`DirectionalShading`/`MinimumLight`/`DarkestLightColor`/`LightFalloff`/`AlphaCutoff`/`IsTextureVariationEnabled`/`IsSubBiomeTintEnabled`/`WorldSeed`, `ApplyMaterialSettings()`, and `GetMaterial(RenderPass)` with `GraphicsDeviceType.Null` guards).
4. `Storage/`: `SectionBlocks` (`8 KB` pooled arrays or uniform `ushort` ID), `BlockColumn` (sections + `512 B` `SkyStartY` heightmap), `ColumnSummaryJobs`, `BlockStorage` (bounded idle-trimmed pools, automatic `TryCompact` back to uniform on edits, and parameterized `NeighborhoodLayout` `CopyNeighborhood`), `EditJournal` (`"BMED"` `v2` framed binary diffs with CRC-32 and atomic rollback), and `BlockPattern`.
5. `Meshing/`: `SectionVertex` (`12` bytes with `StyleIndex` packed in the 12th byte), `LightJob`, `MeshJob` (4-neighbor front-plane smooth corner averaging with emitter self-illumination and 8-bit `normalizedSky` + `StyleIndex` packed into `mergeKeys` so greedy merging stays `100%` intact), `CollisionJobs`, `SectionBuild` (dynamically sized per `NeighborhoodLayout`, `295,964` bytes at default `7` light levels), and `SectionPresenter` (immediate non-readable GPU `Mesh` disposal on `Hide()`, plus lazy `_SectionOrigin` `MaterialPropertyBlock` only for non-identity moving landscapes).
6. `Rendering/`: `BlockLighting` (`_BlockySkyColor`, `_BlockyDarkestLightColor`), `BlockSurface` (`_BlockyWorldSeed`, global quality overrides `TextureVariationOverride`/`SubBiomeTintOverride`, `SubsystemRegistration` and Editor-load resets), `CrackOverlay`, dual-RP HLSL shaders (`BlockShader.shader` with uniform pre-branch `ddx`/`ddy` `SampleGrad` variation, vertex LOD-`0` style lookup, fragment LOD-`0` `_TintGradients` and `_Occlusion` sampling, URP `DepthOnly` cutout variation parity, and branchless `_LightFalloff`, plus `CrackShader.shader`), and baked `Texture2DArray` assets.
7. `Generation/`: deterministic Burst column generators (`GenerationStep`, `TerrainGenerator`, `NoiseTerrainStep`).
8. `Items/`: Burst greedy pixel-extrusion pipeline (`ItemVertex` `32 B`, `ItemMeshJob`, `ItemMeshWorkspace`, `ItemMeshBuilder`) and dual-RP GPU-instanced `ItemShader.shader` reading `_BlockySkyColor` directly in HLSL.
9. `Clouds/`: infinite cell-snapped Burst cloud pipeline (`CloudVertex` `16 B`, `CloudPatternMask`, `CloudMeshJob`, `CloudMeshWorkspace`), bundled seamless `256x256` `CloudPattern.png`, and dual-RP two-pass `CloudShader.shader` reading `_BlockySkyColor` directly in HLSL.
10. Root orchestrators: `Landscape` (`DefaultExecutionOrder(-10)` exposing `BlockChanged`, `AreaChanged`, `TryGetSurfaceY`, and filtered `Raycast`), `LandscapeStreamer` (`DefaultExecutionOrder(-20)` exposing `ColumnLoaded`, `ColumnUnloading`, and stationary-frame scan skip), `SectionBuildScheduler`, `LandscapeMetricsOverlay`, `BlockyItem`, and `CloudLayer`.

### Section build and meshing pipeline

Every dirty `16 x 16 x 16` section runs an isolated chain of single-threaded Burst jobs so chains execute in parallel across Job System workers without parallel writers (avoiding multithreaded WebGL parallel-writer corruption) and degrade deterministically onto the main thread when `JobsUtility.JobWorkerCount == 0`.

![BlockyMesher meshing pipeline](Assets/meshing-pipeline.svg)

1. Direct neighborhood copy (`BlockStorage.CopyNeighborhood`): copies only the active `NeighborhoodLayout` volume (`(16 + 2 * (LightLevels + 1))^3`, `32^3` / `64 KB` at default `7` levels up to `48^3` at `15` levels) and skylight start heights from up to `27` surrounding sections straight into `SectionBuild`'s native buffers. Once copied, the main thread can continue mutating storage concurrently.
2. Recomputed light propagation (`LightJob`): computes skylight and up to `16` distinct block light colors (`0..LightLevels` up to `15`, packed into 4-bit level + 4-bit palette index per voxel, brightest-first BFS per level) across the neighborhood. Nothing is stored persistently between rebuilds.
3. Watertight hybrid greedy meshing (`MeshJob`): visits exposed faces per axis slice (`X`, `Y`, `Z`). Smooth corner light averages up to `4` light-passing cells in the face's front tangent plane (blocking diagonal leaks across two non-passing neighbors) into full `0..255` `UNorm8` precision while preserving full emission on light-emitting faces, splitting quads along the flatter lighting diagonal. When `BuildSettings.IsGreedyMeshingEnabled` is enabled, coplanar faces with `Occlusion == 0`, matching render pass, matching texture layer, and uniform four-corner sky and block light merge into maximal rectangles. Occluded faces (`Occlusion != 0`) and gradient faces remain `1 x 1` quads, and a second pass stitches perimeter T-junction vertices (using a `616 B` `17^3` vertex bitmask plus neighbor-section boundary checks) so zero sky-color pinhole cracks appear within or across section boundaries.
4. Collider jobs (`CollisionMeshJob`, `CookColliderJob`, `BoxMergeJob`): `ColliderMode.Mesh` builds `16`-bit slice bitmasks and merges coplanar collidable faces into a collision mesh cooked in `CookColliderJob` inside `LateUpdate` budget; `ColliderMode.Boxes` merges solid volumes into minimal `BoxCollider` AABBs with pooled component caps.
5. Zero-copy GPU presentation (`SectionBuild.Apply` and `SectionPresenter`): writes directly into `Mesh.MeshData` with `16`-bit indices when `vertexCount <= 65535`, computes tight section `Bounds` inside `MeshJob`, skips `GameObject.name` formatting in player builds, caches `lastPassMask` to avoid redundant `sharedMaterials` assignment, calls `UploadMeshData(true)` to release the CPU mesh copy, and destroys non-readable meshes immediately inside `SectionPresenter.Hide()` to reclaim VRAM.

### 3D extruded item and volumetric cloud pipelines

1. 3D item meshing (`ItemMeshJob` + `ItemMeshWorkspace` + `BlockyItem`): thresholds `Texture2D`, `Sprite.textureRect`, or `ReadOnlySpan<Color32>` / `NativeArray<Color32>` pixels into a binary solid mask inside Burst, greedily merges maximal opaque rectangles on both front (`-Z`) and back (`+Z`) faces, merges collinear exposed perimeter edges along `+X`, `-X`, `+Y`, and `-Y` into continuous strips sampled at exact texel centers, and outputs a `1.0 x 1.0 x (1.0 / max(W, H))` (aspect-preserved by default) opaque mesh with `0` alpha-clip overdraw. `BlockyItem` caches one GPU-instanced material per `(Texture2D, Shader)` pair and drives per-item tint and cave/sky lighting through `MaterialPropertyBlock`.
2. Volumetric sky clouds (`CloudMeshJob` + `CloudMeshWorkspace` + `CloudLayer`): samples `CloudPatternMask` with positive modulo across a circular `ViewRadiusCells` window centered on the snapped integer cell `(floor((focusX - driftX) / cellSize), floor((focusZ - driftZ) / cellSize))`. In `Volumetric` mode, `CloudMeshJob` emits greedy-merged top and bottom rectangles plus merged exposed side strips into `16`-byte `CloudVertex` buffers; in `Flat` mode, it emits a single greedy plane. Every frame, `CloudLayer` advances `DriftOffsetMeters` modulo pattern world span (`0` float precision loss), updates `transform.position` and `_CloudFadeParams` with `0 B` managed allocations, and triggers a `< 0.1 ms` Burst rebuild only when crossing a cell boundary.

![3D extruded pixel items and volumetric clouds](Assets/items.jpg)

### Streaming, lighting, and visual outputs

`LandscapeStreamer` maintains endless hills and caves by scheduling `ClearBlocksJob -> GenerationSteps -> ColumnSummaryJob` per column nearest-first and camera-forward within `FrameBudgetClock`, skipping full-disk rescans on stationary frames (`0 B` GC, squared-distance comparisons), replaying `EditJournal` entries onto newly generated columns, and invoking `ColumnLoaded` and `ColumnUnloading` hooks.

![Endless terrain with hills, caves, and volumetric sky clouds](Assets/terrain.jpg)

`SectionBuildScheduler` tracks dirty sections in a binary min-heap keyed by squared distance to focus, isolates urgent player edits (`SetBlock` within `2` blocks) so `BuildUrgent()` never stalls on background streaming, and triggers `BlockStorage.TryCompact` when edited mixed sections return to uniform.

![Red and blue lamps illuminating an interior room](Assets/colored-light.jpg)

Each `BlockRegistry` supports up to `16` distinct block light colors (`4`-bit level `0..15` plus `4`-bit palette index packed per voxel in `LightJob`) blended per channel against normalized `SectionVertex.Sky * _BlockySkyColor`, shaped by color-space-consistent convex `_LightFalloff` (`pow(t, 1 + 2 * _LightFalloff)` across Gamma and Linear projects), and smoothly blended above `_BlockyDarkestLightColor` (when alpha > `0`) or `max(_DarkestLightColor, _MinimumLight)` without hard floor clipping. Updating `BlockLighting.SkyColor` or `BlockLighting.DarkestLightColor` updates terrain (`BlockShader`), 3D items (`ItemShader`), and sky clouds (`CloudShader`) together with `0` mesh rebuilds and `0` C# cross-branch coupling.

![Prebaked ambient occlusion shadows along block corners](Assets/ambient-occlusion.jpg)

`AmbientOcclusionBaker` precomputes `256` `16 x 16` tiles covering every `8`-neighbor solid mask into mipmap-free `BlockOcclusion.png`. In `BlockShader.shader`, `UnpackVertex` decodes `CornerAndFace` (`corner` bits `0..1`, `faceIndex` bits `2..4`, `isGreedy` bit `5`), projects tiling UVs for greedy quads (`WrapMode.Repeat`) or `0..1` UVs for `1 x 1` AO quads, and samples `_Occlusion` at explicit mip `0` (`SAMPLE_TEXTURE2D_ARRAY_LOD` / `UNITY_SAMPLE_TEX2DARRAY_LOD`) inside the `Occlusion > 0` branch to prevent mobile GLES3 and WebGL2 non-uniform derivative hazards.

![Standalone raft floating on water with merged box colliders](Assets/raft.jpg)

### Dual render pipeline shaders and headless safety

1. `BlockShader.shader`, `CrackShader.shader`, `ItemShader.shader`, and `CloudShader.shader` target `#pragma target 3.5` (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12).
2. Each shader ships a `UniversalPipeline` SRP-Batcher `SubShader` (`PackageRequirements` for URP `14.0.0+`) plus an automatic Built-in Render Pipeline fallback `SubShader` using `UnityCG.cginc`.
3. `CloudShader.shader` renders in two passes on both pipelines: Pass 1 (`SRPDefaultUnlit` in URP, `ColorMask 0`, `ZWrite On`, `Cull Off`) writes nearest cloud depth while discarding faded horizon fragments; Pass 2 (`UniversalForward` in URP, `ZWrite Off`, `ZTest LEqual`, `Cull Off`, `Blend SrcAlpha OneMinusSrcAlpha`) shades only the closest cloud surface per pixel with zero internal double-blending whether viewed from below, inside, or above.
4. When `SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null`, `BlockRegistry`, `SectionPresenter`, `CrackOverlay`, `BlockLighting`, `BlockyItem`, and `CloudLayer` bypass GPU material and shader-global allocation so dedicated servers and headless CI execute storage, generation, meshing, raycasting, and physics without graphics errors.

### Memory model and pooling bounds

| Structure | Representation | Pool and trim policy |
| --- | --- | --- |
| Uniform section (air or solid) | Single `ushort` ID (`0` array allocated) | Auto-compacted when edits restore uniformity |
| Mixed section | `16 x 16 x 16` `ushort` array (`8,192 B`) | Pooled up to `BlockStorage` cap; trimmed after idle |
| Column skylight heights | `16 x 16` `ushort` array (`512 B`) | Pooled with `BlockColumn`; trimmed after idle |
| `SectionBuild` work buffers | `295,964 B` (`7` levels) to `997,660 B` (`15` levels) | Dynamically resized per `NeighborhoodLayout`; trimmed to `1` after `3 s` idle |
| `SectionPresenter` pool | Pooled child `GameObject` + `MeshFilter`/`MeshRenderer` | `Hide()` destroys non-readable `Mesh` immediately; `64` cap, `16` idle |
| `SectionVertex` | `12 B` (`UNorm8x4` x `3`), GPU-only after upload | `0 B` CPU copy post `UploadMeshData(true)` |
| `ItemVertex` / `ItemMeshWorkspace` | `32 B` (`Position`, `Normal`, `Uv`) + persistent scratch | Shared instanced material per `(Texture2D, Shader)`; `0 B` rebuilds |
| `CloudVertex` / `CloudMeshWorkspace` | `16 B` (`Position`, `FaceShade`, `FaceIndex`) + 1 mesh | `0 B` per-frame translation; rebuilds only on cell crossings |
| `EditJournal` (`v2`) | Sparse `Dictionary<ushort, ushort>` (`<= 128`) or bit-packed | Framed `"BMED"` + version + CRC-32; atomic rollback on load |
