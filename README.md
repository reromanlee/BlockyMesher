### About BlockyMesher

Data-oriented voxel meshing and streaming package for Unity 2022.3 LTS through Unity 6+, engineered on Jobs and Burst for standalone block objects and infinite worlds on WebGL and desktop.

![Endless terrain with caves](Documentation/Assets/terrain.jpg)

| Colored light | Ambient occlusion | Standalone raft |
| --- | --- | --- |
| ![Red and blue lamps lighting a room](Documentation/Assets/colored-light.jpg) | ![Soft shadows where blocks meet](Documentation/Assets/ambient-occlusion.jpg) | ![A raft floating on water](Documentation/Assets/raft.jpg) |

Attach `Landscape` to any `GameObject` for moving or rotating block structures such as rafts and vehicles, or add `LandscapeStreamer` for endless procedural terrain. Generation, lighting, meshing, and colliders run in Burst jobs on worker threads or inside a main-thread time budget when threads are unavailable.

Version `2.0.0` removes the URP package lock via dual URP and Built-in RP shaders, adds lossless hybrid greedy meshing inside `12`-byte vertices, replaces `27`-section gather copies with direct `64 KB` neighborhood slicing, and guarantees `0 B` steady-state managed allocations per frame.

### Features

1. Standalone objects and endless streaming.
2. Lossless hybrid greedy meshing.
3. `12`-byte vertices and `64 KB` gather copy.
4. Smooth skylight and `16`-color block light.
5. `256`-tile prebaked ambient occlusion.
6. Dual URP and Built-in RP shaders.
7. Budgeted single-threaded WebGL execution.
8. CRC-32 framed binary edit persistence.
9. Merged mesh and box colliders.

![BlockyMesher overview](Documentation/Assets/blockymesher-overview.svg)

Detailed about features - see [FEATURES.md](Documentation/FEATURES.md). Detailed about architecture - see [ARCHITECTURE.md](Documentation/ARCHITECTURE.md).

### Performance

Measured in Unity `6000.5.11f1` on an Intel Core i7-12700K (`19` worker threads): section builds complete in `0.078..0.206 ms` parallel (`0.338..1.371 ms` single-threaded Burst) using `225 KB` of native working memory per build (`49.5%` smaller than `1.0.0`). Lossless greedy meshing cuts flat room vertices by `97.3%` (`56` vs `2,096`) and worst-case checkerboard builds run `3.1x` faster (`0.206 ms`).

Streaming endless hills (`256` blocks tall) at view radius `8` holds `293` columns (`181.8k` triangles, `309` draw calls) in `4.12 MB` of blocks and `5.20 MB` of GPU-only meshes (`0 B` CPU copy). In Play Mode at view radius `6` (`4 ms` budget, flying `20` blocks/s), steady-state streaming averages `0.06 ms/frame` with `0 B` managed GC allocation on both `19` workers and single-threaded WebGL (`0` workers).

Detailed about performance - see [PERFORMANCE.md](Documentation/PERFORMANCE.md).

### Requirements

1. Unity `2022.3` LTS or newer (verified on `2022.3.62f3` and `6000.5.11f1`).
2. `com.unity.burst` (`1.8.18+`), `com.unity.collections` (`1.2.4+`), `com.unity.mathematics` (`1.2.6+`), and `com.unity.modules.physics` (installed automatically).
3. Universal Render Pipeline `14.0.0+` or Built-in Render Pipeline.
4. Shader Model `3.5` with `Texture2DArray` support (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12).

### Limitations

1. Greedy meshing requires `TextureWrapMode.Repeat` on the block `Texture2DArray` (`Landscape.IsGreedyMeshingEnabled` can disable merging per landscape).
2. Up to `256` block texture layers and `16` distinct emitted light colors per `BlockRegistry`.
3. `EditJournal` binary format `v2` (`"BMED"` + CRC-32) is incompatible with `1.0.0` unframed edit blobs.
4. PhysX mesh collider cooking executes on the main thread within the frame budget on single-threaded WebGL (`ColliderMode.Boxes` requires no cooking).

### How to install

1. Open `Window > Package Manager`, choose `+ > Install package from git URL...`, and enter `https://github.com/reromanlee/BlockyMesher.git?path=/UnityPackage`.
2. Download the `.tgz` package tarball from a GitHub Release and install via `+ > Install package from tarball...`.

### How to use

Create `BlockDefinition` assets (`id` in `1..65535`), assign them plus a `Repeat`-wrapped `Texture2DArray` to a `BlockRegistry`, and attach `Landscape` to a `GameObject` to edit blocks or stamp `BlockPattern` assets.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;

public sealed class RaftBuilder : MonoBehaviour
{
    [SerializeField] private Landscape raft;
    [SerializeField] private BlockDefinition log;
    [SerializeField] private BlockDefinition planks;
    [SerializeField] private BlockDefinition lamp;

    private void Start()
    {
        using (raft.BatchEdits())
        {
            raft.Fill(new BoundsInt(0, 0, 0, 9, 1, 6), log);
            raft.Fill(new BoundsInt(4, 1, 1, 5, 3, 4), planks);
            raft.SetBlock(new Vector3Int(1, 1, 1), lamp);
        }
    }
}
```

Add `LandscapeStreamer` with a `TerrainGenerator` (for example `NoiseTerrainStep`) for endless terrain, raycast blocks directly against storage, persist diffs with `SaveEdits`/`LoadEdits`, and animate day/night cycles via `BlockLighting.SkyColor` with `0` mesh rebuilds.

```csharp
using reromanlee.BlockyMesher;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
if (landscape.Raycast(ray, 8f, out BlockHit hit))
{
    landscape.SetBlock(isBreaking ? hit.Block : hit.Adjacent, isBreaking ? (ushort)0 : (ushort)stone.id);
}

byte[] saved = streamer.SaveEdits();
streamer.LoadEdits(saved);
BlockLighting.SkyColor = new Color(0.14f, 0.16f, 0.30f);
```

Detailed about usage - see [USAGE.md](Documentation/USAGE.md).

### License

Made by Roman Likhadievski (reromanlee.com).

Licensed under MIT - see [LICENSE.md](LICENSE.md).
