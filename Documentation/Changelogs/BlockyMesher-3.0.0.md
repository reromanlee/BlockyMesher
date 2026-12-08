### What's new

1. Added Burst greedy-merged 3D extruded item meshing (`Runtime/Items/` and `Runtime/Contracts/ItemBuildSettings.cs`): `ItemMeshBuilder`, reusable `0 B` steady-state `ItemMeshWorkspace`, `32`-byte `ItemVertex`, `ItemMeshJob` (`1 x 1 x (1 / max(W, H))` opaque geometry with `0` alpha-clip overdraw, greedy front/back rectangles, and continuous perimeter side strips with texel-center UVs), dual-RP GPU-instanced `ItemShader.shader` synced to `_BlockySkyColor`, drop-in `BlockyItem` component, Editor `ItemMeshBaker` (`Assets > Create > BlockyMesher > Bake 3D Item Mesh`), and the `Samples~/ItemShowcase` scene (`16x16`, `32x32`, and shared-material sprite atlas items).
2. Added animated volumetric sky clouds (`Runtime/Clouds/` and `Runtime/Contracts/CloudSettings.cs`): cell-snapped Burst greedy sliding window (`CloudMeshJob`, `CloudMeshWorkspace`, `CloudPatternMask`, `16`-byte `CloudVertex`), bundled seamless `256x256` `CloudPattern.png`, `CloudRenderMode` (`Volumetric` and `Flat`), dual-RP two-pass depth-prepass + alpha-blend `CloudShader.shader` (`Cull Off`, zero internal double-blending, radial horizon fade, `_BlockySkyColor` day/night tinting), `CloudLayer` component (`0 B` GC smooth frame translation, Burst rebuild only on cell crossings, modulo-wrapped drift), `CloudLayerEditor`, and live integration in `Samples~/InfiniteTerrain`.
3. Exposed production gameplay APIs and shader controls: `Landscape.BlockChanged`, `Landscape.AreaChanged`, `Landscape.TryGetSurfaceY`, `Landscape.Raycast(..., bool includeNonCollidable = true)` to skip non-collidable fluids, `LandscapeStreamer.ColumnLoaded`, `LandscapeStreamer.ColumnUnloading`, and public `BlockRegistry` material controls (`OcclusionStrength`, `DirectionalShading`, `MinimumLight`, `AlphaCutoff`, `ApplyMaterialSettings`, `GetMaterial`).
4. Hardened WebGL2 and Android (`ARM64` IL2CPP) memory, GPU, and CPU profiles: immediate GPU `Mesh` destruction inside `SectionPresenter.Hide()` to release dead VRAM, automatic `BlockStorage.TryCompact` when edits restore uniform sections, stationary-frame `LandscapeStreamer` scan skipping with squared-distance comparisons, explicit mip-`0` `_Occlusion` sampling (`SAMPLE_TEXTURE2D_ARRAY_LOD` / `UNITY_SAMPLE_TEX2DARRAY_LOD`, mipmaps disabled on `BlockOcclusion.png`) eliminating mobile Adreno/Mali non-uniform branch derivative hazards, and Android CI build matrix coverage.
5. Restored full dual-input sample compatibility (`com.unity.inputsystem` via optional `InputSystem/` subfolder `.asmdef` bridges gated by `BLOCKY_MESHER_INPUT_SYSTEM` `versionDefines`, plus Legacy Input Manager fallback) across `InfiniteTerrain`, `Raft`, and `ItemShowcase`, alongside refreshed `3.0.0` visuals, benchmarks, and `ItemBuilds`/`CloudBuilds` test suites.

### Bugfixes

1. Fixed dead GPU VRAM retention in pooled hidden section presenters by destroying non-readable meshes immediately in `SectionPresenter.Hide()`.
2. Fixed gradual `8 KB` mixed-section heap growth during prolonged mining sessions by auto-compacting sections that return to uniform blocks.
3. Fixed non-uniform branch texture derivative hazards on Android OpenGL ES 3.0 and WebGL2 GPUs when sampling `_Occlusion` inside `BlockShader.shader`.
4. Fixed `Object.GetInstanceID()` Unity `6000.3+` deprecation errors across `CollisionJobs` and `BlockyItem` via `UNITY_6000_3_OR_NEWER` `GetEntityId()` guards.
5. Fixed broken `BlockHit.Block` / `BlockHit.Adjacent` snippet identifiers in `README.md` and `Documentation/USAGE.md` to match `BlockHit.BlockPosition` / `BlockHit.AdjacentPosition`.

### Breaking changes

1. Removed legacy `1.0.0`/`2.0.0` `[FormerlySerializedAs]` serialization migration attributes from `BlockDefinition`, `NoiseTerrainStep`, `Landscape`, `LandscapeStreamer`, and `LandscapeMetricsOverlay`.
2. Renamed internal `SectionObject` to `SectionPresenter` and Editor `LandscapeStatsWindow` to `LandscapeMetricsWindow` (`Window > BlockyMesher > Landscape Metrics`).
3. Removed stale `1.0.0` migration compatibility from sample scenes (`InfiniteTerrain` and `Raft` serialized fields refreshed cleanly for `3.0.0`).
