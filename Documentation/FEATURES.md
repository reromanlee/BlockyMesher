### Features

`BlockyMesher` `3.2.1` is a data-oriented voxel engine for Unity `2022.3` LTS through Unity `6+`, engineered for WebGL2, Android (`ARM64` IL2CPP), desktop, and headless servers across URP and Built-in RP.

### Standalone and streamed landscapes

1. Standalone block objects (`Landscape`): attach to any `GameObject` to build moving or rotating structures (rafts, vehicles, destructible props) using the object's transform and floating-origin shifts.
2. Public gameplay events and surface queries: subscribe to `Landscape.BlockChanged`, `Landscape.AreaChanged`, `LandscapeStreamer.ColumnLoaded`, and `LandscapeStreamer.ColumnUnloading`; query highest solid block via `Landscape.TryGetSurfaceY(x, z, out surfaceY)`; and filter fluids or grass out of mining casts with `Landscape.Raycast(ray, maxDistance, out hit, includeNonCollidable: false)`.
3. Endless streaming terrain (`LandscapeStreamer`): loads columns nearest-first and camera-forward around `FocusPoints` (defaulting to `Camera.main`), unloads distant columns with squared-distance hysteresis (`viewRadiusColumns + 1.5` vs `+ 2.5`), and skips candidate rescans while focus positions and storage revisions remain stationary (`0 B` GC).
4. Deterministic generation pipeline (`TerrainGenerator`, `GenerationStep`, `NoiseTerrainStep`): chains Burst-compiled `IJob` steps per `16 x H x 16` column (`H = sectionsPerColumn * 16`, `1..64` sections tall), feeding each step the output of previous steps before running `ColumnSummaryJob`.

### Lossless hybrid greedy meshing and mobile VRAM hygiene

1. Watertight hybrid greedy meshing (`Landscape.IsGreedyMeshingEnabled`): merges adjacent coplanar faces that share `Occlusion == 0`, render pass, block texture layer, and identical four-corner skylight and colored block light while keeping occluded corners and smooth gradients exact and stitching perimeter T-junctions within and across section boundaries (`40%..92%` vertex reduction, zero sky-leak pinholes).
2. `12`-byte `SectionVertex` and configurable neighborhood gather: packs section coordinates, `CornerAndFace`, colored block light, texture layer, AO case, and normalized `UNorm8` skylight into three `UNorm8x4` attributes; `BlockStorage.CopyNeighborhood` copies only the active `(16 + 2 * (LightLevels + 1))^3` halo (`32^3`, `289.0 KB` per `SectionBuild` at default `7` levels; up to `48^3` at `15` levels).
3. Immediate VRAM reclaim and auto-compaction: `SectionPresenter.Hide()` destroys non-readable GPU meshes immediately upon pooling, and `BlockStorage.TryCompact` reclaims `8 KB` mixed-section arrays automatically when edits return a section to uniform.
4. Mobile GLES3 and WebGL2 AO safety: `BlockShader.shader` samples mipmap-free `BlockOcclusion.png` at explicit mip `0` (`SAMPLE_TEXTURE2D_ARRAY_LOD` / `UNITY_SAMPLE_TEX2DARRAY_LOD`) inside the `Occlusion > 0` branch so non-uniform derivatives never corrupt pixels on Adreno or Mali GPUs.

### GPU texture variation and seeded sub-biome tinting

1. Per-block anti-tiling (`BlockTextureVariation`): configure distinct `topBottomMode` and `sideMode` (`None`, `MirrorHorizontal`, `Rotate90`, `RotateAndMirror`), optional crisp texel-snapped UV offset (`hasTexelOffset` + `texelOffsetFaces`, turning `1` seamless `16x16` tile into up to `2,048` crisp pixel variations), consecutive multi-tile variant slices (`variantCount` `1..16` + `variantFaces`), and subtle `brightnessJitter` (`0..0.25`) while keeping `SectionVertex` at `12 B` and `100%` of greedy quad merging intact.
2. Seeded sub-biome `Gradient` tinting (`BlockSubBiomeTint`): author multi-key Unity `Gradient`s per block with face masks (`BlockFaceMask`), `strength`, `scaleBlocks` (`1..255`), optional `verticalInfluence` (`0..1`), and smooth vs block-snapped (`isSnappedToBlocks`) stepping. `BlockRegistry` bakes active styles into tiny transient LUT textures (`_SurfaceStyleData` fetched once per vertex, `_TintGradients` sampled at explicit LOD `0` on tinted fragments only) driven by lightweight integer-hashed 2D value noise with `0 B` world/block storage growth.
3. Zero-cost quality toggles and moving-landscape stability: `BlockRegistry.IsTextureVariationEnabled`, `BlockRegistry.IsSubBiomeTintEnabled`, and global `BlockSurface` overrides (`TextureVariationOverride`, `SubBiomeTintOverride`, `WorldSeed`, auto-synced from `TerrainGenerator.seed`) strip `_BLOCK_VARIATION_ON` and `_BLOCK_TINT_ON` shader variants completely when disabled or unused; non-identity moving `Landscape` instances lock variation and tint via `_SectionOrigin` while static identity terrain keeps `0` `MaterialPropertyBlock`s and `100%` URP SRP Batcher compatibility.
4. Mipmap seam protection and ocean ripples: `BlockShader.shader` captures `ddx`/`ddy` uniformly before UV transforms and samples via `SampleGrad` across URP Forward, URP `DepthOnly` cutout parity, and Built-in RP Forward; `Samples~/Raft/Water.shader` blends dual-scale rotated counter-drifting ripples with subtle ocean tint drift to eliminate visible water tiling.

### 3D extruded pixel items

1. Burst greedy pixel extrusion (`ItemMeshBuilder`, `ItemMeshWorkspace`, `ItemMeshJob`): converts `Texture2D`, `Sprite` (preserving `textureRect` atlas sub-regions), `ReadOnlySpan<Color32>`, or `NativeArray<Color32>` inputs into crisp `1.0 x 1.0 x (1.0 / max(W, H))` opaque meshes (aspect-preserved by default, `1/16` depth at `16x16`, `1/32` at `32x32`, `1/64` at `64x64`).
2. Zero alpha-clip overdraw and greedy reduction: merges front and back opaque faces into maximal rectangles and perimeter edges into continuous strips mapped to exact texel centers, reducing vertices by `81%..94%` vs naive per-pixel cubes while rendering strictly opaque (`ZWrite On`).
3. Drop-in `BlockyItem` component and Editor baker: caches one GPU-instanced material per `(Texture2D, Shader)`, drives per-item `TintColor`, `BlockLightColor`, and `SkyLightLevel` via `MaterialPropertyBlock`, syncs automatically with global `_BlockySkyColor`, and pairs with `Assets > Create > BlockyMesher > Bake 3D Item Mesh` (`ItemMeshBaker`) for zero-runtime-extrusion `.asset` meshes.

### Animated volumetric sky clouds

1. Infinite seamless sliding window (`CloudLayer`, `CloudMeshJob`, `CloudMeshWorkspace`, `CloudPatternMask`): bundles a tileable `256x256` `CloudPattern.png` (or accepts any custom readable RGBA/luminance `Texture2D` or `CloudPatternMask`) wrapped seamlessly across negative and arbitrarily large coordinates via positive modulo.
2. Zero-allocation smooth drift: translates a single persistent mesh smoothly every frame (`0 B` GC, drift wrapped modulo pattern span for zero float32 precision loss over multi-day uptime) and runs a `< 0.1 ms` Burst greedy remesh only when crossing a cloud-cell boundary.
3. Artifact-free two-pass shading (`CloudShader.shader`): Pass 1 (`ColorMask 0`, `ZWrite On`, `Cull Off`) pre-populates cloud depth so Pass 2 (`ZWrite Off`, `ZTest LEqual`, `Cull Off`, `Blend SrcAlpha OneMinusSrcAlpha`) renders crisp directional shading, half opacity, smooth radial XZ horizon fade, and `_BlockySkyColor` day/night tinting with zero double-blending from below, inside, or above.
4. Runtime quality toggle (`CloudRenderMode`): switch cleanly between `Volumetric` (`3D` greedy top/bottom + merged side walls) and `Flat` (single greedy plane) on low-end mobile or WebGL devices.

### Lighting, colliders, persistence, and tooling

1. Configurable lighting controls: set `Landscape.LightLevels` (`1..15`, default `7`) and `BlockDefinition.emissionLevel` (`0..15`) for deeper smooth light propagation; configure `OcclusionStrength`, `DirectionalShading`, `MinimumLight`, `DarkestLightColor`, `LightFalloff` (`0..1`), and `AlphaCutoff` on `BlockRegistry` (or inspect materials via `GetMaterial(RenderPass)`); and override ambient cave darkness globally across terrain, 3D items, and sky clouds via `BlockLighting.DarkestLightColor` with `0` mesh rebuilds.
2. Dual collider strategies (`ColliderMode.Mesh` with `16`-bit bitmask merging + budgeted PhysX cooking, or `ColliderMode.Boxes` for `Rigidbody` landscapes).
3. CRC-32 framed `EditJournal` (`v2`, `"BMED"`, atomic rollback, `SaveEdits(Stream)`, `LoadEdits(ReadOnlySpan<byte>)`), `BlockPattern` Scene preview, `CrackOverlay`, `Window > BlockyMesher > Landscape Metrics`, `LandscapeMetricsOverlay`, `CloudLayerEditor`, and three dual-input samples (`InfiniteTerrain`, `Raft`, `ItemShowcase`).

Detailed about architecture and pipeline stages - see [ARCHITECTURE.md](ARCHITECTURE.md).
