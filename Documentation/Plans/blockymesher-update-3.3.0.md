### BlockyMesher Update 3.3.0 Plan

- Status: Awaiting Approval (0/8 tasks complete | Next: A1)
- Total Estimate: 5h 0m (Remaining: 5h 0m)
- Execution Mode: Parallel waves via Coordinator (`A2` and `B1` write-disjoint after `A1`; `C1` write-disjoint from `A2`/`B2`)
- Delivery: 1 PR (`feature: voxel props` -> `A, B, C, D`)
- Goal: Deliver `BlockyMesher` `3.3.0` with 3D volumetric sub-voxel prop models (`VoxelModelAsset` at configurable `PixelsPerUnit` default `8`, Burst 3-axis greedy vertex-color `VoxelMeshJob`, GPU-instanced dual-RP `PropShader.shader` synced to `_BlockySkyColor` and `_BlockyDarkestLightColor`, and `BlockyProp`), `RenderPass.None` invisible grid occupancy blocks preserving `LightJob` emission and `EditJournal` persistence without culling neighbor solid faces, zero-rebuild indoor dollhouse Y-cutaway (`Landscape.CutawayLocalY` and `Raycast` height filtering), and an interactive Editor 3D Pixel Sculptor window (`VoxelSculptorWindow` and `VoxelMeshBaker`).

### Stack

- Runtime and Language: Unity `2022.3` LTS through Unity `6+` (`2022.3.62f3` and `6000.5.11f1` with `WebGLSupport` and `AndroidPlayer`), C# `9.0` (`AllowUnsafeBlocks: false`), HLSL Shader Target `3.5` (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12) across URP `14.0.0+` and Built-in RP
- Libraries: `com.unity.burst` (`1.8.18+`), `com.unity.collections` (`1.2.4+`), `com.unity.mathematics` (`1.2.6+`), `com.unity.modules.physics`
- Verification: `solve_together.py check`, `unity_package.py check --require-package`, `harden_rules.py check --strict`, `repository_workflow.py check --require-feature-branch`, `clean_markdown.py check`, `clean_text.py check`, `encode_text.py check`, `line_endings.py check`, `agent_automation.py check`, plus Unity EditMode and PlayMode test suites on `2022.3.62f3` and `6000.5.11f1`
- Active Skills: `solve-together`, `sanity-check`, `unity-package`, `implement-flawless`, `composite-hierarchy`, `naming-things`, `harden-rules`, `repository-workflow`, `clean-markdown`, `clean-text`, `dense-text`, `encode-text`, `line-endings`, `agent-automation`

### Locked Decisions and Invariants

1. Sub-voxel model contract (`VoxelModelAsset` in `Contracts/`): palette-indexed 3D voxel grid (`SizeX`, `SizeY`, `SizeZ` in `1..64`, `PixelsPerUnit` in `1..64` defaulting to `8`, normalized/texel-snapped `Pivot`, `Color32[]` palette up to `255` entries where `0` = empty air and `1..255` = solid colored pixel, and flat `byte[]` `Voxels` of length `SizeX * SizeY * SizeZ`). Supports `8x8x8` 1-block stations, `16x8x8` 2-block beds, `8x16x8` doors, and `9x9` or `10x10` pixel-expanded character clothing over an `8`-pixel rig with `0` texture PNG dependencies; rejected per-prop texture atlases to keep `0 B` texture download bloat and `1` shared GPU-instanced material across all props and outfits.
2. Burst 3-axis greedy vertex-color meshing (`Props/`): `VoxelMeshJob` (`[BurstCompile(CompileSynchronously = true)]`) culls internal touching sub-voxel faces across `6` directions and greedily merges coplanar adjacent faces sharing identical `Color32` into maximal rectangles written into `20`-byte `VoxelVertex` (`float3 Position`, `UNorm8x4 NormalAndShade`, `Color32 Color`) with `16`-bit indices and `0 B` steady-state workspace allocation via reusable `VoxelMeshWorkspace`. Ahead-of-time baked `.asset` meshes keep `isReadable = true` in Editor so `com.reromanlee.meshoutline` prebakes smoothed-normal stencil outlines at `0` runtime CPU cost.
3. Invisible grid occupancy (`RenderPass.None = 3`): blocks assigned `RenderPass.None` clear `BlockFlags.IsVisible` and `BlockFlags.IsOpaque` in `BlockLookupTable` so `MeshJob` emits `0` section faces and neighboring solid blocks retain their exposed floor/wall quads, while `LightJob` (`allowsLight`, `emissionLevel`, `lightColor`), `CollisionJobs` (`isCollidable`), `Landscape.Raycast`, and `"BMED"` `v2` `EditJournal` persistence remain `100%` active.
4. Zero-rebuild indoor dollhouse cutaway (`Landscape.CutawayLocalY`): each `Landscape` exposes `float? CutawayLocalY` (default `null`, disabled with `0` shader keyword cost). Setting a finite local Y enables `_BLOCK_CUTAWAY_ON` and sets `_BlockyCutawayLocalY` via cached `MaterialPropertyBlock` (`0 B` GC, `0` `MeshJob` rebuilds) across `BlockShader.shader` and `PropShader.shader`, clipping fragments above `CutawayLocalY` and filtering `Landscape.Raycast` hits with `hit.BlockPosition.y >= Mathf.CeilToInt(cutawayLocalY)` so third-person diorama clicks pass straight through hidden roofs.
5. Downward `CompositeHierarchy` and headless safety: `Props/` depends only on `Common/` and `Contracts/`; root `BlockyProp.cs` and `Landscape.cs` compose `Props/`, `Rendering/`, and `Meshing/` downward with `0` sibling-to-sibling imports and full `GraphicsDeviceType.Null` guards.
6. Out of Scope: skeletal skinning weights inside `VoxelModelAsset` (articulated characters attach rigid `BlockyProp` meshes per limb bone), runtime skeletal animation clips, and `.vox` third-party multi-scene chunk hierarchy parsing beyond single-grid PNG slice strips.

### Scoped File Map

- Primary Scope: `UnityPackage/Runtime/`, `UnityPackage/Editor/`, `UnityPackage/Tests/`, `UnityPackage/Samples~/`, `Documentation/`, `README.md`, `CHANGELOG.md`
- Entry Points: `UnityPackage/Runtime/Contracts/VoxelModelAsset.cs`, `UnityPackage/Runtime/Contracts/RenderPass.cs`, `UnityPackage/Runtime/Props/VoxelMeshJob.cs`, `UnityPackage/Runtime/Rendering/Shaders/PropShader.shader`, `UnityPackage/Runtime/BlockyProp.cs`, `UnityPackage/Runtime/Landscape.cs`, `UnityPackage/Editor/VoxelSculptorWindow.cs`, `UnityPackage/Editor/VoxelMeshBaker.cs`

### Automation Tools

- Tools Used: `C:/Program Files/Python315/python.exe` running `solve_together.py`, `unity_package.py`, `harden_rules.py`, `repository_workflow.py`, `clean_markdown.py`, `clean_text.py`, `encode_text.py`, `line_endings.py`, and `agent_automation.py`.
- Promotion Candidates: None (planned before Phase 4; evaluate `VoxelSliceStripCodec` CLI verification helper during execution).
- Bottlenecks and Permission Gaps: `.git/` ref mutations (`git fetch`, `git pull`, `git switch`, `git commit`) and Unity CLI runs require `BypassSandbox: true` on Windows; `SessionStart` confirmed `delivery` profile.

### A. Contracts, RenderPass.None Occupancy, and Indoor Cutaway (Independent | Est: 1h 5m)

- [ ] A1. Author VoxelModel contracts and RenderPass.None occupancy (Independent | Tier: Middle | Effort: Medium | Est: 30m)
  - Context: Locks `VoxelModelAsset`, `VoxelBuildSettings`, and `RenderPass.None` in `Contracts/` and `Blocks/` so prop meshing (`B1`) and indoor cutaway (`A2`) can proceed in parallel without contract drift.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Contracts/ and Blocks/`, `Entry: UnityPackage/Runtime/Contracts/RenderPass.cs`, `UnityPackage/Runtime/Contracts/VoxelModelAsset.cs` (new), `UnityPackage/Runtime/Contracts/VoxelBuildSettings.cs` (new), `UnityPackage/Runtime/Blocks/BlockLookupTable.cs`
  - Action: Add `RenderPass.None = 3` to `RenderPass.cs`; update `BlockLookupTable.cs` so `RenderPass.None` omits `BlockFlags.IsVisible` and `BlockFlags.IsOpaque` while preserving `AllowsLight`, `IsCollidable`, `EmissionLevel`, and `LightColorIndex`; create `VoxelModelAsset.cs` (`ScriptableObject` storing clamped `SizeX/Y/Z` `1..64`, `PixelsPerUnit` default `8`, `Vector3 Pivot`, `Color32[] Palette`, flat `byte[] Voxels`, `GetVoxel`/`SetVoxel`, and `OnValidate` resizing) and `VoxelBuildSettings.cs`; generate `.meta` files via `unity_package.py fix . --write`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/Contracts UnityPackage/Runtime/Blocks` exit `0`, with `RenderPass.None` keeping `IsVisible == false` and `EmissionLevel` intact.

- [ ] A2. Add zero-rebuild Landscape dollhouse Y-cutaway and filtered Raycast (Depends on: A1 | Tier: Top | Effort: High | Est: 35m)
  - Context: Enables third-person diorama games to hide cabin roofs and walls above a target local Y in `0` mesh rebuilds while allowing pointer and touch raycasts to click indoor stations directly (Invariant 4).
  - Scope & Entry: `Scope: UnityPackage/Runtime/Blocks/, Meshing/, Rendering/Shaders/, and Landscape.cs`, `Entry: UnityPackage/Runtime/Blocks/BlockRegistry.cs`, `UnityPackage/Runtime/Meshing/SectionPresenter.cs`, `UnityPackage/Runtime/Rendering/Shaders/BlockShader.shader`, `UnityPackage/Runtime/Landscape.cs`
  - Action: Add `float? CutawayLocalY` property on `Landscape.cs` updating active `SectionPresenter` `MaterialPropertyBlock`s (`_BlockyCutawayParams`, `0 B` GC) and toggling `_BLOCK_CUTAWAY_ON` on `BlockRegistry` materials when active; add fragment clip in `BlockShader.shader` (URP Forward, URP `DepthOnly`, and Built-in RP Forward) discarding fragments above `_BlockyCutawayParams.x` when enabled; extend `Landscape.Raycast` to skip blocks at or above active `CutawayLocalY` (with an overload parameter `ignoreCutaway = false`).
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime` exit `0`, confirming `0` section rebuilds when `CutawayLocalY` changes and raycast skip above cutaway height.

### B. Burst 3-Axis Greedy Voxel Prop Mesher and Dual-RP Shader (Depends on: A1 | Est: 1h 35m)

- [ ] B1. Implement Burst 3-axis greedy VoxelMeshJob, VoxelMeshWorkspace, and VoxelMeshBuilder (Depends on: A1 | Tier: Top | Effort: Extra | Est: 50m)
  - Context: Converts `8x8x8`, `16x8x8`, and clothing `VoxelModelAsset` grids into minimal watertight vertex-color meshes with `0 B` steady-state workspace allocation and `0` texture dependencies (Invariants 1 and 2).
  - Scope & Entry: `Scope: UnityPackage/Runtime/Props/`, `Entry: UnityPackage/Runtime/Props/VoxelVertex.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshJob.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshWorkspace.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshBuilder.cs` (new)
  - Action: Create `20`-byte `VoxelVertex` (`float3 Position`, `byte4 NormalAndShade`, `Color32 Color`); implement Burst `VoxelMeshJob` sweeping `+X, -X, +Y, -Y, +Z, -Z` slices, culling internal occupied neighbors, greedily merging coplanar adjacent cells with matching palette `Color32`, scaling by `1f / PixelsPerUnit` around `Pivot`, and computing tight `Bounds` into `Mesh.MeshData`; wrap in reusable `IDisposable` `VoxelMeshWorkspace` and stateless `VoxelMeshBuilder.Build`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/Props` exit `0`, and a uniform `8x8x8` single-color cube merges from `384` naive quads down to `6` quads (`12` triangles, `24` vertices).

- [ ] B2. Implement dual-RP GPU-instanced PropShader and BlockyProp component (Depends on: A2, B1 | Tier: Middle | Effort: High | Est: 45m)
  - Context: Renders all baked or runtime 3D voxel props and character clothing through `1` shared GPU-instanced material synced with `_BlockySkyColor`, `_BlockyDarkestLightColor`, local block-light tint, and indoor `CutawayLocalY`.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Rendering/Shaders/ and Runtime/ root`, `Entry: UnityPackage/Runtime/Rendering/Shaders/PropShader.shader` (new), `UnityPackage/Runtime/BlockyProp.cs` (new)
  - Action: Author `PropShader.shader` (`reromanlee/BlockyMesher/Prop`, `#pragma target 3.5`, `#pragma multi_compile_instancing`, URP Forward + `DepthOnly` and Built-in RP Forward) shading `VoxelVertex.Color` with directional face shade, `_BlockySkyColor * _SkyLightLevel`, `_BlockLightColor`, `_BlockyDarkestLightColor`, and optional `_BlockyCutawayParams`; implement `BlockyProp.cs` (`[ExecuteAlways]`, shared material cache, `PrebakedMesh` or `VoxelModelAsset` binding, `MaterialPropertyBlock` tint/light/cutaway properties, and `GraphicsDeviceType.Null` headless guard).
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/BlockyProp.cs UnityPackage/Runtime/Rendering/Shaders/PropShader.shader` exit `0` with `0` horizontal branch imports.

### C. Editor 3D Pixel Sculptor, Mesh Baker, and PNG Slice Importer (Depends on: B1 | Est: 1h 20m)

- [ ] C1. Build VoxelMeshBaker and PNG slice-strip import and export (Depends on: B1 | Tier: Middle | Effort: Medium | Est: 30m)
  - Context: Bakes `VoxelModelAsset` assets into persistent `Mesh` `.asset` files (keeping Editor readability for ahead-of-time `MeshOutline` baking) and exchanges horizontal `SizeX * SizeZ` by `SizeY` PNG slice strips with external pixel editors.
  - Scope & Entry: `Scope: UnityPackage/Editor/`, `Entry: UnityPackage/Editor/VoxelMeshBaker.cs` (new), `UnityPackage/Editor/VoxelSliceStripCodec.cs` (new)
  - Action: Implement `VoxelMeshBaker` (`Assets/Create/BlockyMesher/Bake 3D Voxel Prop Mesh` updating existing `Mesh` `.asset` GUIDs in place via `EditorUtility.CopySerialized` so prefab references and `MeshOutline` bakes never break) and `VoxelSliceStripCodec` (lossless import/export between `VoxelModelAsset` and `Texture2D` / `.png` horizontal Y-slice strips with automatic `<= 255`-color palette quantization and overflow error reporting).
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Editor/VoxelMeshBaker.cs UnityPackage/Editor/VoxelSliceStripCodec.cs` exit `0`.

- [ ] C2. Build interactive VoxelSculptorWindow 3D pixel editor (Depends on: B2, C1 | Tier: Top | Effort: High | Est: 50m)
  - Context: Allows artists and designers to sculpt, erase, paint, mirror, layer-slice, and preview `8x8x8` or `16x8x8` props and `9x9` outfits directly inside Unity Editor with `1`-click `.asset` mesh baking (`User Question 3`).
  - Scope & Entry: `Scope: UnityPackage/Editor/`, `Entry: UnityPackage/Editor/VoxelSculptorWindow.cs` (new), `UnityPackage/Editor/VoxelModelAssetEditor.cs` (new)
  - Action: Implement `Window/BlockyMesher/3D Voxel Sculptor` (`VoxelSculptorWindow`) and Inspector `"Open in 3D Sculptor"` / `"Bake Mesh Asset"` buttons (`VoxelModelAssetEditor`) featuring interactive orbit `PreviewRenderUtility` viewport, voxel face ray-picking (`Add`, `Erase`, `Paint`, `Eyedropper`, `BoxFill`), `X`/`Z` symmetry toggles, Y-layer isolation slider, palette swatch management, full `Undo.RecordObject` integration, and one-click `VoxelMeshBaker.BakeAsset`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Editor/VoxelSculptorWindow.cs UnityPackage/Editor/VoxelModelAssetEditor.cs` exit `0` with `0` runtime assembly leaks.

### D. Verification Suites, Samples, Documentation, and 3.3.0 Metadata (Depends on: C2 | Est: 1h 0m)

- [ ] D1. Add EditMode and PlayMode tests for voxel props, RenderPass.None, and cutaway (Depends on: C2 | Tier: Middle | Effort: High | Est: 35m)
  - Context: Proves greedy reduction, `0 B` steady-state workspace rebuild allocations, `RenderPass.None` neighbor face retention and `LightJob` emission, `CutawayLocalY` raycast filtering, and PNG slice round-trips.
  - Scope & Entry: `Scope: UnityPackage/Tests/`, `Entry: UnityPackage/Tests/EditMode/VoxelMeshBuilderTests.cs` (new), `UnityPackage/Tests/EditMode/RenderPassNoneAndCutawayTests.cs` (new), `UnityPackage/Tests/PlayMode/BlockyPropPlayModeTests.cs` (new)
  - Action: Author EditMode tests covering `8x8x8` uniform/checkerboard/hollow furnace greedy quad counts, empty-grid bounds safety, out-of-range dimension validation, `VoxelSliceStripCodec` round-trip and `> 255`-color rejection, `RenderPass.None` light emission without section faces, and `Landscape.CutawayLocalY` raycast pass-through; author PlayMode tests verifying `BlockyProp` shared material instancing and teardown cleanup.
  - Verify: Unity CLI EditMode and PlayMode test runs on `6000.5.11f1` (and `2022.3.62f3` when available) exit `0` with `100%` test pass rate and `0` console warnings.

- [ ] D2. Update samples, documentation, and 3.3.0 changelog metadata (Depends on: D1 | Tier: Low | Effort: Medium | Est: 25m)
  - Context: Showcases a lit `8x8x8` lantern/furnace prop on `Samples~/Raft` and aligns `package.json`, `README.md`, `Documentation/`, and `CHANGELOG.md` for `3.3.0`.
  - Scope & Entry: `Scope: UnityPackage/package.json, Samples~/, Documentation/, README.md, CHANGELOG.md`, `Entry: UnityPackage/package.json`, `CHANGELOG.md`, `Documentation/Changelogs/BlockyMesher-3.3.0.md` (new), `Documentation/FEATURES.md`
  - Action: Bump `UnityPackage/package.json` to `3.3.0`; document `BlockyProp`, `VoxelModelAsset`, `VoxelSculptorWindow`, `RenderPass.None`, and `CutawayLocalY` across `README.md`, `Documentation/FEATURES.md`, `Documentation/ARCHITECTURE.md`, and `Documentation/USAGE.md`; add `Documentation/Changelogs/BlockyMesher-3.3.0.md` and `CHANGELOG.md` row.
  - Verify: `unity_package.py check --require-package`, `repository_workflow.py check --require-feature-branch`, `solve_together.py check`, `clean_markdown.py check`, `clean_text.py check`, `encode_text.py check`, and `line_endings.py check` exit `0`.
