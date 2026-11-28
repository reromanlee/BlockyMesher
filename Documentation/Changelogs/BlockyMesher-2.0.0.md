### What's new

1. Broadened engine and render-pipeline compatibility to Unity `2022.3` LTS through Unity `6+`, removing the hard Universal Render Pipeline package dependency and adding dual SubShaders (`UniversalPipeline` SRP-Batcher and Built-in Render Pipeline fallback) in `BlockShader.shader` and `CrackShader.shader`.
2. Added lossless hybrid greedy meshing (`Landscape.IsGreedyMeshingEnabled`) inside the existing `12`-byte `SectionVertex` by packing corner index (`2` bits), face direction (`3` bits), and greedy flag (`1` bit) into `CornerAndFace`, merging unoccluded uniformly lit coplanar faces without altering per-corner lighting or ambient occlusion.
3. Replaced the `216 KB` 27-section neighborhood copy and `GatherJob` with direct `64 KB` 32x32x32 slice copying in `BlockStorage.CopyNeighborhood`, reducing per-build native working memory (`SectionBuild.MemoryBytes`) by `49.5%` (`230,428` bytes vs `456,300` bytes).
4. Upgraded `EditJournal` binary persistence to framed format `v2` (`"BMED"` magic, version, CRC-32 integrity check, strict section/palette/bit-width bounds validation, zero-copy `SaveTo(Stream)`, and atomic stage-then-swap rollback on corrupt payloads).
5. Restructured `UnityPackage/Runtime/` into a strict downward hierarchy (`Common/` and `Contracts/` sinks -> isolated `Blocks/`, `Storage/`, `Meshing/`, `Rendering/`, and `Generation/` branches -> root orchestrators `Landscape`, `LandscapeStreamer`, `SectionBuildScheduler`, `LandscapeMetricsOverlay`), folded the micro `Generation` `.asmdef` into `reromanlee.BlockyMesher.asmdef`, and added `Runtime/link.xml` for IL2CPP stripping safety.
6. Applied breaking `2.0.0` API naming (`BlockData` -> `BlockDefinition`, `BlockInfo` -> `BlockDescriptor`, `EditStore` -> `EditJournal`, `LandscapeStats` -> `LandscapeMetrics`, `LandscapeStatsOverlay` -> `LandscapeMetricsOverlay`, verb-prefixed booleans, and unit-suffixed scalars) while preserving all `.meta` GUIDs and `[FormerlySerializedAs]` mappings for existing assets.
7. Hardened WebGL and headless execution with `0 B` steady-state managed allocations per frame, bitmask-based `CollisionMeshJob`, budgeted `LateUpdate` PhysX collider cooking, bounded idle-trimmed storage/object/build pools, configurable `MaxConcurrentBuilds` and `MaxConcurrentGenerations`, `GraphicsDeviceType.Null` guards, and `SubsystemRegistration` static resets.
8. Added dual-input sample support (`com.unity.inputsystem` via `versionDefines` with legacy `UnityEngine.Input` fallback), `WrapMode.Repeat` validation and one-click fixer in `BlockRegistryEditor`, minimal `UnityProject/` verification harness, and tree-SHA-gated GitHub Actions CI across Unity `2022.3.62f3` and `6000.5.11f1`.

### Bugfixes

1. Fixed `SectionBuildScheduler.BuildUrgent()` stalling the main thread on unrelated background streaming jobs instead of harvesting only urgent edit builds.
2. Fixed stale `BlockLighting.SkyColor` state surviving across Play Mode entries when Domain Reload is disabled.
3. Fixed `BlockRegistry.EnsureMaterials()` and `CrackOverlay` throwing or leaking GPU resources when running headless (`GraphicsDeviceType.Null`) or when shaders are stripped.
4. Fixed `SectionObject` allocating formatted `GameObject.name` strings and reassigning identical `MeshRenderer.sharedMaterials` arrays during runtime section rebuilds.
5. Fixed `LandscapeStreamer` scanning the full `(2R + 1)^2` column disk every frame and sorting candidates in `O(N^2)` insertion order even when focus columns did not move.

### Known issues

1. Greedy meshing requires `TextureWrapMode.Repeat` on the block `Texture2DArray` so face-projected UVs tile across merged quads; `BlockRegistry.Validate()` flags non-repeating arrays and `Landscape.IsGreedyMeshingEnabled` can disable merging per landscape.
2. `EditJournal` format `v2` is intentionally incompatible with `1.0.0` unframed edit blobs.
3. Mesh collider cooking (`CookColliderJob`) calls Unity's PhysX API and executes on the main thread inside the frame budget on single-threaded WebGL builds.
