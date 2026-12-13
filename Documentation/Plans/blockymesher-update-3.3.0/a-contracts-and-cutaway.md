### A. Contracts, RenderPass.None Occupancy, and Indoor Cutaway (Independent | Est: 1h 5m)

### Context and Approach

Scope `A` establishes the zero-dependency data contracts in `UnityPackage/Runtime/Contracts/` and the two `Landscape` primitives required by third-person diorama games:

1. Palette-indexed sub-voxel grid (`VoxelModelAsset`): stores `SizeX`, `SizeY`, `SizeZ` (`1..64`), `PixelsPerUnit` (`1..64`, default `8` so `8x8x8` = `1x1x1` scene unit and `16x8x8` = `2x1x1` double block), `Pivot`, `Color32[]` palette (`1..255` solid colors, index `0` reserved for air), and flat `byte[] Voxels` (`512 B` for an `8x8x8` station).
2. Meshless grid occupancy (`RenderPass.None = 3`): clears `BlockFlags.IsVisible` and `BlockFlags.IsOpaque` inside `BlockLookupTable` so `MeshJob` emits `0` section faces and adjacent floor/wall blocks retain their exposed faces, while `LightJob` (`allowsLight`, `emissionLevel`, `lightColor`), `CollisionJobs` (`isCollidable`), `Landscape.Raycast`, and `"BMED"` `v2` `EditJournal` persistence stay `100%` functional.
3. Zero-rebuild dollhouse roof clipping (`Landscape.CutawayLocalY`): drives `_BLOCK_CUTAWAY_ON` and `_BlockyCutawayParams` via cached `MaterialPropertyBlock`s (`0 B` GC, `0` `MeshJob` rebuilds) while filtering `Landscape.Raycast` above the cutaway plane so pointer and touch raycasts click indoor stations directly.

- [x] A1. Author VoxelModel contracts and RenderPass.None occupancy (Independent | Tier: Middle | Effort: Medium | Est: 30m)
  - Context: Locks `VoxelModelAsset`, `VoxelBuildSettings`, and `RenderPass.None` in `Contracts/` and `Blocks/` so prop meshing (`B1`) and indoor cutaway (`A2`) execute in parallel without interface drift.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Contracts/ and Blocks/`, `Entry: UnityPackage/Runtime/Contracts/RenderPass.cs`, `UnityPackage/Runtime/Contracts/VoxelModelAsset.cs` (new), `UnityPackage/Runtime/Contracts/VoxelBuildSettings.cs` (new), `UnityPackage/Runtime/Blocks/BlockLookupTable.cs`
  - Action: Add `RenderPass.None = 3` to `RenderPass.cs`; update `BlockLookupTable.cs` so `RenderPass.None` omits `BlockFlags.IsVisible` and `BlockFlags.IsOpaque` while preserving `AllowsLight`, `IsCollidable`, `EmissionLevel`, and `LightColorIndex`; author `VoxelModelAsset.cs` (`ScriptableObject` with clamped `SizeX/Y/Z` `1..64`, `PixelsPerUnit` default `8`, `Vector3 Pivot`, `Color32[] Palette`, flat `byte[] Voxels`, `GetVoxel`/`SetVoxel`, and `OnValidate` array resizing) and `VoxelBuildSettings.cs`; generate `.meta` GUIDs via `unity_package.py fix . --write`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/Contracts UnityPackage/Runtime/Blocks` exit `0`, with `RenderPass.None` keeping `IsVisible == false` and `EmissionLevel` intact.

- [ ] A2. Add zero-rebuild Landscape dollhouse Y-cutaway and filtered Raycast (Depends on: A1 | Tier: Top | Effort: High | Est: 35m)
  - Context: Hides overhead cabin roofs and walls above a target local Y in `0` section mesh rebuilds while passing raycasts through clipped blocks to indoor props.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Blocks/, Meshing/, Rendering/Shaders/, and Landscape.cs`, `Entry: UnityPackage/Runtime/Blocks/BlockRegistry.cs`, `UnityPackage/Runtime/Meshing/SectionPresenter.cs`, `UnityPackage/Runtime/Rendering/Shaders/BlockShader.shader`, `UnityPackage/Runtime/Landscape.cs`
  - Action: Add `float? CutawayLocalY` on `Landscape.cs` updating active `SectionPresenter` `MaterialPropertyBlock`s (`_BlockyCutawayParams`, `0 B` GC) and toggling `_BLOCK_CUTAWAY_ON` on `BlockRegistry` materials; add local-Y fragment clip in `BlockShader.shader` across URP Forward, URP `DepthOnly`, and Built-in RP Forward; extend `Landscape.Raycast` to ignore blocks at or above active `CutawayLocalY` unless `ignoreCutaway: true` is passed.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime` exit `0`, confirming `0` section rebuilds when `CutawayLocalY` toggles and raycast pass-through above cutaway height.
