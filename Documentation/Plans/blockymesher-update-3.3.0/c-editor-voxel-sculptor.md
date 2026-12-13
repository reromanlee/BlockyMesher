### C. Editor 3D Pixel Sculptor, Mesh Baker, and PNG Slice Codec (Depends on: B1 | Est: 1h 20m)

### Context and Approach

Scope `C` delivers zero-runtime-cost ahead-of-time `.asset` mesh baking and direct in-Unity 3D pixel sculpting inside `UnityPackage/Editor/`:

1. GUID-safe ahead-of-time baking (`VoxelMeshBaker`): updates existing `Mesh` `.asset` files in place via `EditorUtility.CopySerialized` while keeping `isReadable = true` in Editor so prefab links stay intact and `com.reromanlee.meshoutline` bakes smoothed-normal stencil outlines ahead of time (`0` runtime outline bake overhead).
2. External round-trip and interactive sculpting (`VoxelSliceStripCodec` and `VoxelSculptorWindow`): imports/exports lossless horizontal Y-slice `.png` strips (`(SizeX * SizeY) x SizeZ`) for Aseprite/MagicaVoxel workflows and provides an interactive `PreviewRenderUtility` 3D voxel viewport inside Unity Editor with full `Undo` support.

- [x] C1. Build VoxelMeshBaker and PNG slice-strip import and export (Depends on: B1 | Tier: Middle | Effort: Medium | Est: 30m)
  - Context: Enables zero-runtime-extrusion `Mesh` `.asset` baking compatible with ahead-of-time `MeshOutline` caches plus lossless `.png` slice exchange.
  - Scope & Entry: `Scope: UnityPackage/Editor/`, `Entry: UnityPackage/Editor/VoxelMeshBaker.cs` (new), `UnityPackage/Editor/VoxelSliceStripCodec.cs` (new)
  - Action: Implement `VoxelMeshBaker` (`Assets/Create/BlockyMesher/Bake 3D Voxel Prop Mesh` updating existing `Mesh` `.asset` GUIDs in place via `EditorUtility.CopySerialized`) and `VoxelSliceStripCodec` (bidirectional conversion between `VoxelModelAsset` and horizontal Y-slice `Texture2D`/`.png` strips with deterministic `<= 255`-color palette indexing and overflow error reporting).
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Editor/VoxelMeshBaker.cs UnityPackage/Editor/VoxelSliceStripCodec.cs` exit `0`.

- [x] C2. Build interactive VoxelSculptorWindow 3D pixel editor (Depends on: B2, C1 | Tier: Top | Effort: High | Est: 50m)
  - Context: Lets designers sculpt, paint, mirror, slice, and bake `8x8x8` stations, `16x8x8` beds, and `3D` character hats/gear directly inside Unity Editor.
  - Scope & Entry: `Scope: UnityPackage/Editor/`, `Entry: UnityPackage/Editor/VoxelSculptorWindow.cs` (new), `UnityPackage/Editor/VoxelModelAssetEditor.cs` (new)
  - Action: Implement `Window/BlockyMesher/3D Voxel Sculptor` (`VoxelSculptorWindow`) and custom Inspector buttons (`VoxelModelAssetEditor`) providing orbit/pan/zoom `PreviewRenderUtility` rendering, sub-voxel ray-picking (`Add`, `Erase`, `Paint`, `Eyedropper`, `BoxFill`), `X`/`Z` mirror symmetry toggles, Y-layer isolation slider, palette swatch editor, `Undo.RecordObject` history, and `1`-click `VoxelMeshBaker.BakeAsset`.
  - Verify: `unity_package.py check --require-package` and `clean_text.py check UnityPackage/Editor/VoxelSculptorWindow.cs UnityPackage/Editor/VoxelModelAssetEditor.cs` exit `0` with `0` Editor references leaking into `Runtime`.
