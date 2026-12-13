### Usage

This guide covers block registry setup, standalone and streamed landscapes, world events, 3D sub-voxel props, meshless `RenderPass.None` occupancy, indoor dollhouse cutaway, 3D extruded items, animated volumetric sky clouds, custom Burst generation steps, WebGL and Android deployment, and the bundled samples.

### Block registry and shader controls

1. Pack uniform block tiles (for example `16 x 16`) into one grid PNG (`256 x 256` for `256` layers).
2. In Texture Import Settings, set `Texture Shape` to `2D Array`, configure `Columns` and `Rows`, set `Filter Mode` to `Point`, and set `Wrap Mode` to `Repeat` (required by greedy meshing UV tiling).
3. Create `BlockDefinition` assets (`Assets > Create > BlockyMesher > Block Definition`) with permanent IDs in `1..65535` (`0` is air), per-face texture indices, `renderPass`, `allowsLight`, `emissionLevel` (`0..15`), `lightColor`, `isCollidable`, and `hidesSameNeighborFaces`.
4. Create a `BlockRegistry` asset (`Assets > Create > BlockyMesher > Block Registry`), assign `textures`, and list all `BlockDefinition` assets. Tune `OcclusionStrength`, `DirectionalShading`, `MinimumLight`, `DarkestLightColor`, `LightFalloff`, and `AlphaCutoff` directly on `BlockRegistry` (calling `ApplyMaterialSettings()` after runtime edits) or inspect cached pass materials via `GetMaterial(RenderPass)`.

### Lighting range, darkest cave color, and falloff

1. Light propagation steps (`Landscape.LightLevels`): set `1..15` (`7` default) per `Landscape` to trade section build time (`0.502 ms` at `7` vs `0.916 ms` at `11` vs `1.207 ms` at `15`, single-threaded Burst) for smoother cave and emitter reach with `0` extra GPU vertex bytes.
2. Darkest light color (`BlockRegistry.DarkestLightColor` and `BlockLighting.DarkestLightColor`): set a near-zero tint such as `(0.04, 0.05, 0.07, 1)` on `BlockRegistry` in the Inspector so unlit caves stay faintly legible, or override every terrain, item, and cloud globally at runtime via `BlockLighting.DarkestLightColor` (for night vision, deep caves, or biome mood) with `0` mesh rebuilds. Call `BlockLighting.ResetDarkestLightColor()` to hand control back to each `BlockRegistry`.
3. Light falloff curve (`BlockRegistry.LightFalloff`): smooth convex darkness curve `pow(t, 1 + 2 * lightFalloff)` (`0` = linear, `0.5` default = quadratic `t^2`, `1` = cubic `t^3`, color-space consistent across Gamma and Linear projects) blended smoothly above `DarkestLightColor` so dim light steps taper gently into total darkness without a sudden cutoff.

```csharp
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

// Global cave darkness override (synced across terrain, items, and clouds, 0 rebuilds)
BlockLighting.DarkestLightColor = new Color(0.05f, 0.07f, 0.11f, 1f);

// Revert to each BlockRegistry's Inspector darkestLightColor
BlockLighting.ResetDarkestLightColor();
```

### Surface texture variation and sub-biome tinting

1. Configure `BlockDefinition.textureVariation` per block (or click `Isotropic Preset` / `Grass-Like Preset` in `BlockDefinitionEditor`): set `topBottomMode` and `sideMode` independently (`MirrorHorizontal` keeps directional grass overhangs or plank seams upright while `RotateAndMirror` + `hasTexelOffset` gives up to `2,048` crisp pixel-aligned arrangements from `1` seamless `16x16` tile), set `variantCount` (`1..16`) to cycle consecutive `Texture2DArray` slices, and add optional `brightnessJitter` (`0..0.25`).
2. Configure `BlockDefinition.subBiomeTint` per block: enable `isEnabled`, select `faces` (`BlockFaceMask.Up` for Grass so dirt faces stay untinted), edit the Unity `Gradient`, and tune `strength` (`0..1`), `scaleBlocks` (`1..255`), `verticalInfluence` (`0..1`), and `isSnappedToBlocks` (`false` for smooth organic sub-biomes, `true` for crisp Minecraft-style block stepping).
3. Control world seed and low-end WebGL/Android quality toggles at runtime with `0` mesh rebuilds: `LandscapeStreamer` automatically syncs `TerrainGenerator.seed` into `BlockSurface`, while games can toggle `BlockRegistry.IsTextureVariationEnabled` / `IsSubBiomeTintEnabled` or global `BlockSurface.TextureVariationOverride` / `SubBiomeTintOverride` (`false` strips `_BLOCK_VARIATION_ON` / `_BLOCK_TINT_ON` shader variants to `0` GPU overhead).

```csharp
using reromanlee.BlockyMesher.Rendering;

// Override deterministic variation and sub-biome noise seed globally (0 rebuilds)
BlockSurface.WorldSeed = 424242u;

// Low-end WebGL / Android quality preset: strip variation and tint shader paths globally
BlockSurface.TextureVariationOverride = false;
BlockSurface.SubBiomeTintOverride = false;

// Hand control back to each BlockRegistry Inspector toggle
BlockSurface.ResetQualityOverrides();
```

### Standalone landscapes, streaming, and gameplay events

Attach `Landscape` to any `GameObject`, assign `registry`, set `sectionsPerColumn` (`1` section = `16` blocks), and choose `ColliderMode.Boxes` for `Rigidbody` vessels or `ColliderMode.Mesh` for static terrain. Add `LandscapeStreamer` with a `TerrainGenerator` (for example `NoiseTerrainStep`) for endless worlds.

```csharp
using System.IO;
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

public sealed class PlayerBlockController : MonoBehaviour
{
    [SerializeField] private Camera playerCamera;
    [SerializeField] private Landscape landscape;
    [SerializeField] private LandscapeStreamer streamer;
    [SerializeField] private BlockDefinition stone;

    private void OnEnable()
    {
        landscape.BlockChanged += HandleBlockChanged;
        streamer.ColumnLoaded += HandleColumnLoaded;
    }

    private void OnDisable()
    {
        landscape.BlockChanged -= HandleBlockChanged;
        streamer.ColumnLoaded -= HandleColumnLoaded;
    }

    public void Interact(bool isBreaking)
    {
        Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
        if (landscape.Raycast(ray, 8f, out BlockHit hit, includeNonCollidable: false))
        {
            if (isBreaking)
            {
                landscape.SetBlock(hit.BlockPosition, 0);
            }
            else
            {
                landscape.SetBlock(hit.AdjacentPosition, stone);
            }
        }
    }

    public Vector3 GetSpawnPoint(int worldX, int worldZ)
    {
        int surfaceY = landscape.TryGetSurfaceY(worldX, worldZ, out int y) ? y + 1 : 64;
        return new Vector3(worldX + 0.5f, surfaceY, worldZ + 0.5f);
    }

    public void SaveToStream(Stream output) => streamer.SaveEdits(output);
    public void LoadFromBytes(byte[] payload) => streamer.LoadEdits(payload);
    public void SetNightSky() => BlockLighting.SkyColor = new Color(0.14f, 0.16f, 0.30f);

    private void HandleBlockChanged(Vector3Int position, ushort blockId) { }
    private void HandleColumnLoaded(Vector2Int columnPosition) { }
}
```

### 3D sub-voxel props, RenderPass.None, and indoor cutaway

Create palette-indexed `VoxelModelAsset` assets (`Assets > Create > BlockyMesher > Voxel Model`) and sculpt them in `Window > BlockyMesher > 3D Voxel Sculptor` (`VoxelSculptorWindow`) or exchange horizontal Y-slice `.png` strips via `VoxelSliceStripCodec`. Bake persistent readable `.asset` meshes ahead of time via `Assets > Create > BlockyMesher > Bake 3D Voxel Prop Mesh` (`VoxelMeshBaker`, preserving GUIDs across rebakes), pair grid-snapped props with `RenderPass.None` occupancy blocks for light emission and colliders without double faces, and toggle `Landscape.CutawayLocalY` for zero-rebuild dollhouse roofs.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;

public sealed class PropStationPlacer : MonoBehaviour
{
    [SerializeField] private Landscape landscape;
    [SerializeField] private BlockDefinition lanternOccupancyBlock; // RenderPass.None, emissionLevel = 7
    [SerializeField] private VoxelModelAsset lanternModel;
    [SerializeField] private Mesh optionalPrebakedMesh;

    public BlockyProp PlaceLantern(Vector3Int cell)
    {
        landscape.SetBlock(cell, lanternOccupancyBlock);

        var holder = new GameObject("LanternProp");
        holder.transform.SetParent(landscape.transform, false);
        holder.transform.localPosition = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

        BlockyProp prop = holder.AddComponent<BlockyProp>();
        prop.PrebakedMesh = optionalPrebakedMesh;
        prop.Model = lanternModel;
        prop.CutawayLandscape = landscape;
        prop.SetLighting(1f, lanternOccupancyBlock.lightColor);
        return prop;
    }

    public void SetIndoorCutaway(float? roofLocalY)
    {
        landscape.CutawayLocalY = roofLocalY;
    }
}
```

1. `BlockyProp` shares one GPU-instanced `PropShader.shader` material across all distinct `VoxelModelAsset` models (split only by cutaway keyword), driving per-instance `TintColor`, `BlockLightColor`, `SkyLightLevel`, and `DirectionalShading` via `MaterialPropertyBlock`.
2. `RenderPass.None` skips section face emission and neighbor face culling while keeping `LightJob` emission/transparency, `CollisionJobs` colliders, `Landscape.Raycast`, and `"BMED"` `v2` `EditJournal` persistence active.
3. Setting `Landscape.CutawayLocalY` triggers `0` section rebuilds, clips fragments above `CutawayLocalY` in `BlockShader.shader` and `PropShader.shader`, and skips clipped blocks in `Landscape.Raycast` unless `ignoreCutaway: true` is passed.

### 3D extruded item meshes and Editor baking

Enable `Read/Write Enabled`, `Filter Mode = Point`, `Generate Mip Maps = Off`, and `Compression = None` on pixel-art item textures or sprite sheets. Extrude at runtime via `BlockyItem`, `ItemMeshBuilder`, or a reusable `0 B` `ItemMeshWorkspace`, or bake `.asset` meshes ahead of time in the Editor via `Assets > Create > BlockyMesher > Bake 3D Item Mesh`.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Items;
using UnityEngine;

public sealed class DroppedItemSpawner : MonoBehaviour
{
    [SerializeField] private Sprite itemSprite;
    [SerializeField] private Mesh optionalPrebakedMesh;

    public BlockyItem SpawnDroppedItem(Vector3 worldPosition, Color caveLight)
    {
        var holder = new GameObject("DroppedItem");
        holder.transform.position = worldPosition;

        BlockyItem item = holder.AddComponent<BlockyItem>();
        item.Sprite = itemSprite;
        item.PrebakedMesh = optionalPrebakedMesh;
        item.BlockLightColor = caveLight;
        item.SkyLightLevel = 1f;
        return item;
    }

    public Mesh BuildProceduralMesh(Texture2D readableTexture)
    {
        ItemBuildSettings settings = ItemBuildSettings.Default;
        settings.PreserveAspectRatio = true;
        return ItemMeshBuilder.Build(readableTexture, settings);
    }
}
```

1. Default geometry dimensions are `1.0 x 1.0` meters (`W/max(W, H) x H/max(W, H)` when non-square and `PreserveAspectRatio` is enabled) with depth `1.0 / max(W, H)` (`1/16` for `16x16`, `1/32` for `32x32`, `1/64` for `64x64`).
2. `BlockyItem` shares one GPU-instanced material per `(Texture2D, Shader)` pair so hundreds of dropped items drawn from one sprite atlas batch cleanly while keeping distinct `TintColor`, `BlockLightColor`, and `SkyLightLevel` via `MaterialPropertyBlock`.
3. Assigning a prebaked `Mesh` from `ItemMeshBaker` skips runtime pixel reads entirely so shipped textures no longer need `Read/Write Enabled`.

### Animated volumetric sky clouds

Attach `CloudLayer` (`Add Component > BlockyMesher > Cloud Layer`) to an empty `GameObject`. In the Editor, `CloudLayer` automatically assigns the bundled seamless `256 x 256` `CloudPattern.png` and `CloudShader.shader`.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;

public sealed class SkyController : MonoBehaviour
{
    [SerializeField] private CloudLayer clouds;
    [SerializeField] private Transform playerTransform;

    private void Start()
    {
        clouds.FocusTarget = playerTransform;
        clouds.RenderMode = CloudRenderMode.Volumetric;
        clouds.AltitudeMeters = 118f;
        clouds.CellSizeMeters = 12f;
        clouds.ThicknessMeters = 4f;
        clouds.ViewRadiusCells = 24;
        clouds.DriftSpeedMetersPerSecond = new Vector2(1.6f, 0.25f);
        clouds.Opacity = 0.8f;
    }

    public void SetLowEndMobileQuality()
    {
        clouds.RenderMode = CloudRenderMode.Flat;
        clouds.ViewRadiusCells = 16;
    }
}
```

1. `CloudLayer` translates smoothly every frame (`0 B` GC) and rebuilds its circular greedy mesh in Burst only when crossing a cloud-cell boundary.
2. `CloudShader.shader` reads `_BlockySkyColor` automatically, so updating `BlockLighting.SkyColor` tints terrain, 3D items, and volumetric clouds in lockstep.
3. Custom cloud textures must have `Read/Write Enabled` and `Wrap Mode = Repeat`; transparent RGBA patterns threshold alpha while opaque grayscale masks threshold luminance automatically.

### Custom generation steps

`TerrainGenerator` executes `steps` sequentially per column. Each `GenerationStep` must be deterministic for `(ColumnContext.Seed, ColumnContext.Position)` because `EditJournal` stores player changes relative to generated output.

```csharp
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

[CreateAssetMenu(menuName = "My Game/Sea Step")]
public sealed class SeaLevelStep : GenerationStep
{
    public BlockDefinition waterBlock;
    public int seaLevelY = 40;

    public override JobHandle Schedule(ColumnContext column, NativeArray<ushort> blocks, JobHandle dependsOn)
    {
        return new SeaLevelJob
        {
            WaterBlockId = waterBlock != null ? (ushort)waterBlock.id : (ushort)0,
            SeaLevelY = Mathf.Clamp(seaLevelY, 0, column.HeightBlocks),
            Blocks = blocks,
        }.Schedule(dependsOn);
    }

    [BurstCompile(CompileSynchronously = true)]
    private struct SeaLevelJob : IJob
    {
        public ushort WaterBlockId;
        public int SeaLevelY;
        public NativeArray<ushort> Blocks;

        public void Execute()
        {
            for (int y = 0; y < SeaLevelY; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        int index = ColumnContext.Index(x, y, z);
                        if (Blocks[index] == 0)
                        {
                            Blocks[index] = WaterBlockId;
                        }
                    }
                }
            }
        }
    }
}
```

### WebGL and Android deployment

1. Single-threaded WebGL works out of the box: `JobsUtility.JobWorkerCount == 0` routes Burst jobs onto the main thread bounded by `Landscape.FrameBudgetMilliseconds` (`4 ms` default) with `0 B` steady-state managed allocations per frame.
2. Multithreaded WebGL (Unity `6.4+`): enable `Enable Native C/C++ Multithreading` under `Player Settings > Publishing Settings` and serve responses with Cross-Origin Isolation headers:

```text
Cross-Origin-Opener-Policy: same-origin
Cross-Origin-Embedder-Policy: require-corp
Cross-Origin-Resource-Policy: cross-origin
```

3. Android (`ARM64` IL2CPP): target `ScriptingImplementation.IL2CPP` with `AndroidArchitecture.ARM64` and `OpenGLES3` or `Vulkan` graphics APIs. `BlockShader.shader` samples mipmap-free `BlockOcclusion.png` at explicit mip `0` for Adreno/Mali stability, and `Runtime/link.xml` preserves runtime hooks under aggressive managed code stripping.
4. Memory tuning on mobile browsers and low-RAM Android devices: cap `Landscape.MaxConcurrentBuilds` and `LandscapeStreamer.MaxConcurrentGenerations`, use `CloudRenderMode.Flat` when targeting sub-2 GB devices, and prebake static item meshes with `ItemMeshBaker`.

### Samples and API reference

Import `Infinite Terrain`, `Raft`, and `Item Showcase` from `Package Manager > BlockyMesher > Samples`. All three samples work with both `com.unity.inputsystem` (activated automatically via optional `InputSystem/` subfolder `.asmdef` bridges) and Legacy Input Manager.

1. `InfiniteTerrain`: fly camera (`WASD`, `Space`/`Ctrl`, `Shift`), break (`LMB`), place (`RMB`), hotbar (`1..9` or wheel), save/load edits (`F5`/`F9`), day/night toggle (`T`), animated volumetric `CloudLayer`, and metrics overlay (`F1`).
2. `Raft`: standalone `Rigidbody` landscape with `ColliderMode.Boxes`, buoyancy, and a glowing `RenderPass.None` + `BlockyProp` deck lantern; remove (`LMB`), add (`RMB`), orbit (`Alt + drag` or `MMB`), save pattern (`S`), and launch copy (`Space`).
3. `ItemShowcase`: `16x16` and `32x32` 3D extruded items plus `4` shared-material atlas sprites; orbit (`drag`), zoom (`scroll`), pause spin (`Space`), day/night torch glow (`L`), and directional shading (`Q`/`E`).

| Type | Namespace | Responsibility |
| --- | --- | --- |
| `Landscape` | `reromanlee.BlockyMesher` | Storage ownership, `LightLevels` (`1..15`), `CutawayLocalY`, edits (`GetBlock`, `SetBlock`, `Fill`, `Place`, `Export`, `Clear`, `BatchEdits`), `BlockChanged`, `AreaChanged`, `TryGetSurfaceY`, cutaway-aware `Raycast`, `ShowCrack`/`HideCrack`, `GetMetrics` |
| `LandscapeStreamer` | `reromanlee.BlockyMesher` | Endless streaming (`FocusPoints`, `ViewRadiusColumns`, `PhysicsRadiusColumns`, `ColumnLoaded`, `ColumnUnloading`, `SaveEdits`, `LoadEdits`, `ClearEdits`) |
| `BlockyProp` | `reromanlee.BlockyMesher` | GPU-instanced 3D sub-voxel prop component (`Model`, `PrebakedMesh`, `IsGreedyMeshingEnabled`, `TintColor`, `BlockLightColor`, `SkyLightLevel`, `DirectionalShading`, `CutawayLandscape`, `CutawayLocalY`, `SetLighting`) |
| `BlockyItem` | `reromanlee.BlockyMesher` | Instanced 3D extruded pixel item component (`Sprite`, `Texture`, `PrebakedMesh`, `TintColor`, `BlockLightColor`, `SkyLightLevel`, `DirectionalShading`) |
| `CloudLayer` | `reromanlee.BlockyMesher` | Infinite animated sky cloud layer (`RenderMode`, `AltitudeMeters`, `CellSizeMeters`, `ThicknessMeters`, `ViewRadiusCells`, `DriftSpeedMetersPerSecond`, `Step`, `SetPatternMask`) |
| `VoxelMeshBuilder`, `VoxelMeshWorkspace` | `Props` | Burst `3`-axis greedy sub-voxel prop mesher (`Build`, `BuildInto`, `20 B` `VoxelVertex`, `0 B` steady-state workspace) |
| `VoxelModelAsset`, `VoxelBuildSettings` | `Contracts` | Palette-indexed `1..64` sub-voxel asset (`PixelsPerUnit`, `Pivot`, `Palette`, `Voxels`, `Resize`) and prop build settings |
| `VoxelSculptorWindow`, `VoxelMeshBaker`, `VoxelSliceStripCodec` | `Editor` | Interactive `3D` Pixel Sculptor window, GUID-preserving readable `.asset` mesh baker, and lossless Y-slice `.png` codec |
| `ItemMeshBuilder`, `ItemMeshWorkspace` | `Items` | Burst greedy 3D item extrusion (`Build`, `BuildInto`, `0 B` steady-state workspace) |
| `CloudPatternMask`, `CloudMeshWorkspace` | `Clouds` | Seamless periodic cloud mask and `0 B` Burst sliding-window cloud mesher |
| `BlockDefinition`, `BlockRegistry` | `Contracts`, `Blocks` | Block metadata assets (`emissionLevel` `0..15`, `BlockTextureVariation`, `BlockSubBiomeTint`), texture/occlusion/crack/LUT arrays, validation, shader controls (`OcclusionStrength`, `DirectionalShading`, `MinimumLight`, `DarkestLightColor`, `LightFalloff`, `AlphaCutoff`, `IsTextureVariationEnabled`, `IsSubBiomeTintEnabled`, `WorldSeed`, `GetMaterial`) |
| `BlockPattern` | `Storage` | Bit-packed 3D block asset (`Create`, `GetBlock`, `CopyTo`, `GetBlocks`) |
| `TerrainGenerator`, `GenerationStep`, `NoiseTerrainStep` | `Generation` | Deterministic Burst column generation chain |
| `BlockLighting`, `BlockSurface` | `Rendering` | Global `SkyColor`, `DarkestLightColor`, `WorldSeed`, and runtime `TextureVariationOverride`/`SubBiomeTintOverride` quality switches (`0` mesh rebuilds) |
| `LandscapeMetricsOverlay`, `LandscapeMetrics` | Root, `Contracts` | Runtime on-screen metrics readout and snapshot struct |

Detailed about internals and meshing architecture - see [ARCHITECTURE.md](ARCHITECTURE.md). Detailed about automated testing and release workflows - see [CI.md](CI.md).
