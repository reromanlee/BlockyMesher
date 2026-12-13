using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Rendering;
using reromanlee.BlockyMesher.Storage;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Standalone or streamed voxel landscape rooted at this GameObject's transform.
    /// Coordinates block storage, Burst section builds, DDA voxel raycasts, and crack overlays downward.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent, DefaultExecutionOrder(-10)]
    [AddComponentMenu("BlockyMesher/Landscape")]
    public sealed class Landscape : MonoBehaviour, ILandscapeMetricsSource
    {
        [Tooltip("Block definitions, textures, and shared materials used by this landscape.")]
        [SerializeField] private BlockRegistry registry;

        [Tooltip("Landscape height measured in 16-block sections (1..64).")]
        [SerializeField, Range(1, 64)] private int sectionsPerColumn = 16;

        [Tooltip("Interpolate light smoothly across face corners; disable for flat per-face light.")]
        [SerializeField] private bool hasSmoothLighting = true;

        [Tooltip("Maximum light propagation levels (1..15). Default 7 uses a fast 32^3 box; 11..15 extend cave reach smoothly using a larger transient build buffer.")]
        [SerializeField, Range(NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels)] private int lightLevels = NeighborhoodGrid.DefaultLightLevels;

        [Tooltip("Treat blocks below y = 0 as opaque solid ground, culling bottom faces on terrain.")]
        [SerializeField] private bool isSolidBelowWorld;

        [Tooltip("Merge unoccluded, uniformly lit coplanar faces into greedy quads (requires Repeat block textures).")]
        [SerializeField] private bool isGreedyMeshingEnabled = true;

        [Tooltip("Collider strategy: Mesh for static terrain, Boxes for dynamic Rigidbody objects.")]
        [SerializeField] private ColliderMode colliderMode;

        [Tooltip("Main-thread milliseconds per frame allocated to non-urgent builds and streaming.")]
        [SerializeField, Min(0.5f)] private float frameBudgetMilliseconds = 4f;

        [Tooltip("Maximum concurrent section builds (0 = automatic based on Job System workers).")]
        [SerializeField, Min(0)] private int maxConcurrentBuilds;

        [Tooltip("Optional initial block pattern stamped at (0, 0, 0) on startup.")]
        [SerializeField] private BlockPattern pattern;

        private BlockLookupTable _table;
        private BlockStorage _storage;
        private SectionBuildScheduler _scheduler;
        private CrackOverlay _crackOverlay;
        private int _batchDepth;
        private float? _cutawayLocalY;
        private Camera _cachedMainCamera;
        private readonly FrameBudgetClock _clock = new FrameBudgetClock();
        private readonly ThroughputMeter _buildRate = new ThroughputMeter();
        private readonly List<IMetricsContributor> _metricsContributors = new List<IMetricsContributor>();

        public BlockRegistry Registry
        {
            get => registry;
            set
            {
                if (registry != null && registry != value)
                {
                    registry.SetCutawayOwner(this, false);
                }
                registry = value;
                Restart();
            }
        }

        public int SectionsPerColumn
        {
            get => sectionsPerColumn;
            set
            {
                sectionsPerColumn = Mathf.Clamp(value, 1, 64);
                Restart();
            }
        }

        public BlockPattern Pattern
        {
            get => pattern;
            set
            {
                pattern = value;
                Restart();
            }
        }

        public bool HasSmoothLighting
        {
            get => hasSmoothLighting;
            set
            {
                hasSmoothLighting = value;
                ApplySettings(true);
            }
        }

        public int LightLevels
        {
            get => lightLevels;
            set
            {
                int clamped = Mathf.Clamp(value, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels);
                if (lightLevels == clamped)
                {
                    return;
                }
                lightLevels = clamped;
                ApplySettings(true);
            }
        }

        public bool IsSolidBelowWorld
        {
            get => isSolidBelowWorld;
            set
            {
                isSolidBelowWorld = value;
                ApplySettings(true);
            }
        }

        public bool IsGreedyMeshingEnabled
        {
            get => isGreedyMeshingEnabled;
            set
            {
                isGreedyMeshingEnabled = value;
                ApplySettings(true);
            }
        }

        public ColliderMode ColliderMode
        {
            get => colliderMode;
            set
            {
                colliderMode = value;
                ApplySettings(true);
            }
        }

        public float FrameBudgetMilliseconds
        {
            get => frameBudgetMilliseconds;
            set
            {
                frameBudgetMilliseconds = Mathf.Max(0.5f, value);
                ApplySettings(false);
            }
        }

        public int MaxConcurrentBuilds
        {
            get => maxConcurrentBuilds;
            set
            {
                maxConcurrentBuilds = Mathf.Max(0, value);
                ApplySettings(false);
            }
        }

        public int HeightBlocks => sectionsPerColumn * SectionGrid.Size;
        public bool IsReady => _storage != null;

        /// <summary>
        /// Optional local-space Y cutaway plane for indoor dollhouse views. When assigned, clips rendered
        /// section geometry above this local Y in zero mesh rebuilds and skips <see cref="Raycast"/> blocks
        /// at or above this height unless <c>ignoreCutaway</c> is true.
        /// </summary>
        public float? CutawayLocalY
        {
            get => _cutawayLocalY;
            set
            {
                float? sanitized = value.HasValue && float.IsNaN(value.Value) ? null : value;
                if (_cutawayLocalY == sanitized)
                {
                    return;
                }
                _cutawayLocalY = sanitized;
                ApplyCutaway();
            }
        }

        internal FrameBudgetClock Clock => _clock;
        internal BlockStorage Storage => _storage;
        internal SectionBuildScheduler Scheduler => _scheduler;
        internal BlockLookupTable Table => _table;

        internal bool CreatesColumns = true;
        internal float3? FocusOverride;

        /// <summary>Raised after a single block edit changes storage at the given block coordinate.</summary>
        public event Action<Vector3Int, ushort> BlockChanged;

        /// <summary>Raised after a bulk Fill or Place mutation alters blocks inside the given bounds.</summary>
        public event Action<BoundsInt> AreaChanged;

        internal event Action ShuttingDown;

        internal void RegisterMetricsContributor(IMetricsContributor contributor)
        {
            if (contributor != null && !_metricsContributors.Contains(contributor))
            {
                _metricsContributors.Add(contributor);
            }
        }

        internal void UnregisterMetricsContributor(IMetricsContributor contributor)
        {
            _metricsContributors.Remove(contributor);
        }

        internal void SetBuildPolicy(ISectionBuildPolicy policy)
        {
            if (_scheduler != null)
            {
                _scheduler.Policy = policy;
            }
        }

        public ushort GetBlock(Vector3Int blockPosition)
        {
            return _storage != null ? _storage.GetBlock(ToInt3(blockPosition)) : (ushort)0;
        }

        /// <summary>Finds the highest non-air block Y at (worldX, worldZ) in loaded columns.</summary>
        public bool TryGetSurfaceY(int worldX, int worldZ, out int surfaceY)
        {
            if (_storage == null)
            {
                surfaceY = 0;
                return false;
            }
            return _storage.TryGetSurfaceY(worldX, worldZ, out surfaceY);
        }

        public bool SetBlock(Vector3Int blockPosition, BlockDefinition block)
        {
            return SetBlock(blockPosition, block != null ? (ushort)block.id : (ushort)0);
        }

        public bool SetBlock(Vector3Int blockPosition, ushort blockId)
        {
            if (_storage == null)
            {
                return false;
            }
            int3 block = ToInt3(blockPosition);
            BlockEditResult edit = _storage.SetBlock(block, blockId, CreatesColumns);
            if (!edit.IsChanged)
            {
                return false;
            }

            int lightBorder = Mathf.Clamp(lightLevels, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels) + 1;
            _scheduler.MarkDirty(block - 2, block + 2, _batchDepth == 0);
            _scheduler.MarkDirty(block - lightBorder, block + lightBorder, false);
            if (edit.PreviousSkyStartY != edit.CurrentSkyStartY)
            {
                int lowY = math.min(edit.PreviousSkyStartY, edit.CurrentSkyStartY) - lightBorder;
                int highY = math.max(edit.PreviousSkyStartY, edit.CurrentSkyStartY) + lightBorder;
                _scheduler.MarkDirty(
                    new int3(block.x - lightBorder, lowY, block.z - lightBorder),
                    new int3(block.x + lightBorder, highY, block.z + lightBorder),
                    false);
            }
            BlockChanged?.Invoke(blockPosition, blockId);
            RebuildIfEditing();
            return true;
        }

        public void Fill(BoundsInt area, BlockDefinition block)
        {
            Fill(area, block != null ? (ushort)block.id : (ushort)0);
        }

        public void Fill(BoundsInt area, ushort blockId)
        {
            if (_storage == null || area.size.x <= 0 || area.size.y <= 0 || area.size.z <= 0)
            {
                return;
            }
            int3 min = ToInt3(area.min);
            int3 max = ToInt3(area.max);
            _storage.Fill(min, max, blockId, CreatesColumns);
            MarkAreaDirty(min, max);
            AreaChanged?.Invoke(area);
            RebuildIfEditing();
        }

        public void Place(BlockPattern sourcePattern, Vector3Int origin, bool shouldIncludeAir = false)
        {
            if (_storage == null || sourcePattern == null)
            {
                return;
            }
            int3 min = ToInt3(origin);
            int3 max = min + ToInt3(sourcePattern.Size);
            _storage.PlaceBlocks(sourcePattern, min, shouldIncludeAir, CreatesColumns);
            MarkAreaDirty(min, max);
            AreaChanged?.Invoke(new BoundsInt(origin, sourcePattern.Size));
            RebuildIfEditing();
        }

        public BlockPattern Export(BoundsInt area)
        {
            Vector3Int size = Vector3Int.Max(area.size, Vector3Int.zero);
            int volume = size.x * size.y * size.z;
            ushort[] blocks = new ushort[volume];
            if (_storage != null && volume > 0)
            {
                _storage.ExportBlocks(ToInt3(area.min), ToInt3(size), blocks);
            }
            return BlockPattern.Create(size, blocks);
        }

        public void Clear()
        {
            if (_storage == null)
            {
                return;
            }
            _storage.Clear();
            _scheduler.ClearAll();
        }

        public LandscapeMetrics GetMetrics()
        {
            var metrics = new LandscapeMetrics();
            if (_storage == null)
            {
                return metrics;
            }
            metrics.ColumnCount = _storage.ColumnCount;
            metrics.MixedSectionCount = _storage.MixedSectionCount;
            metrics.BlockBytes = _storage.MemoryBytes;
            _scheduler.ContributeMetrics(ref metrics);
            for (int index = 0; index < _metricsContributors.Count; index++)
            {
                _metricsContributors[index].ContributeMetrics(ref metrics);
            }
            metrics.MainThreadMilliseconds = _clock.AverageMilliseconds;
            metrics.PeakMainThreadMilliseconds = _clock.PeakMilliseconds;
            metrics.SectionsBuiltPerSecond = _buildRate.PerSecond;
            return metrics;
        }

        public void CompleteRebuilds()
        {
            _scheduler?.SetUseLocalSectionOrigin(IsNonIdentityTransform());
            _scheduler?.CompleteAll();
        }

        public void Rebuild()
        {
            _scheduler?.SetUseLocalSectionOrigin(IsNonIdentityTransform());
            _scheduler?.MarkAllDirty();
            RebuildIfEditing();
        }

        public bool TryGetBlockBounds(out BoundsInt bounds)
        {
            bounds = default;
            if (_storage == null)
            {
                return false;
            }

            var min = new int3(int.MaxValue);
            var max = new int3(int.MinValue);
            foreach (BlockColumn column in _storage.Columns)
            {
                for (int sectionY = 0; sectionY < column.Sections.Length; sectionY++)
                {
                    SectionBlocks section = column.Sections[sectionY];
                    int3 origin = new int3(column.Position.x, sectionY, column.Position.y) * SectionGrid.Size;
                    if (section.IsUniform)
                    {
                        if (section.UniformId == 0)
                        {
                            continue;
                        }
                        min = math.min(min, origin);
                        max = math.max(max, origin + SectionGrid.Size - 1);
                        continue;
                    }
                    for (int blockIndex = 0; blockIndex < SectionGrid.Volume; blockIndex++)
                    {
                        if (section.Blocks[blockIndex] == 0)
                        {
                            continue;
                        }
                        int3 position = origin + SectionGrid.LocalPosition(blockIndex);
                        min = math.min(min, position);
                        max = math.max(max, position);
                    }
                }
            }

            if (min.x > max.x)
            {
                return false;
            }
            int3 size = max - min + 1;
            bounds = new BoundsInt(min.x, min.y, min.z, size.x, size.y, size.z);
            return true;
        }

        public EditBatch BatchEdits()
        {
            _batchDepth++;
            return new EditBatch(this);
        }

        public readonly struct EditBatch : IDisposable
        {
            private readonly Landscape _landscape;

            internal EditBatch(Landscape landscape)
            {
                _landscape = landscape;
            }

            public void Dispose()
            {
                if (_landscape != null && --_landscape._batchDepth == 0)
                {
                    _landscape.RebuildIfEditing();
                }
            }
        }

        public Vector3Int WorldToBlock(Vector3 worldPosition)
        {
            return Vector3Int.FloorToInt(transform.InverseTransformPoint(worldPosition));
        }

        public Vector3 BlockToWorld(Vector3Int blockPosition)
        {
            return transform.TransformPoint(blockPosition + new Vector3(0.5f, 0.5f, 0.5f));
        }

        /// <summary>Grid-space Amanatides and Woo DDA raycast caching the active BlockColumn across steps.</summary>
        public bool Raycast(
            Ray ray,
            float maxDistanceMeters,
            out BlockHit hit,
            bool includeNonCollidable = true,
            bool ignoreCutaway = false)
        {
            hit = default;
            if (_storage == null || maxDistanceMeters <= 0f)
            {
                return false;
            }

            Vector3 origin = transform.InverseTransformPoint(ray.origin);
            Vector3 segment = transform.InverseTransformVector(ray.direction.normalized * maxDistanceMeters);
            float segmentLength = segment.magnitude;
            if (segmentLength <= 0f)
            {
                return false;
            }
            Vector3 direction = segment / segmentLength;

            Vector3Int block = Vector3Int.FloorToInt(origin);
            var step = new Vector3Int(Math.Sign(direction.x), Math.Sign(direction.y), Math.Sign(direction.z));
            var delta = new Vector3(Mathf.Abs(1f / direction.x), Mathf.Abs(1f / direction.y), Mathf.Abs(1f / direction.z));
            var next = new Vector3(
                BoundaryDistance(origin.x, direction.x, block.x),
                BoundaryDistance(origin.y, direction.y, block.y),
                BoundaryDistance(origin.z, direction.z, block.z));

            float traveled = 0f;
            Vector3Int faceNormal = Vector3Int.zero;
            int2 cachedColumnPosition = new int2(int.MinValue, int.MinValue);
            BlockColumn cachedColumn = null;
            int worldHeight = _storage.HeightBlocks;
            bool hasActiveCutaway = !ignoreCutaway && _cutawayLocalY.HasValue;
            float cutawayY = hasActiveCutaway ? _cutawayLocalY.Value : 0f;

            while (traveled <= segmentLength)
            {
                if ((uint)block.y < (uint)worldHeight && (!hasActiveCutaway || block.y < cutawayY))
                {
                    int2 columnPosition = new int2(block.x >> 4, block.z >> 4);
                    if (!columnPosition.Equals(cachedColumnPosition))
                    {
                        cachedColumnPosition = columnPosition;
                        _storage.TryGetColumn(columnPosition, out cachedColumn);
                    }
                    if (cachedColumn != null)
                    {
                        ushort blockId = cachedColumn.Sections[block.y >> 4][SectionGrid.Index(block.x & 15, block.y & 15, block.z & 15)];
                        if (blockId != 0)
                        {
                            BlockDescriptor descriptor = _table[blockId];
                            bool isHittableBlock = descriptor.HasFlag(BlockFlags.IsVisible) || descriptor.Pass == RenderPass.None;
                            if (isHittableBlock && (includeNonCollidable || descriptor.HasFlag(BlockFlags.IsCollidable)))
                            {
                                hit = new BlockHit
                                {
                                    BlockPosition = block,
                                    FaceNormal = faceNormal,
                                    BlockId = blockId,
                                    WorldPoint = transform.TransformPoint(origin + direction * traveled),
                                    DistanceMeters = traveled * maxDistanceMeters / segmentLength,
                                };
                                return true;
                            }
                        }
                    }
                }

                if (next.x < next.y && next.x < next.z)
                {
                    block.x += step.x;
                    traveled = next.x;
                    next.x += delta.x;
                    faceNormal = new Vector3Int(-step.x, 0, 0);
                }
                else if (next.y < next.z)
                {
                    block.y += step.y;
                    traveled = next.y;
                    next.y += delta.y;
                    faceNormal = new Vector3Int(0, -step.y, 0);
                }
                else
                {
                    block.z += step.z;
                    traveled = next.z;
                    next.z += delta.z;
                    faceNormal = new Vector3Int(0, 0, -step.z);
                }
            }
            return false;
        }

        public void ShowCrack(Vector3Int blockPosition, float progress)
        {
            if (registry == null)
            {
                return;
            }
            if (_crackOverlay == null)
            {
                Shader crackShader = registry.crackShader != null ? registry.crackShader : Shader.Find(BlockRegistry.CrackShaderName);
                _crackOverlay = new CrackOverlay(transform, crackShader, registry.cracks);
            }
            _crackOverlay.Show(ToInt3(blockPosition), progress);
        }

        public void HideCrack()
        {
            _crackOverlay?.Hide();
        }

        private void OnEnable()
        {
            Startup();
        }

        private void OnDisable()
        {
            Shutdown();
        }

        private void Update()
        {
            if (_scheduler == null || !Application.isPlaying)
            {
                return;
            }
            _clock.Begin();
            _scheduler.SetUseLocalSectionOrigin(IsNonIdentityTransform());
            _scheduler.Focus = FocusOverride ?? ResolveCameraFocus();
            _scheduler.Update();
            _buildRate.Sample(_scheduler.BuildsFinished);
            _clock.End();
        }

        private void LateUpdate()
        {
            if (_scheduler == null || !Application.isPlaying)
            {
                return;
            }
            _clock.Begin();
            _scheduler.LateUpdate();
            _clock.End();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            lightLevels = Mathf.Clamp(lightLevels, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels);
            if (!isActiveAndEnabled)
            {
                return;
            }
            UnityEditor.EditorApplication.delayCall += HandleEditorValidate;
        }

        private void HandleEditorValidate()
        {
            if (this == null || !isActiveAndEnabled)
            {
                return;
            }
            if (Application.isPlaying)
            {
                ApplySettings(true);
            }
            else
            {
                Restart();
            }
        }
#endif

        private void Startup()
        {
            if (_storage != null || registry == null)
            {
                return;
            }
            BlockLighting.Apply();
            BlockSurface.Apply();
            BlockSurface.Changed += HandleSurfaceSettingsChanged;
            registry.ApplyQualityOverrides(BlockSurface.TextureVariationOverride, BlockSurface.SubBiomeTintOverride);
            _table = registry.Bake(Allocator.Persistent);
            _storage = new BlockStorage(sectionsPerColumn, _table.Blocks);
            _scheduler = new SectionBuildScheduler(transform, _storage, _table, registry, _clock);
            _scheduler.SetUseLocalSectionOrigin(IsNonIdentityTransform());
            ApplyCutaway();
            ApplySettings(false);
            if (pattern != null)
            {
                _storage.PlaceBlocks(pattern, int3.zero, true, CreatesColumns);
            }
            _scheduler.MarkAllDirty();
            RebuildIfEditing();
        }

        private void Shutdown()
        {
            BlockSurface.Changed -= HandleSurfaceSettingsChanged;
            if (registry != null)
            {
                registry.SetCutawayOwner(this, false);
            }
            ShuttingDown?.Invoke();
            _crackOverlay?.Dispose();
            _crackOverlay = null;
            _scheduler?.Dispose();
            _scheduler = null;
            _storage?.Dispose();
            _storage = null;
            if (_table.IsCreated)
            {
                _table.Dispose();
            }
            _cachedMainCamera = null;
        }

        private void HandleSurfaceSettingsChanged()
        {
            if (registry != null)
            {
                registry.ApplyQualityOverrides(BlockSurface.TextureVariationOverride, BlockSurface.SubBiomeTintOverride);
            }
        }

        private void ApplyCutaway()
        {
            if (registry != null)
            {
                registry.SetCutawayOwner(this, _cutawayLocalY.HasValue && isActiveAndEnabled);
            }
            _scheduler?.SetCutawayLocalY(_cutawayLocalY);
        }

        private bool IsNonIdentityTransform()
        {
            return transform.position != Vector3.zero
                || transform.rotation != Quaternion.identity
                || transform.lossyScale != Vector3.one;
        }

        private void Restart()
        {
            Shutdown();
            if (isActiveAndEnabled)
            {
                Startup();
            }
        }

        private void ApplySettings(bool shouldRebuild)
        {
            if (_scheduler == null)
            {
                return;
            }
            _scheduler.Settings = new BuildSettings
            {
                HasSmoothLighting = hasSmoothLighting,
                IsSolidBelowWorld = isSolidBelowWorld,
                IsGreedyMeshingEnabled = isGreedyMeshingEnabled,
                LightLevels = Mathf.Clamp(lightLevels, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels),
            };
            _scheduler.Colliders = colliderMode;
            _scheduler.BudgetMilliseconds = frameBudgetMilliseconds;
            _scheduler.MaxConcurrentBuilds = maxConcurrentBuilds;
            if (!shouldRebuild)
            {
                return;
            }
            _scheduler.MarkAllDirty();
            RebuildIfEditing();
        }

        private void MarkAreaDirty(int3 minBlock, int3 maxBlock)
        {
            int lightBorder = Mathf.Clamp(lightLevels, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels) + 1;
            bool isSmallArea = math.all(maxBlock - minBlock <= SectionGrid.Size);
            _scheduler.MarkDirty(minBlock - 2, maxBlock + 1, isSmallArea && _batchDepth == 0);
            _scheduler.MarkDirty(
                new int3(minBlock.x - lightBorder, 0, minBlock.z - lightBorder),
                maxBlock - 1 + lightBorder,
                false);
        }

        private void RebuildIfEditing()
        {
            if (!Application.isPlaying && _batchDepth == 0)
            {
                _scheduler?.SetUseLocalSectionOrigin(IsNonIdentityTransform());
                _scheduler?.CompleteAll();
            }
        }

        private float3 ResolveCameraFocus()
        {
            if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
            {
                _cachedMainCamera = Camera.main;
            }
            return _cachedMainCamera != null
                ? (float3)transform.InverseTransformPoint(_cachedMainCamera.transform.position)
                : float3.zero;
        }

        private static float BoundaryDistance(float origin, float direction, int blockCoordinate)
        {
            if (direction > 0f)
            {
                return (blockCoordinate + 1f - origin) / direction;
            }
            if (direction < 0f)
            {
                return (origin - blockCoordinate) / -direction;
            }
            return float.PositiveInfinity;
        }

        private static int3 ToInt3(Vector3Int value) => new int3(value.x, value.y, value.z);
    }
}
