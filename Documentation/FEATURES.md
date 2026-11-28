### Features

`BlockyMesher` is a data-oriented voxel meshing and streaming package for Unity `2022.3` LTS through Unity `6+`, engineered for single-threaded and multithreaded WebGL as well as mobile, desktop, and headless servers.

### Standalone and streamed landscapes

1. Standalone block objects (`Landscape`): attach to any `GameObject` to build moving or rotating structures (rafts, vehicles, destructible props) using the object's transform and floating-origin shifts.
2. Endless streaming terrain (`LandscapeStreamer`): loads columns nearest-first and camera-forward around arbitrary `FocusPoints` (defaulting to `Camera.main`), unloads distant columns with load/unload hysteresis (`viewRadiusColumns + 1.5` vs `+ 2.5`), and skips candidate rescans while focus columns remain stationary.
3. Deterministic generation pipeline (`TerrainGenerator`, `GenerationStep`, `NoiseTerrainStep`): chains Burst-compiled `IJob` steps per `16 x H x 16` column (`H = sectionsPerColumn * 16`, `1..64` sections tall), feeding each step the output of previous steps before running `ColumnSummaryJob`.

### Lossless hybrid greedy meshing and compact buffers

1. Lossless hybrid greedy meshing (`Landscape.IsGreedyMeshingEnabled`): merges adjacent coplanar faces that share `Occlusion == 0`, render pass, block texture layer, and identical four-corner skylight and colored block light. Occluded corners and smooth light gradients remain per-block, preserving identical shading while reducing vertex counts by `40%..97%` on flat surfaces, hills, and rooms.
2. `12`-byte `SectionVertex`: packs integer section coordinates (`X`, `Y`, `Z`), `CornerAndFace` (`2`-bit corner, `3`-bit face direction, `1`-bit greedy flag), pre-multiplied `Color32` block light, `byte` texture layer (`0..255`), `byte` ambient occlusion case (`0..255`), and `byte` sky light into three `UNorm8x4` GPU attributes.
3. Compact GPU meshes: uses `16`-bit indices whenever vertex count fits (`<= 65,535`), emits submeshes only for active render passes (`Opaque`, `Cutout`, `Transparent`), computes tight section `Bounds` inside `MeshJob`, and uploads via `Mesh.ApplyAndDisposeWritableMeshData` followed by `UploadMeshData(true)` so no CPU mesh copy remains in RAM.
4. Direct `64 KB` neighborhood copy: `BlockStorage.CopyNeighborhood` copies only the overlapping `32 x 32 x 32` region directly from up to `27` surrounding sections (`230,428` bytes total per `SectionBuild`), eliminating the `216 KB` staging array and intermediate gather pass.

### Lighting, ambient occlusion, and dual-pipeline shaders

1. Recomputed smooth skylight and colored block light: propagates skylight and up to `16` distinct block light colors (`0..7` attenuation) per `32 x 32 x 32` neighborhood inside Burst `LightJob` using a `64`-entry `LightConnectionTable` (`8` `ulong` words, zero managed arrays) so light never leaks around solid walls and requires `0` persistent light storage.
2. Zero-rebuild day/night cycle: `BlockLighting.SkyColor` updates `_BlockySkyColor` globally, resetting cleanly on `RuntimeInitializeLoadType.SubsystemRegistration` and Editor load when Domain Reload is disabled.
3. Prebaked `256`-tile ambient occlusion: `AmbientOcclusionBaker` precomputes a `16 x 16` tile per `8`-neighbor solid configuration into a `Texture2DArray`; the shader skips sampling `_Occlusion` whenever `Occlusion == 0`.
4. Dual-RP HLSL shaders (`#pragma target 3.5`, `#pragma require 2darray`): `BlockShader.shader` and `CrackShader.shader` include a `UniversalPipeline` SRP-Batcher `SubShader` (`PackageRequirements` for URP `14.0.0+`, including `DepthOnly`) and an automatic Built-in Render Pipeline fallback `SubShader` using `UnityCG.cginc`.

### Colliders, editing, and persistence

1. Dual collider strategies (`ColliderMode`): `Mesh` merges coplanar collidable faces via `16`-bit slice bitmasks in `CollisionMeshJob` and cooks PhysX meshes in `CookColliderJob` within the frame budget; `Boxes` merges solid volumes into minimal `BoxCollider` AABBs (`BoxMergeJob`) for `Rigidbody`-driven landscapes.
2. Urgent edits and batching: `SetBlock` rebuilds sections within `2` blocks synchronously via urgent-only `BuildUrgent()` without stalling on background streaming builds; `BatchEdits()`, `Fill`, `Place`, and `Export` amortize `SkyStartY` recomputation and rebuilds across bulk mutations.
3. Framed `EditJournal` binary persistence (`v2`): records sparse per-section edits (`<= 128` edits) or bit-packed section snapshots (`BlockPaletteCodec`), validates every load against `"BMED"` magic, version, CRC-32 checksum, and strict length bounds, rolls back atomically on corruption, and supports zero-double-copy `SaveEdits(Stream)` and `LoadEdits(ReadOnlySpan<byte>)`.
4. Authoring and inspection tools: `BlockPattern` bit-packed assets with Scene view preview, cached-column DDA `Landscape.Raycast`, decoupled `CrackOverlay`, `BlockRegistryEditor` validation with one-click `Repeat` wrap-mode fixer, `Window > BlockyMesher > Landscape Stats`, and zero-overhead-when-hidden `LandscapeMetricsOverlay`.

Detailed about architecture and pipeline stages - see [ARCHITECTURE.md](ARCHITECTURE.md).
