### D. Verification Suites, Samples, Documentation, and 3.3.0 Metadata (Depends on: C2 | Est: 1h 0m)

### Context and Approach

Scope `D` verifies all `3.3.0` contracts across EditMode and PlayMode test suites on Unity `6000.5.11f1` (and `2022.3.62f3`), demonstrates a glowing `RenderPass.None` + `BlockyProp` lantern/furnace on `Samples~/Raft`, and updates UPM manifests, `Documentation/`, `blueprint-diagram` architecture assets, and modular changelogs.

- [ ] D1. Add EditMode and PlayMode tests for voxel props, RenderPass.None, and cutaway (Depends on: C2 | Tier: Middle | Effort: High | Est: 35m)
  - Context: Proves greedy face reduction, `0 B` steady-state workspace rebuilds, `RenderPass.None` light emission without section faces, `CutawayLocalY` raycast pass-through, and `.png` slice round-trips.
  - Scope & Entry: `Scope: UnityPackage/Tests/`, `Entry: UnityPackage/Tests/EditMode/VoxelMeshBuilderTests.cs` (new), `UnityPackage/Tests/EditMode/RenderPassNoneAndCutawayTests.cs` (new), `UnityPackage/Tests/PlayMode/BlockyPropPlayModeTests.cs` (new)
  - Action: Author EditMode tests covering `8x8x8` uniform/checkerboard/hollow-furnace greedy quad counts, empty-grid bounds safety, dimension clamping, `VoxelSliceStripCodec` lossless round-trip and `> 255`-color rejection, `RenderPass.None` neighbor face retention + `LightJob` propagation, and `Landscape.CutawayLocalY` raycast filtering; author PlayMode tests verifying `BlockyProp` GPU-instanced material sharing and deterministic teardown.
  - Verify: Unity CLI EditMode and PlayMode test suites on `6000.5.11f1` exit `0` with `100%` pass rate and `0` console warnings.

- [ ] D2. Update samples, documentation, and 3.3.0 changelog metadata (Depends on: D1 | Tier: Low | Effort: Medium | Est: 25m)
  - Context: Showcases `BlockyProp` and `RenderPass.None` in `Samples~/Raft` and aligns `UnityPackage/package.json`, `README.md`, `Documentation/`, and `CHANGELOG.md` for `3.3.0`.
  - Scope & Entry: `Scope: UnityPackage/package.json, Samples~/, Documentation/, README.md, CHANGELOG.md`, `Entry: UnityPackage/package.json`, `CHANGELOG.md`, `Documentation/Changelogs/BlockyMesher-3.3.0.md` (new), `Documentation/FEATURES.md`
  - Action: Bump `UnityPackage/package.json` to `3.3.0`; document `BlockyProp`, `VoxelModelAsset`, `VoxelSculptorWindow`, `RenderPass.None`, and `CutawayLocalY` across `README.md`, `Documentation/FEATURES.md`, `Documentation/ARCHITECTURE.md` (updating `Documentation/Assets/` `.svg` overview if needed under `blueprint-diagram`), and `Documentation/USAGE.md`; add `Documentation/Changelogs/BlockyMesher-3.3.0.md` and `CHANGELOG.md` entry.
  - Verify: `unity_package.py check --require-package`, `repository_workflow.py check --require-feature-branch`, `blueprint_diagram.py check`, `solve_together.py check`, `clean_markdown.py check`, `clean_text.py check`, `encode_text.py check`, and `line_endings.py check` exit `0`.
