### Usage

This guide covers package setup, authoring blocks and patterns, standalone and streamed landscapes, custom Burst generation steps, WebGL deployment, and the bundled samples.

### Block registry and texture array setup

1. Pack `16 x 16` (or uniform tile size) block textures into one grid PNG (the samples use a `256 x 256` PNG containing a `16 x 16` grid of `256` layers).
2. In the PNG Texture Importer, set `Texture Shape` to `2D Array`, configure `Columns` and `Rows` to match the grid, set `Filter Mode` to `Point`, and set `Wrap Mode` to `Repeat` (required by greedy meshing UV tiling).
3. Create one `BlockDefinition` asset per block type (`Assets > Create > BlockyMesher > Block Definition`). Assign a permanent `id` in `1..65535` (`0` is reserved for air), pick `FaceTextureIndices` per face, and configure `renderPass`, `allowsLight`, `emissionLevel`, `lightColor`, `isCollidable`, and `hidesSameNeighborFaces`. Derive from `BlockDefinition` to attach game-specific metadata.
4. Create a `BlockRegistry` asset (`Assets > Create > BlockyMesher > Block Registry`), assign `textures`, and list all `BlockDefinition` assets. The inspector surfaces duplicate IDs, out-of-range layers, light-color overflow (`> 16`), and non-`Repeat` texture wrap modes (with a one-click `Fix` button).

### Standalone landscapes and patterns

Attach `Landscape` to any `GameObject`, assign `registry`, set `sectionsPerColumn` to the required height (`1` section = `16` blocks), and choose `ColliderMode.Boxes` when the object uses a `Rigidbody`.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Storage;
using UnityEngine;

public sealed class StructureBuilder : MonoBehaviour
{
    [SerializeField] private Landscape landscape;
    [SerializeField] private BlockDefinition log;
    [SerializeField] private BlockDefinition planks;
    [SerializeField] private BlockDefinition lamp;

    private void Start()
    {
        using (landscape.BatchEdits())
        {
            landscape.Fill(new BoundsInt(0, 0, 0, 9, 1, 6), log);
            landscape.Fill(new BoundsInt(4, 1, 1, 5, 3, 4), planks);
            landscape.SetBlock(new Vector3Int(1, 1, 1), lamp);
        }

        BlockPattern snapshot = landscape.Export(new BoundsInt(0, 0, 0, 9, 4, 6));
        landscape.Place(snapshot, new Vector3Int(16, 0, 0));
    }
}
```

Assigning a `BlockPattern` asset to `Landscape.Pattern` renders a live Scene view preview outside Play Mode. Save edited blocks to a pattern asset from the `Landscape` inspector (`Save Blocks as Pattern...`) or export at runtime via `Landscape.Export(BoundsInt)`.

### Endless streaming terrain

1. Create a `NoiseTerrainStep` asset (`Assets > Create > BlockyMesher > Generation > Noise Terrain`) and assign `surfaceBlock`, `subsurfaceBlock`, `stoneBlock`, and optional `bedrockBlock`.
2. Create a `TerrainGenerator` asset (`Assets > Create > BlockyMesher > Terrain Generator`) and add the step to `steps`.
3. Add `Landscape` and `LandscapeStreamer` to the same `GameObject`. Assign `registry`, enable `isSolidBelowWorld`, assign `generator`, and populate `FocusPoints` (leaving it empty tracks `Camera.main`).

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

    public void Interact(bool isBreaking)
    {
        Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
        if (landscape.Raycast(ray, 8f, out BlockHit hit))
        {
            if (isBreaking)
            {
                landscape.SetBlock(hit.Block, 0);
            }
            else
            {
                landscape.SetBlock(hit.Adjacent, stone);
            }
        }
    }

    public void SaveToStream(Stream output)
    {
        streamer.SaveEdits(output);
    }

    public void LoadFromBytes(byte[] payload)
    {
        streamer.LoadEdits(payload);
    }

    public void SetNightSky()
    {
        BlockLighting.SkyColor = new Color(0.14f, 0.16f, 0.30f);
    }
}
```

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

### WebGL configuration

1. Single-threaded WebGL works out of the box: `JobsUtility.JobWorkerCount == 0` routes Burst jobs onto the main thread bounded by `Landscape.FrameBudgetMilliseconds` (`4 ms` default) with `0 B` steady-state managed allocations per frame.
2. Multithreaded WebGL (Unity `6.4+`): enable `Enable Native C/C++ Multithreading` under `Player Settings > Publishing Settings` and serve responses with Cross-Origin Isolation headers:

```text
Cross-Origin-Opener-Policy: same-origin
Cross-Origin-Embedder-Policy: require-corp
Cross-Origin-Resource-Policy: cross-origin
```

3. Tune `Landscape.MaxConcurrentBuilds` and `LandscapeStreamer.MaxConcurrentGenerations` (`0` = automatic worker scaling) to cap transient native work buffers on memory-constrained mobile browsers.
4. Keep `BlockRegistry` textures on `TextureWrapMode.Repeat` when `Landscape.IsGreedyMeshingEnabled` is enabled, or disable `IsGreedyMeshingEnabled` if using clamped atlas layers.

### Samples and API reference

Import `Infinite Terrain` and `Raft` from `Package Manager > BlockyMesher > Samples`. Both samples compile with either `com.unity.inputsystem` (activated automatically via `BLOCKY_MESHER_INPUT_SYSTEM` `versionDefines`) or legacy `UnityEngine.Input`.

1. `InfiniteTerrain`: fly camera (`WASD`, `Space`/`Ctrl`, `Shift`), break (`LMB`), place (`RMB`), hotbar (`1..9` or wheel), save/load edits (`F5`/`F9`), day/night toggle (`T`), and metrics overlay (`F1`).
2. `Raft`: standalone `Rigidbody` landscape with `ColliderMode.Boxes` and buoyancy; remove (`LMB`), add (`RMB`), orbit (`Alt + drag` or `MMB`), save pattern (`S`), and launch copy (`Space`).

| Type | Namespace | Responsibility |
| --- | --- | --- |
| `Landscape` | `reromanlee.BlockyMesher` | Storage ownership, edits (`GetBlock`, `SetBlock`, `Fill`, `Place`, `Export`, `Clear`, `BatchEdits`), `Raycast`, `ShowCrack`/`HideCrack`, `CompleteRebuilds`, `GetMetrics` |
| `LandscapeStreamer` | `reromanlee.BlockyMesher` | Endless streaming (`FocusPoints`, `ViewRadiusColumns`, `PhysicsRadiusColumns`, `MaxConcurrentGenerations`, `IsLoaded`, `SaveEdits`, `LoadEdits`, `ClearEdits`) |
| `LandscapeMetricsOverlay` | `reromanlee.BlockyMesher` | Runtime on-screen metrics readout (`IsVisible`, `RefreshIntervalSeconds`) |
| `BlockDefinition`, `BlockRegistry` | `Contracts`, `Blocks` | Block metadata assets, texture/occlusion/crack arrays, validation, shared pass materials |
| `BlockPattern` | `Storage` | Bit-packed 3D block asset (`Create`, `GetBlock`, `CopyTo`, `GetBlocks`) |
| `TerrainGenerator`, `GenerationStep`, `NoiseTerrainStep` | `Generation` | Deterministic Burst column generation chain |
| `BlockLighting` | `Rendering` | Global `SkyColor` shared across all landscapes |
| `LandscapeMetrics` | `Contracts` | Memory, mesh, throughput, and main-thread timing snapshot (`FormatTo`) |

Detailed about internals and meshing architecture - see [ARCHITECTURE.md](ARCHITECTURE.md). Detailed about automated testing and release workflows - see [CI.md](CI.md).
