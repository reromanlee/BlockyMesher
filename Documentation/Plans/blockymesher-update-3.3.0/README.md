### BlockyMesher Update 3.3.0 Plan

- Status: In Progress (7/8 tasks complete | Next: D2)
- Total Estimate: 5h 0m (Remaining: 25m)
- Execution Mode: Parallel waves via Coordinator (`A2` and `B1` write-disjoint after `A1`; `C1` write-disjoint from `A2` and `B2`)
- Delivery: 1 PR (`feature: voxel props` -> `A, B, C, D`)
- Goal: Deliver `BlockyMesher` `3.3.0` with palette-indexed `3D` volumetric sub-voxel prop models (`VoxelModelAsset` at default `8` pixels per unit, Burst `3`-axis greedy vertex-color `VoxelMeshJob`, GPU-instanced dual-RP `PropShader.shader` synced to `_BlockySkyColor` and `_BlockyDarkestLightColor`, and `BlockyProp`), `RenderPass.None` light-passing/emitting grid occupancy blocks, zero-rebuild indoor dollhouse Y-cutaway (`Landscape.CutawayLocalY` and `Raycast` height filtering), and an interactive Editor `3D` Pixel Sculptor (`VoxelSculptorWindow` and `VoxelMeshBaker`).

### Stack

- Runtime and Language: Unity `2022.3` LTS through Unity `6+` (`2022.3.62f3` and `6000.5.11f1` with `WebGLSupport` and `AndroidPlayer`), C# `9.0` (`AllowUnsafeBlocks: false`), HLSL Shader Target `3.5` (`WebGL 2`, OpenGL ES `3.0+`, Vulkan, Metal, D3D11/12) across URP `14.0.0+` and Built-in RP
- Libraries: `com.unity.burst` (`1.8.18+`), `com.unity.collections` (`1.2.4+`), `com.unity.mathematics` (`1.2.6+`), `com.unity.modules.physics`
- Verification: `solve_together.py check`, `unity_package.py check --require-package`, `harden_rules.py check --strict`, `repository_workflow.py check --require-feature-branch`, `blueprint_diagram.py check`, `clean_markdown.py check`, `clean_text.py check`, `encode_text.py check`, `line_endings.py check`, `agent_automation.py check`, plus Unity EditMode and PlayMode test suites on `6000.5.11f1`
- Active Skills: `solve-together`, `sanity-check`, `unity-package`, `implement-flawless`, `composite-hierarchy`, `naming-things`, `harden-rules`, `repository-workflow`, `blueprint-diagram`, `clean-markdown`, `clean-text`, `dense-text`, `encode-text`, `line-endings`, `agent-automation`

### Locked Decisions and Invariants

1. Sub-voxel model contract (`VoxelModelAsset` in `Contracts/`): palette-indexed `3D` grid (`SizeX`, `SizeY`, `SizeZ` in `1..64`, `PixelsPerUnit` in `1..64` defaulting to `8`, `Pivot`, `Color32[]` palette up to `255` solid colors with `0` = air, and flat `byte[]` `Voxels`). Supports `8x8x8` single-block stations, `16x8x8` two-block beds, `8x16x8` doors, and socketed `3D` character hats/backpacks with `0` texture PNG dependencies; rejected per-prop texture atlases to keep `0 B` texture download bloat and `1` shared GPU-instanced material across all props and gear.
2. Burst `3`-axis greedy vertex-color meshing (`Props/`): `VoxelMeshJob` (`[BurstCompile(CompileSynchronously = true)]`) culls internal touching sub-voxel faces across `6` directions and merges coplanar adjacent faces sharing identical `Color32` into `20`-byte `VoxelVertex` (`float3 Position`, `byte4 NormalAndShade`, `Color32 Color`) with `16`-bit indices and `0 B` steady-state workspace allocation via `VoxelMeshWorkspace`. Ahead-of-time baked `.asset` meshes keep `isReadable = true` in Editor so `com.reromanlee.meshoutline` prebakes smoothed-normal stencil outlines at `0` runtime CPU cost.
3. Invisible grid occupancy (`RenderPass.None = 3`): clears `BlockFlags.IsVisible` and `BlockFlags.IsOpaque` in `BlockLookupTable` so `MeshJob` emits `0` section faces and neighboring floor/wall blocks retain their exposed quads, while `LightJob` (`allowsLight`, `emissionLevel`, `lightColor`), `CollisionJobs` (`isCollidable`), `Landscape.Raycast`, and `"BMED"` `v2` `EditJournal` persistence remain `100%` active.
4. Zero-rebuild indoor dollhouse cutaway (`Landscape.CutawayLocalY`): `float? CutawayLocalY` (default `null`) enables `_BLOCK_CUTAWAY_ON` and sets `_BlockyCutawayParams` via cached `MaterialPropertyBlock` (`0 B` GC, `0` `MeshJob` rebuilds) across `BlockShader.shader` and `PropShader.shader`, clipping fragments above `CutawayLocalY` and skipping clipped blocks in `Landscape.Raycast`.
5. Downward `CompositeHierarchy` and headless safety: `Props/` depends strictly on `Common/` and `Contracts/`; root `BlockyProp.cs` and `Landscape.cs` compose `Props/`, `Rendering/`, and `Meshing/` downward with `0` horizontal sibling imports and full `GraphicsDeviceType.Null` guards.
6. Out of Scope: per-vertex skeletal skinning weights inside `VoxelModelAsset` (articulated characters attach rigid `BlockyProp` gear to bone sockets), runtime animation clips, and multi-node `.vox` scene-graph hierarchy parsing beyond single-grid `.png` slice strips.

### Scoped File Map

- Primary Scope: `UnityPackage/Runtime/`, `UnityPackage/Editor/`, `UnityPackage/Tests/`, `UnityPackage/Samples~/`, `Documentation/`, `README.md`, `CHANGELOG.md`
- Entry Points: `UnityPackage/Runtime/Contracts/VoxelModelAsset.cs`, `UnityPackage/Runtime/Contracts/RenderPass.cs`, `UnityPackage/Runtime/Props/VoxelMeshJob.cs`, `UnityPackage/Runtime/Rendering/Shaders/PropShader.shader`, `UnityPackage/Runtime/BlockyProp.cs`, `UnityPackage/Runtime/Landscape.cs`, `UnityPackage/Editor/VoxelSculptorWindow.cs`, `UnityPackage/Editor/VoxelMeshBaker.cs`

### Automation Tools

- Tools Used: `C:/Program Files/Python315/python.exe` running `solve_together.py`, `unity_package.py`, `harden_rules.py`, `repository_workflow.py`, `blueprint_diagram.py`, `clean_markdown.py`, `clean_text.py`, `encode_text.py`, `line_endings.py`, `agent_automation.py`, plus scratch-isolated `run_unity_tests.py` wrapping Unity `6000.5.11f1` EditMode and PlayMode CLI runs.
- Promotion Candidates: `run_unity_tests.py` (synchronous Windows `Unity.exe` test runner with NUnit XML summary and compiler/shader warning scan) for promotion into `UnityPackage/scripts/`.
- Bottlenecks and Permission Gaps: `.git/` ref mutations and Unity CLI runs require `BypassSandbox: true` on Windows (`SessionStart` confirmed `delivery` profile); invoking GUI-subsystem `Unity.exe` directly from `pwsh` returns immediately without waiting, requiring Python `subprocess.run` synchronization.

### Priority Scopes

| Scope | File | Dependency | Status | Est | Notes |
| --- | --- | --- | --- | --- | --- |
| `A` | [a-contracts-and-cutaway.md](a-contracts-and-cutaway.md) | `Independent` | `Complete (2/2)` | `1h 5m` | `VoxelModelAsset`, `RenderPass.None` occupancy, and zero-rebuild `CutawayLocalY`. |
| `B` | [b-voxel-prop-meshing.md](b-voxel-prop-meshing.md) | `Depends on: A1` | `Complete (2/2)` | `1h 35m` | Burst `3`-axis greedy `VoxelMeshJob`, dual-RP `PropShader`, and `BlockyProp`. |
| `C` | [c-editor-voxel-sculptor.md](c-editor-voxel-sculptor.md) | `Depends on: B1` | `Complete (2/2)` | `1h 20m` | `VoxelMeshBaker`, `.png` slice-strip codec, and `VoxelSculptorWindow`. |
| `D` | [d-verification-and-release.md](d-verification-and-release.md) | `Depends on: C2` | `In Progress (1/2)` | `1h 0m` | EditMode/PlayMode test suites, `Samples~/Raft` showcase, and `3.3.0` metadata. |
