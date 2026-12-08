### What's new

1. Added a seamless `16x16` neutral grayscale pixel-art water texture (`Samples~/Raft/Water.png`), dual-RP `Samples~/Raft/Water.shader` (`URP` and Built-in RP with fog and `_BlockySkyColor`), `400x400` voxel-scale tiling in `Water.mat`, and `0 B` GC ripple drift in `Water.cs`.
2. Added GPU pixel-readback regression tests in `RenderingTests.cs` (`NonGreedyAndGreedyQuadrantUvsMatchWithoutShear` and `AmbientOcclusionShadowAlignsWithOccludingEdge`) plus `RenderRaftShowcase` in `PreviewRenderer.cs`, and refreshed `Documentation/Assets/` and `.github/social-preview.png`.

### Bugfixes

1. Fixed non-greedy block UV unpacking in both URP and Built-in RP SubShaders of `BlockShader.shader`, replacing Z-order bit decoding (`corner & 1u`, `(corner >> 1u) & 1u`) with clockwise `FaceFrame` corner decoding (`0=(0,0)`, `1=(0,1)`, `2=(1,1)`, `3=(1,0)`) to eliminate diagonal face shearing and restore exact ambient occlusion shadow alignment across all six faces.
