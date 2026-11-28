### What's new

1. Initial `BlockyMesher` release built on the Unity Job System and Burst for standalone block objects (`Landscape`) and streamed endless worlds (`LandscapeStreamer`).
2. Added deterministic column generation (`TerrainGenerator`, `GenerationStep`, `NoiseTerrainStep`) with layered simplex hills and optional 3D simplex caves.
3. Added Burst-compiled lighting (`LightJob`), meshing (`MeshJob`), mesh collider merging (`CollisionMeshJob`), PhysX cooking (`CookColliderJob`), and box collider merging (`BoxMergeJob`).
4. Added smooth skylight and colored block light (`0..7` attenuation, up to `16` light colors per registry) with runtime `BlockLighting.SkyColor` control without mesh rebuilds.
5. Added `256`-case prebaked ambient occlusion tiles (`AmbientOcclusionBaker`), `12`-byte packed vertices, `16`-bit index buffers where fits, and opaque/cutout/transparent render passes over `Texture2DArray`s.
6. Added per-section edit persistence across streaming unloads, `BlockPattern` Scene view previews, DDA voxel raycasting, `CrackOverlay`, Editor stats window, runtime stats overlay, benchmarks, and `InfiniteTerrain` and `Raft` samples.
