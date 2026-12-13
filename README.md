### About BlockyMesher

Data-oriented voxel engine for Unity 2022.3 LTS through Unity 6+, built on Jobs and Burst for streaming worlds, 3D sub-voxel props, extruded items, and volumetric clouds on WebGL and Android.

![Endless terrain with caves and volumetric sky clouds](Documentation/Assets/terrain.jpg)

![Colored light, 3D extruded items, and standalone raft](Documentation/Assets/blockymesher-collage.png)

Attach `Landscape` to any `GameObject` for moving block structures such as rafts and vehicles, add `LandscapeStreamer` for endless procedural terrain, drop `BlockyProp` and `BlockyItem` for greedy 3D sub-voxel props and extruded pixel items, and add `CloudLayer` for infinite volumetric sky clouds. Generation, lighting, meshing, colliders, props, items, and clouds execute in Burst jobs on worker threads or inside a main-thread frame budget on single-threaded WebGL.

Version `3.3.0` adds palette-indexed `3D` sub-voxel props (`VoxelModelAsset` at `8` PPU default, Burst `3`-axis greedy `VoxelMeshJob`, GPU-instanced dual-RP `PropShader`, and `BlockyProp`), meshless `RenderPass.None` grid occupancy for light-emitting or collidable props, zero-rebuild indoor dollhouse cutaway (`Landscape.CutawayLocalY`), and an interactive Editor `3D` Pixel Sculptor (`VoxelSculptorWindow`, `.png` slice strips, and in-place `VoxelMeshBaker`).

### Features

1. Standalone block structures and endless streaming terrain with public world events.
2. Watertight hybrid greedy meshing inside `12`-byte vertices with zero T-junction pinholes and compact neighborhood copy.
3. GPU per-block texture variation (rotation, mirror, texel shift, multi-tile variants) and seeded sub-biome `Gradient` tinting with `0 B` world data and zero-cost quality toggles.
4. Palette-indexed `3D` sub-voxel props (`VoxelModelAsset`, Burst `3`-axis greedy `VoxelMeshJob`, GPU-instanced `BlockyProp`), meshless `RenderPass.None` occupancy, zero-rebuild `Landscape.CutawayLocalY` dollhouse clipping, and interactive Editor `3D` Pixel Sculptor.
5. Burst greedy-merged 3D extruded item meshes (`16x16`, `32x32`, `64x64`, sprites) and Editor baker.
6. Animated infinite volumetric and flat sky clouds with two-pass depth prepass and radial horizon fade.
7. Configurable `1..15` light levels, `16`-color block light, custom darkest cave color, smooth falloff, and `256`-tile mip-`0` AO.
8. Dual URP and Built-in RP shaders (`#pragma target 3.5`) synced via global `_BlockySkyColor`, `_BlockyDarkestLightColor`, and `_BlockyWorldSeed`.
9. Budgeted WebGL2 and Android `ARM64` execution with `0 B` steady-state managed allocations.
10. CRC-32 framed binary edit persistence, auto-compacting storage, and immediate VRAM release.
11. Merged mesh and box colliders with collidable-only and cutaway-aware raycast filtering.

![BlockyMesher overview](Documentation/Assets/blockymesher-overview.svg)

Detailed about features - see [FEATURES.md](Documentation/FEATURES.md). Detailed about architecture - see [ARCHITECTURE.md](Documentation/ARCHITECTURE.md).

### Performance

Measured in Unity `6000.5.11f1` (`19` worker threads): section builds finish in `0.076..0.599 ms` parallel (`0.343..2.335 ms` single-threaded Burst) using `289.0 KB` of native work memory at default `7` light levels (`0.173 ms` parallel / `0.916 ms` 1-thread at `11` levels; `0.241 ms` / `1.207 ms` at `15` levels), cutting flat room vertices by `91.6%` (`176` vs `2,096`) with zero T-junction cracks. Endless hills at view radius `8` (`293` columns, `309` draw calls, `181.8k` triangles) stream in `96 ms` and hold `4.12 MB` of blocks plus `5.20 MB` of GPU-only meshes (`0 B` CPU copy).

3D sub-voxel props (`20 B` `VoxelVertex`, `16`-bit indices, `0 B` steady-state `VoxelMeshWorkspace` rebuilds) merge `8x8x8` uniform cubes from `384` exposed faces to `6` greedy quads (`98.4%` reduction) and `8x8x8` hollow furnaces from `498` exposed faces to `27` greedy quads (`94.6%` reduction) while sharing one GPU-instanced material across distinct prop models. 3D extruded items build in `0.006 ms` (`16x16`, `81.2%` fewer vertices than naive cubes), `0.016 ms` (`32x32`, `88.0%` fewer), and `0.048 ms` (`64x64`, `93.5%` fewer) with `0 B` steady-state workspace allocation. Sky clouds translate smoothly every frame (`0 B` GC, `0` remeshes on `99%` of frames) and rebuild on cell crossings in `0.030..0.096 ms` (`Volumetric`, `312..968` tris) or `0.012..0.033 ms` (`Flat`, `60..200` tris).

Detailed about performance - see [PERFORMANCE.md](Documentation/PERFORMANCE.md).

### Requirements

1. Unity `2022.3` LTS or newer (verified on `2022.3.62f3` and `6000.5.11f1`).
2. `com.unity.burst` (`1.8.18+`), `com.unity.collections` (`1.2.4+`), `com.unity.mathematics` (`1.2.6+`), and `com.unity.modules.physics` (installed automatically).
3. Universal Render Pipeline `14.0.0+` or Built-in Render Pipeline.
4. Shader Model `3.5` with `Texture2DArray` support (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12).

### Limitations

1. Greedy terrain meshing requires `TextureWrapMode.Repeat` on the block `Texture2DArray` (`Landscape.IsGreedyMeshingEnabled` can disable merging per landscape).
2. Up to `256` block texture layers and `16` distinct emitted light colors per `BlockRegistry`.
3. Runtime `ItemMeshBuilder` and `CloudLayer` texture inputs require `Read/Write Enabled` in Texture Import Settings (prebaked item meshes via `ItemMeshBaker` remove runtime texture reads).
4. PhysX mesh collider cooking executes on the main thread within the frame budget on single-threaded WebGL (`ColliderMode.Boxes` requires no cooking).

### How to install

1. Open `Window > Package Manager`, choose `+ > Install package from git URL...`, and enter `https://github.com/reromanlee/BlockyMesher.git?path=/UnityPackage`.
2. Download the `.tgz` package tarball from a GitHub Release and install via `+ > Install package from tarball...`.

### How to use

Attach `Landscape` and `LandscapeStreamer` for endless terrain, raycast skipping fluids (`includeNonCollidable: false`), subscribe to world events, and animate day/night cycles via `BlockLighting.SkyColor` across terrain, items, and clouds with `0` mesh rebuilds.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

landscape.BlockChanged += (position, blockId) => { /* react to edits */ };
Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
if (landscape.Raycast(ray, 8f, out BlockHit hit, includeNonCollidable: false))
{
    landscape.SetBlock(isBreaking ? hit.BlockPosition : hit.AdjacentPosition, isBreaking ? (ushort)0 : (ushort)stone.id);
}

BlockLighting.SkyColor = new Color(0.14f, 0.16f, 0.30f);
BlockLighting.DarkestLightColor = new Color(0.04f, 0.05f, 0.07f, 1f);
BlockSurface.WorldSeed = 12345u;
BlockSurface.TextureVariationOverride = true;
landscape.CutawayLocalY = 4f;
```

Render palette-indexed 3D sub-voxel props via `BlockyProp` (or `VoxelMeshBuilder`), extrude 2D pixel art into `1 x 1 x (1 / max(W, H))` opaque 3D items via `BlockyItem` or `ItemMeshBuilder`, and add `CloudLayer` for infinite animated volumetric sky clouds:

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Items;
using reromanlee.BlockyMesher.Props;
using UnityEngine;

BlockyProp prop = propObject.AddComponent<BlockyProp>();
prop.Model = workbenchModel;
prop.CutawayLandscape = landscape;
prop.SetLighting(1f, new Color(1f, 0.72f, 0.32f, 1f));

Mesh swordMesh = ItemMeshBuilder.Build(swordTexture, ItemBuildSettings.Default);

BlockyItem item = itemObject.AddComponent<BlockyItem>();
item.Sprite = atlasSprite;
item.BlockLightColor = new Color(1f, 0.72f, 0.32f, 1f);

CloudLayer clouds = skyObject.AddComponent<CloudLayer>();
clouds.RenderMode = CloudRenderMode.Volumetric;
clouds.AltitudeMeters = 118f;
clouds.DriftSpeedMetersPerSecond = new Vector2(1.6f, 0f);
```

Detailed about usage - see [USAGE.md](Documentation/USAGE.md).

### License

Made by Roman Likhadievski (reromanlee.com).

Licensed under MIT - see [LICENSE.md](LICENSE.md).
