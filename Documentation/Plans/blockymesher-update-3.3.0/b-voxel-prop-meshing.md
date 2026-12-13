### B. Burst 3-Axis Greedy Voxel Prop Mesher and Dual-RP Shader (Depends on: A1 | Est: 1h 35m)

### Context and Approach

Scope `B` adds the isolated `UnityPackage/Runtime/Props/` branch (`Props -> { Common, Contracts }`, `0` sibling imports) plus the dual-RP GPU-instanced `PropShader.shader` and root `BlockyProp` component:

1. Burst 3-axis greedy merging (`VoxelMeshJob`): sweeps `+X, -X, +Y, -Y, +Z, -Z` slice planes, culls internal touching sub-voxel faces, and merges coplanar adjacent faces sharing identical palette `Color32` into maximal rectangles written into `20`-byte `VoxelVertex` (`float3 Position`, `byte4 NormalAndShade`, `Color32 Color`) with `16`-bit indices.
2. Unified sky/block lighting and `0` texture dependencies: `PropShader.shader` (`#pragma target 3.5`, `#pragma multi_compile_instancing`) shades `VoxelVertex.Color` directly against `_BlockySkyColor`, `_BlockyDarkestLightColor`, per-instance `MaterialPropertyBlock` `_BlockLightColor` / `_SkyLightLevel`, and `_BlockyCutawayParams` so raft stations (`Furnace`, `Bed`, `Lantern`) and socketed character 3D gear (`StrawHat`, `Backpack`) share `1` instanced material across URP and Built-in RP.

- [x] B1. Implement Burst 3-axis greedy VoxelMeshJob, VoxelMeshWorkspace, and VoxelMeshBuilder (Depends on: A1 | Tier: Top | Effort: Extra | Est: 50m)
  - Context: Converts `8x8x8` stations, `16x8x8` double-block props, and socketed 3D character accessories into watertight greedy vertex-color meshes with `0 B` steady-state workspace allocation.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Props/`, `Entry: UnityPackage/Runtime/Props/VoxelVertex.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshJob.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshWorkspace.cs` (new), `UnityPackage/Runtime/Props/VoxelMeshBuilder.cs` (new)
  - Action: Author `20`-byte `VoxelVertex`; implement `[BurstCompile(CompileSynchronously = true)]` `VoxelMeshJob` performing 6-direction neighbor culling, 2D slice greedy color-run merging, `1f / PixelsPerUnit` scaling around `Pivot`, and tight `Bounds` computation into `Mesh.MeshData`; wrap in pooled `IDisposable` `VoxelMeshWorkspace` and stateless `VoxelMeshBuilder.Build`; generate `.meta` files via `unity_package.py fix . --write`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/Props` exit `0`, and an `8x8x8` uniform solid model merges from `384` naive quads down to `6` quads (`12` triangles, `24` vertices).

- [ ] B2. Implement dual-RP GPU-instanced PropShader and BlockyProp component (Depends on: A2, B1 | Tier: Middle | Effort: High | Est: 45m)
  - Context: Renders prebaked or runtime 3D voxel props through `1` shared GPU-instanced material synced with global sky/cave colors, local block light, and indoor `CutawayLocalY`.
  - Scope & Entry: `Scope: UnityPackage/Runtime/Rendering/Shaders/ and Runtime/ root`, `Entry: UnityPackage/Runtime/Rendering/Shaders/PropShader.shader` (new), `UnityPackage/Runtime/BlockyProp.cs` (new)
  - Action: Author `PropShader.shader` (`reromanlee/BlockyMesher/Prop`, URP Forward + `DepthOnly` and Built-in RP Forward) applying directional face shading, `_BlockySkyColor * _SkyLightLevel`, `_BlockLightColor`, `_BlockyDarkestLightColor`, and `_BLOCK_CUTAWAY_ON` local-Y clipping; implement `BlockyProp.cs` (`[ExecuteAlways]`, shared material cache, `PrebakedMesh` and `VoxelModelAsset` binding, `MaterialPropertyBlock` tint/light/cutaway setters, and `GraphicsDeviceType.Null` headless guard).
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Runtime/BlockyProp.cs UnityPackage/Runtime/Rendering/Shaders/PropShader.shader` exit `0` with `0` horizontal branch imports.
