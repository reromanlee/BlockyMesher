using System;
using System.Collections.Generic;
using System.IO;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using reromanlee.BlockyMesher.Rendering;
using reromanlee.BlockyMesher.Storage;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Streams columns around focus transforms for a sibling Landscape component, running deterministic
    /// generation jobs within the shared frame budget and preserving edits across column unloads.
    /// </summary>
    [RequireComponent(typeof(Landscape)), DisallowMultipleComponent, DefaultExecutionOrder(-20)]
    [AddComponentMenu("BlockyMesher/Landscape Streamer")]
    public sealed class LandscapeStreamer : MonoBehaviour, ISectionBuildPolicy, IMetricsContributor
    {
        private static readonly ProfilerMarker TickMarker = new ProfilerMarker("BlockyMesher.Streaming");
        private const float IdleTrimDelaySeconds = 3f;

        private sealed class ColumnGeneration : IDisposable
        {
            public int2 ColumnPosition;
            public NativeArray<ushort> Blocks;
            public NativeArray<int> UniformIds;
            public NativeArray<ushort> SkyStartY;
            public JobHandle Handle;
            public BlockStorage TargetStorage;
            private bool _isDisposed;

            public void Dispose()
            {
                if (_isDisposed)
                {
                    return;
                }
                _isDisposed = true;
                Handle.Complete();
                if (Blocks.IsCreated)
                {
                    Blocks.Dispose();
                }
                if (UniformIds.IsCreated)
                {
                    UniformIds.Dispose();
                }
                if (SkyStartY.IsCreated)
                {
                    SkyStartY.Dispose();
                }
            }
        }

        private struct ScoredCandidate
        {
            public int2 ColumnPosition;
            public float Score;
        }

        private sealed class CandidateScoreComparer : IComparer<ScoredCandidate>
        {
            public static readonly CandidateScoreComparer Instance = new CandidateScoreComparer();

            public int Compare(ScoredCandidate left, ScoredCandidate right)
            {
                return left.Score.CompareTo(right.Score);
            }
        }

        [Tooltip("Deterministic terrain generator executed per column.")]
        [SerializeField] private TerrainGenerator generator;

        [Tooltip("Transforms around which terrain loads. Defaults to Camera.main while empty.")]
        [SerializeField] private List<Transform> focusPoints = new List<Transform>();

        [Tooltip("Rendered view distance in 16-block columns.")]
        [SerializeField, Range(1, 32)] private int viewRadiusColumns = 8;

        [Tooltip("Collider distance in 16-block columns around focus points.")]
        [SerializeField, Range(0, 16)] private int physicsRadiusColumns = 2;

        [Tooltip("Maximum concurrent column generation jobs (0 = automatic based on Job System workers).")]
        [SerializeField, Min(0)] private int maxConcurrentGenerations;

        // A column's diagonal neighbors reach sqrt(2) columns further than its center.
        private float LoadReachColumns => viewRadiusColumns + 1.5f;
        private float UnloadReachColumns => viewRadiusColumns + 2.5f;

        private Landscape _landscape;
        private Camera _cachedMainCamera;
        private readonly EditJournal _editJournal = new EditJournal();
        private readonly List<ColumnGeneration> _running = new List<ColumnGeneration>();
        private readonly Stack<ColumnGeneration> _freeGenerations = new Stack<ColumnGeneration>();
        private readonly HashSet<int2> _generating = new HashSet<int2>();
        private readonly HashSet<int2> _candidateSet = new HashSet<int2>();
        private readonly List<int2> _farColumns = new List<int2>();
        private readonly List<float3> _focusPositions = new List<float3>();
        private readonly List<float3> _previousFocusPositions = new List<float3>();
        private readonly List<int2> _focusColumns = new List<int2>();
        private readonly List<int2> _previousFocusColumns = new List<int2>();
        private readonly ThroughputMeter _loadRate = new ThroughputMeter();

        private ScoredCandidate[] _candidates = Array.Empty<ScoredCandidate>();
        private int _candidateCount;
        private HashSet<int2> _viewColumns = new HashSet<int2>();
        private HashSet<int2> _nextViewColumns = new HashSet<int2>();
        private HashSet<int2> _physicsColumns = new HashSet<int2>();
        private HashSet<int2> _nextPhysicsColumns = new HashSet<int2>();
        private float2 _lookDirection = new float2(0f, 1f);
        private bool _isAttached;
        private bool _needsCandidateScan = true;
        private bool _needsRangeRefresh = true;
        private int _lastScannedViewRadius = -1;
        private int _lastRangeViewRadius = -1;
        private int _lastRangePhysicsRadius = -1;
        private ColliderMode _lastColliderMode = (ColliderMode)(-1);
        private int _lastTopologyRevision = -1;
        private long _columnsLoaded;
        private float _idleSinceSeconds = -1f;

        /// <summary>Raised after a streamed column finishes generation and edit replay into storage.</summary>
        public event Action<Vector2Int> ColumnLoaded;

        /// <summary>Raised right before a streamed column is removed from storage so listeners can read blocks or despawn entities.</summary>
        public event Action<Vector2Int> ColumnUnloading;

        public TerrainGenerator Generator
        {
            get => generator;
            set
            {
                generator = value;
                if (generator != null)
                {
                    BlockSurface.SetDefaultWorldSeed(generator.seed);
                }
                UnloadAll(true);
            }
        }

        public List<Transform> FocusPoints => focusPoints;

        public int ViewRadiusColumns
        {
            get => viewRadiusColumns;
            set
            {
                viewRadiusColumns = Mathf.Clamp(value, 1, 32);
                _needsCandidateScan = true;
                _needsRangeRefresh = true;
            }
        }

        public int PhysicsRadiusColumns
        {
            get => physicsRadiusColumns;
            set
            {
                physicsRadiusColumns = Mathf.Clamp(value, 0, 16);
                _needsRangeRefresh = true;
            }
        }

        public int MaxConcurrentGenerations
        {
            get => maxConcurrentGenerations;
            set => maxConcurrentGenerations = Mathf.Max(0, value);
        }

        public int LoadedColumnCount => _landscape != null && _landscape.Storage != null ? _landscape.Storage.ColumnCount : 0;
        public int GeneratingCount => _running.Count;
        public int EditedSectionCount => _editJournal.SectionCount;
        public long EditBytes => _editJournal.Bytes;

        internal EditJournal EditJournal => _editJournal;

        public bool IsLoaded(Vector3 worldPosition)
        {
            if (_landscape == null || _landscape.Storage == null)
            {
                return false;
            }
            Vector3 local = _landscape.transform.InverseTransformPoint(worldPosition);
            int2 columnPosition = new int2(
                Mathf.FloorToInt(local.x / SectionGrid.Size),
                Mathf.FloorToInt(local.z / SectionGrid.Size));
            return _landscape.Storage.TryGetColumn(columnPosition, out _);
        }

        public byte[] SaveEdits()
        {
            return _landscape != null && _landscape.Storage != null
                ? _editJournal.Save(_landscape.Storage)
                : Array.Empty<byte>();
        }

        public void SaveEdits(Stream output)
        {
            if (_landscape == null || _landscape.Storage == null)
            {
                return;
            }
            _editJournal.SaveTo(_landscape.Storage, output);
        }

        public void LoadEdits(byte[] data)
        {
            _editJournal.Load(data);
            UnloadAll(false);
        }

        public void LoadEdits(ReadOnlySpan<byte> data)
        {
            _editJournal.Load(data);
            UnloadAll(false);
        }

        public void ClearEdits()
        {
            _editJournal.Clear();
            UnloadAll(false);
        }

        bool ISectionBuildPolicy.CanBuildColumn(int2 columnPosition)
        {
            if (!_viewColumns.Contains(columnPosition))
            {
                return false;
            }
            BlockStorage storage = _landscape.Storage;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!storage.TryGetColumn(columnPosition + new int2(dx, dz), out _))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        bool ISectionBuildPolicy.ShouldBuildColliders(int2 columnPosition)
        {
            float maxBlocks = physicsRadiusColumns * SectionGrid.Size;
            return ColumnDistanceSquaredBlocks(columnPosition) <= maxBlocks * maxBlocks;
        }

        void IMetricsContributor.ContributeMetrics(ref LandscapeMetrics metrics)
        {
            metrics.GeneratingColumnCount = _running.Count;
            metrics.ColumnsLoadedPerSecond = _loadRate.PerSecond;
            metrics.EditBytes = _editJournal.Bytes;
            if (_landscape != null && _landscape.IsReady)
            {
                metrics.WorkBufferBytes += (long)(_running.Count + _freeGenerations.Count)
                    * (_landscape.HeightBlocks * SectionGrid.Area * sizeof(ushort) + SectionGrid.Area * sizeof(ushort));
            }
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                Attach();
            }
        }

        private void OnDisable()
        {
            Detach();
        }

        private void Update()
        {
            if (!_isAttached)
            {
                return;
            }
            _landscape.Clock.Begin();
            Tick();
            _loadRate.Sample(_columnsLoaded);
            _landscape.Clock.End();
        }

        internal void Attach()
        {
            if (_isAttached)
            {
                return;
            }
            _landscape = GetComponent<Landscape>();
            _landscape.CreatesColumns = false;
            _landscape.BlockChanged += OnBlockChanged;
            _landscape.AreaChanged += OnAreaChanged;
            _landscape.ShuttingDown += CancelGenerations;
            _landscape.RegisterMetricsContributor(this);
            _landscape.SetBuildPolicy(this);
            if (generator != null)
            {
                BlockSurface.SetDefaultWorldSeed(generator.seed);
            }
            _needsCandidateScan = true;
            _needsRangeRefresh = true;
            _isAttached = true;
        }

        internal void Detach()
        {
            if (!_isAttached)
            {
                return;
            }
            for (int index = 0; index < _running.Count; index++)
            {
                _running[index].Dispose();
            }
            _running.Clear();
            _generating.Clear();
            while (_freeGenerations.Count > 0)
            {
                _freeGenerations.Pop().Dispose();
            }
            _viewColumns.Clear();
            _physicsColumns.Clear();
            _previousFocusColumns.Clear();
            _previousFocusPositions.Clear();
            _lastTopologyRevision = -1;
            _candidateCount = 0;
            _cachedMainCamera = null;

            _landscape.BlockChanged -= OnBlockChanged;
            _landscape.AreaChanged -= OnAreaChanged;
            _landscape.ShuttingDown -= CancelGenerations;
            _landscape.UnregisterMetricsContributor(this);
            _landscape.SetBuildPolicy(null);
            _landscape.CreatesColumns = true;
            _landscape.FocusOverride = null;
            _isAttached = false;
        }

        internal void Tick()
        {
            if (!_landscape.IsReady || generator == null)
            {
                return;
            }
            using ProfilerMarker.AutoScope scope = TickMarker.Auto();
            _landscape.SetBuildPolicy(this);

            bool didFocusColumnsChange = UpdateFocusPoints(out bool didFocusPositionChange);
            _landscape.FocusOverride = _focusPositions[0];

            FinishGenerations(false);

            bool needsRangeUpdate = _needsRangeRefresh
                || didFocusPositionChange
                || _lastTopologyRevision != _landscape.Storage.ColumnTopologyRevision
                || _lastRangeViewRadius != viewRadiusColumns
                || _lastRangePhysicsRadius != physicsRadiusColumns
                || _lastColliderMode != _landscape.ColliderMode;

            if (needsRangeUpdate)
            {
                UnloadFarColumns();
                UpdateViewColumns();
            }

            StartGenerations(didFocusColumnsChange);

            if (needsRangeUpdate || _lastTopologyRevision != _landscape.Storage.ColumnTopologyRevision)
            {
                UpdateViewColumns();
                UpdatePhysicsColumns();
                _lastTopologyRevision = _landscape.Storage.ColumnTopologyRevision;
                _lastRangeViewRadius = viewRadiusColumns;
                _lastRangePhysicsRadius = physicsRadiusColumns;
                _lastColliderMode = _landscape.ColliderMode;
                _needsRangeRefresh = false;
            }

            TrimWhenIdle();
        }

        internal void LoadEverything()
        {
            _needsCandidateScan = true;
            _needsRangeRefresh = true;
            do
            {
                Tick();
                FinishGenerations(true);
            }
            while (_candidateCount > 0 || _running.Count > 0);
            _needsRangeRefresh = true;
            Tick();
            _landscape.CompleteRebuilds();
        }

        private void TrimWhenIdle()
        {
            if (_candidateCount > 0 || _running.Count > 0)
            {
                _idleSinceSeconds = -1f;
                return;
            }
            if (_idleSinceSeconds < 0f)
            {
                _idleSinceSeconds = Time.unscaledTime;
            }
            else if (Time.unscaledTime - _idleSinceSeconds > IdleTrimDelaySeconds)
            {
                while (_freeGenerations.Count > 1)
                {
                    _freeGenerations.Pop().Dispose();
                }
            }
        }

        private bool UpdateFocusPoints(out bool didFocusPositionChange)
        {
            _focusPositions.Clear();
            _focusColumns.Clear();
            Transform primary = null;

            for (int index = 0; index < focusPoints.Count; index++)
            {
                Transform focus = focusPoints[index];
                if (focus == null)
                {
                    continue;
                }
                if (primary == null)
                {
                    primary = focus;
                }
                float3 localPosition = _landscape.transform.InverseTransformPoint(focus.position);
                _focusPositions.Add(localPosition);
                _focusColumns.Add((int2)math.floor(localPosition.xz / SectionGrid.Size));
            }

            if (primary == null)
            {
                if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
                {
                    _cachedMainCamera = Camera.main;
                }
                if (_cachedMainCamera != null)
                {
                    primary = _cachedMainCamera.transform;
                    float3 localPosition = _landscape.transform.InverseTransformPoint(primary.position);
                    _focusPositions.Add(localPosition);
                    _focusColumns.Add((int2)math.floor(localPosition.xz / SectionGrid.Size));
                }
            }

            if (_focusPositions.Count == 0)
            {
                _focusPositions.Add(float3.zero);
                _focusColumns.Add(int2.zero);
            }

            Vector3 forward = primary != null
                ? _landscape.transform.InverseTransformDirection(primary.forward)
                : Vector3.forward;
            _lookDirection = math.normalizesafe(new float2(forward.x, forward.z));

            didFocusPositionChange = _focusPositions.Count != _previousFocusPositions.Count;
            if (!didFocusPositionChange)
            {
                for (int index = 0; index < _focusPositions.Count; index++)
                {
                    if (math.distancesq(_focusPositions[index].xz, _previousFocusPositions[index].xz) > 1e-4f)
                    {
                        didFocusPositionChange = true;
                        break;
                    }
                }
            }
            if (didFocusPositionChange)
            {
                _previousFocusPositions.Clear();
                for (int index = 0; index < _focusPositions.Count; index++)
                {
                    _previousFocusPositions.Add(_focusPositions[index]);
                }
            }

            bool didChange = _focusColumns.Count != _previousFocusColumns.Count;
            if (!didChange)
            {
                for (int index = 0; index < _focusColumns.Count; index++)
                {
                    if (!_focusColumns[index].Equals(_previousFocusColumns[index]))
                    {
                        didChange = true;
                        break;
                    }
                }
            }
            if (didChange)
            {
                _previousFocusColumns.Clear();
                for (int index = 0; index < _focusColumns.Count; index++)
                {
                    _previousFocusColumns.Add(_focusColumns[index]);
                }
            }
            return didChange;
        }

        private float ColumnDistanceSquaredBlocks(int2 columnPosition)
        {
            float2 center = ((float2)columnPosition + 0.5f) * SectionGrid.Size;
            float nearestDistanceSquared = float.MaxValue;
            for (int index = 0; index < _focusPositions.Count; index++)
            {
                float distanceSquared = math.distancesq(center, _focusPositions[index].xz);
                if (distanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                }
            }
            return nearestDistanceSquared;
        }

        private float ColumnDistance(int2 columnPosition)
        {
            return math.sqrt(ColumnDistanceSquaredBlocks(columnPosition)) / SectionGrid.Size;
        }

        private void UpdateViewColumns()
        {
            _nextViewColumns.Clear();
            float viewRadiusBlocks = viewRadiusColumns * SectionGrid.Size;
            float viewRadiusSquared = viewRadiusBlocks * viewRadiusBlocks;
            float hysteresisBlocks = (viewRadiusColumns + 0.5f) * SectionGrid.Size;
            float hysteresisSquared = hysteresisBlocks * hysteresisBlocks;
            foreach (BlockColumn column in _landscape.Storage.Columns)
            {
                float distanceSquared = ColumnDistanceSquaredBlocks(column.Position);
                if (distanceSquared <= viewRadiusSquared || (distanceSquared <= hysteresisSquared && _viewColumns.Contains(column.Position)))
                {
                    _nextViewColumns.Add(column.Position);
                }
            }

            foreach (int2 column in _nextViewColumns)
            {
                if (!_viewColumns.Contains(column))
                {
                    MarkColumnDirty(column);
                }
            }
            foreach (int2 column in _viewColumns)
            {
                if (!_nextViewColumns.Contains(column))
                {
                    MarkColumnDirty(column);
                }
            }

            HashSet<int2> previous = _viewColumns;
            _viewColumns = _nextViewColumns;
            _nextViewColumns = previous;
        }

        private void StartGenerations(bool didFocusColumnsChange)
        {
            if (didFocusColumnsChange || _lastScannedViewRadius != viewRadiusColumns || _candidateCount > 0)
            {
                _needsCandidateScan = true;
            }
            if (!_needsCandidateScan)
            {
                return;
            }

            BlockStorage storage = _landscape.Storage;
            _candidateCount = 0;
            _candidateSet.Clear();
            _lastScannedViewRadius = viewRadiusColumns;

            int extent = (int)math.ceil(LoadReachColumns) + 1;
            float loadReachBlocks = LoadReachColumns * SectionGrid.Size;
            float loadReachSquared = loadReachBlocks * loadReachBlocks;
            for (int focusIndex = 0; focusIndex < _focusPositions.Count; focusIndex++)
            {
                int2 centerColumn = _focusColumns[focusIndex];
                for (int dz = -extent; dz <= extent; dz++)
                {
                    for (int dx = -extent; dx <= extent; dx++)
                    {
                        int2 column = centerColumn + new int2(dx, dz);
                        if (ColumnDistanceSquaredBlocks(column) <= loadReachSquared
                            && !storage.TryGetColumn(column, out _)
                            && !_generating.Contains(column)
                            && _candidateSet.Add(column))
                        {
                            AppendCandidate(column);
                        }
                    }
                }
            }

            if (_candidateCount == 0)
            {
                _needsCandidateScan = false;
                return;
            }

            if (_candidateCount > 1)
            {
                Array.Sort(_candidates, 0, _candidateCount, CandidateScoreComparer.Instance);
            }

            int workerLimit = ResolveGenerationConcurrencyLimit();
            float budgetMilliseconds = _landscape.FrameBudgetMilliseconds;
            for (int index = 0; index < _candidateCount && _running.Count < workerLimit && _landscape.Clock.CurrentMilliseconds < budgetMilliseconds; index++)
            {
                ScheduleColumnGeneration(_candidates[index].ColumnPosition);
                if (JobsUtility.JobWorkerCount == 0)
                {
                    FinishGenerations(true);
                }
            }
            JobHandle.ScheduleBatchedJobs();
        }

        private int ResolveGenerationConcurrencyLimit()
        {
            if (JobsUtility.JobWorkerCount == 0)
            {
                return 1;
            }
            int workerCount = JobsUtility.JobWorkerCount;
            return maxConcurrentGenerations > 0 ? math.min(maxConcurrentGenerations, workerCount) : workerCount;
        }

        private void AppendCandidate(int2 columnPosition)
        {
            if (_candidateCount >= _candidates.Length)
            {
                int nextCapacity = _candidates.Length == 0 ? 64 : _candidates.Length * 2;
                Array.Resize(ref _candidates, nextCapacity);
            }
            float2 toColumn = ((float2)columnPosition + 0.5f) * SectionGrid.Size - _focusPositions[0].xz;
            float facing = math.max(0f, math.dot(math.normalizesafe(toColumn), _lookDirection));
            _candidates[_candidateCount++] = new ScoredCandidate
            {
                ColumnPosition = columnPosition,
                Score = ColumnDistance(columnPosition) * (1.5f - 0.5f * facing),
            };
        }

        private void ScheduleColumnGeneration(int2 columnPosition)
        {
            ColumnGeneration generation = RentGeneration();
            generation.ColumnPosition = columnPosition;
            generation.TargetStorage = _landscape.Storage;
            var context = new ColumnContext
            {
                Position = columnPosition,
                HeightBlocks = _landscape.HeightBlocks,
            };

            JobHandle cleared = new ClearBlocksJob { Blocks = generation.Blocks }.Schedule();
            JobHandle generated = generator.Schedule(context, generation.Blocks, cleared);
            generation.Handle = new ColumnSummaryJob
            {
                Blocks = generation.Blocks,
                BlockDescriptors = _landscape.Table.Blocks,
                SectionCount = _landscape.SectionsPerColumn,
                UniformIds = generation.UniformIds,
                SkyStartY = generation.SkyStartY,
            }.Schedule(generated);

            _running.Add(generation);
            _generating.Add(columnPosition);
        }

        private void CancelGenerations()
        {
            for (int index = 0; index < _running.Count; index++)
            {
                ColumnGeneration generation = _running[index];
                generation.Handle.Complete();
                _freeGenerations.Push(generation);
            }
            _running.Clear();
            _generating.Clear();
            _needsCandidateScan = true;
        }

        private void FinishGenerations(bool shouldWait)
        {
            float unloadReachBlocks = UnloadReachColumns * SectionGrid.Size;
            float unloadReachSquared = unloadReachBlocks * unloadReachBlocks;
            for (int index = 0; index < _running.Count; index++)
            {
                ColumnGeneration generation = _running[index];
                if (!shouldWait && !generation.Handle.IsCompleted)
                {
                    continue;
                }
                generation.Handle.Complete();
                _running.RemoveAt(index--);
                _generating.Remove(generation.ColumnPosition);

                if (generation.TargetStorage == _landscape.Storage && ColumnDistanceSquaredBlocks(generation.ColumnPosition) <= unloadReachSquared)
                {
                    LoadColumn(generation);
                }
                _freeGenerations.Push(generation);
            }
        }

        private void LoadColumn(ColumnGeneration generation)
        {
            BlockStorage storage = _landscape.Storage;
            BlockColumn column = storage.LoadColumn(
                generation.ColumnPosition,
                generation.Blocks,
                generation.UniformIds,
                generation.SkyStartY);
            _editJournal.Apply(storage, column);
            _columnsLoaded++;

            int2 position = generation.ColumnPosition;
            _landscape.Scheduler.MarkDirty(
                new int3(position.x - 1, 0, position.y - 1) * SectionGrid.Size,
                new int3((position.x + 2) * SectionGrid.Size - 1, _landscape.HeightBlocks - 1, (position.y + 2) * SectionGrid.Size - 1),
                false);
            ColumnLoaded?.Invoke(new Vector2Int(position.x, position.y));
        }

        private void UnloadFarColumns()
        {
            BlockStorage storage = _landscape.Storage;
            float unloadReachBlocks = UnloadReachColumns * SectionGrid.Size;
            float unloadReachSquared = unloadReachBlocks * unloadReachBlocks;
            _farColumns.Clear();
            foreach (BlockColumn column in storage.Columns)
            {
                if (ColumnDistanceSquaredBlocks(column.Position) > unloadReachSquared)
                {
                    _farColumns.Add(column.Position);
                }
            }
            for (int index = 0; index < _farColumns.Count; index++)
            {
                UnloadColumn(_farColumns[index], true);
            }
        }

        private void UnloadAll(bool shouldKeepEdits)
        {
            if (_landscape == null || _landscape.Storage == null)
            {
                return;
            }
            _farColumns.Clear();
            foreach (BlockColumn column in _landscape.Storage.Columns)
            {
                _farColumns.Add(column.Position);
            }
            for (int index = 0; index < _farColumns.Count; index++)
            {
                UnloadColumn(_farColumns[index], shouldKeepEdits);
            }
            _needsCandidateScan = true;
            _needsRangeRefresh = true;
        }

        private void UnloadColumn(int2 columnPosition, bool shouldKeepEdits)
        {
            BlockStorage storage = _landscape.Storage;
            if (!storage.TryGetColumn(columnPosition, out BlockColumn column))
            {
                return;
            }
            ColumnUnloading?.Invoke(new Vector2Int(columnPosition.x, columnPosition.y));
            if (shouldKeepEdits)
            {
                _editJournal.Unloading(storage, column);
            }
            storage.RemoveColumn(columnPosition);
            _landscape.Scheduler.RemoveColumn(columnPosition);
            _viewColumns.Remove(columnPosition);
            _physicsColumns.Remove(columnPosition);
            _needsCandidateScan = true;
        }

        private void UpdatePhysicsColumns()
        {
            if (_landscape.ColliderMode == ColliderMode.None)
            {
                return;
            }
            _nextPhysicsColumns.Clear();
            int reach = physicsRadiusColumns + 1;
            float physicsRadiusBlocks = physicsRadiusColumns * SectionGrid.Size;
            float physicsRadiusSquared = physicsRadiusBlocks * physicsRadiusBlocks;
            for (int focusIndex = 0; focusIndex < _focusPositions.Count; focusIndex++)
            {
                int2 centerColumn = _focusColumns[focusIndex];
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int2 column = centerColumn + new int2(dx, dz);
                        if (ColumnDistanceSquaredBlocks(column) <= physicsRadiusSquared && _landscape.Storage.TryGetColumn(column, out _))
                        {
                            _nextPhysicsColumns.Add(column);
                        }
                    }
                }
            }

            foreach (int2 column in _nextPhysicsColumns)
            {
                if (!_physicsColumns.Contains(column))
                {
                    MarkColumnDirty(column);
                }
            }
            foreach (int2 column in _physicsColumns)
            {
                if (!_nextPhysicsColumns.Contains(column))
                {
                    MarkColumnDirty(column);
                }
            }

            HashSet<int2> previous = _physicsColumns;
            _physicsColumns = _nextPhysicsColumns;
            _nextPhysicsColumns = previous;
        }

        private void MarkColumnDirty(int2 columnPosition)
        {
            _landscape.Scheduler.MarkDirty(
                new int3(columnPosition.x * SectionGrid.Size, 0, columnPosition.y * SectionGrid.Size),
                new int3(columnPosition.x * SectionGrid.Size + SectionGrid.Size - 1, _landscape.HeightBlocks - 1, columnPosition.y * SectionGrid.Size + SectionGrid.Size - 1),
                false);
        }

        private void OnBlockChanged(Vector3Int blockPosition, ushort blockId)
        {
            _editJournal.RecordBlock(new int3(blockPosition.x, blockPosition.y, blockPosition.z), blockId);
        }

        private void OnAreaChanged(BoundsInt area)
        {
            int3 minBlock = new int3(area.min.x, area.min.y, area.min.z);
            int3 maxBlock = new int3(area.max.x, area.max.y, area.max.z);
            int3 firstSection = minBlock >> 4;
            int3 lastSection = (maxBlock - 1) >> 4;
            firstSection.y = math.max(firstSection.y, 0);
            lastSection.y = math.min(lastSection.y, _landscape.SectionsPerColumn - 1);

            for (int sectionZ = firstSection.z; sectionZ <= lastSection.z; sectionZ++)
            {
                for (int sectionX = firstSection.x; sectionX <= lastSection.x; sectionX++)
                {
                    if (!_landscape.Storage.TryGetColumn(new int2(sectionX, sectionZ), out _))
                    {
                        continue;
                    }
                    for (int sectionY = firstSection.y; sectionY <= lastSection.y; sectionY++)
                    {
                        _editJournal.RecordSection(new int3(sectionX, sectionY, sectionZ));
                    }
                }
            }
        }

        private ColumnGeneration RentGeneration()
        {
            int blockVolume = _landscape.HeightBlocks * SectionGrid.Area;
            while (_freeGenerations.Count > 0)
            {
                ColumnGeneration reused = _freeGenerations.Pop();
                if (reused.Blocks.Length == blockVolume && reused.UniformIds.Length == _landscape.SectionsPerColumn)
                {
                    return reused;
                }
                reused.Dispose();
            }
            return new ColumnGeneration
            {
                Blocks = new NativeArray<ushort>(blockVolume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                UniformIds = new NativeArray<int>(_landscape.SectionsPerColumn, Allocator.Persistent),
                SkyStartY = new NativeArray<ushort>(SectionGrid.Area, Allocator.Persistent),
            };
        }
    }
}
