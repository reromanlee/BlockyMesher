using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Storage;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Schedules and presents dirty section builds using a binary min-heap priority queue,
    /// urgent-only edit completion, budgeted PhysX collider cooking, and bounded object/build pools.
    /// </summary>
    internal sealed class SectionBuildScheduler : IDisposable
    {
        private static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("BlockyMesher.BuildSections");
        private static readonly ProfilerMarker PresentMarker = new ProfilerMarker("BlockyMesher.PresentSection");

        private const int MaxPooledObjects = 64;
        private const int RetainedIdleObjects = 16;
        private const float IdleTrimDelaySeconds = 3f;

        private struct RunningBuild
        {
            public int3 SectionPosition;
            public SectionBuild Build;
            public bool IsUrgent;
        }

        private struct HeapNode
        {
            public int3 SectionPosition;
            public float DistanceSquared;
        }

        private readonly Transform _parent;
        private readonly BlockStorage _storage;
        private readonly BlockLookupTable _table;
        private readonly BlockRegistry _registry;
        private readonly FrameBudgetClock _clock;

        private readonly Dictionary<int3, SectionPresenter> _objects = new Dictionary<int3, SectionPresenter>();
        private readonly Stack<SectionPresenter> _freeObjects = new Stack<SectionPresenter>();
        private readonly List<SectionPresenter> _cookingObjects = new List<SectionPresenter>();
        private readonly Stack<SectionBuild> _freeBuilds = new Stack<SectionBuild>();
        private readonly List<RunningBuild> _running = new List<RunningBuild>();

        private readonly List<HeapNode> _heap = new List<HeapNode>();
        private readonly HashSet<int3> _queued = new HashSet<int3>();
        private readonly HashSet<int3> _urgent = new HashSet<int3>();
        private readonly List<int3> _urgentBatch = new List<int3>();
        private readonly List<int3> _postponed = new List<int3>();
        private readonly List<int3> _clearBuffer = new List<int3>();

        private float3 _heapFocus = new float3(float.MaxValue);
        private float _idleSinceSeconds = -1f;
        private bool _useLocalSectionOrigin;
        private float? _cutawayLocalY;
        private bool _isDisposed;

        public BuildSettings Settings;
        public ColliderMode Colliders;
        public float BudgetMilliseconds = 4f;
        public int MaxConcurrentBuilds;
        public float3 Focus;
        public ISectionBuildPolicy Policy;

        public SectionBuildScheduler(
            Transform parent,
            BlockStorage storage,
            BlockLookupTable table,
            BlockRegistry registry,
            FrameBudgetClock clock)
        {
            _parent = parent;
            _storage = storage;
            _table = table;
            _registry = registry;
            _clock = clock;
        }

        public int QueuedCount => _queued.Count;
        public int RunningCount => _running.Count;
        public int PooledBuildCount => _freeBuilds.Count;
        public int PooledObjectCount => _freeObjects.Count;
        public long BuildsFinished { get; private set; }
        public Dictionary<int3, SectionPresenter>.ValueCollection Objects => _objects.Values;

        private static bool IsSingleThreaded => JobsUtility.JobWorkerCount == 0;

        private int ParallelBuildLimit
        {
            get
            {
                if (IsSingleThreaded)
                {
                    return 1;
                }
                int defaultLimit = JobsUtility.JobWorkerCount + 1;
                return MaxConcurrentBuilds > 0 ? math.min(MaxConcurrentBuilds, defaultLimit) : defaultLimit;
            }
        }

        public void SetUseLocalSectionOrigin(bool useLocalSectionOrigin)
        {
            if (_useLocalSectionOrigin == useLocalSectionOrigin)
            {
                return;
            }
            _useLocalSectionOrigin = useLocalSectionOrigin;
            foreach (SectionPresenter target in _objects.Values)
            {
                target.SetUseLocalSectionOrigin(useLocalSectionOrigin);
            }
        }

        public void SetCutawayLocalY(float? cutawayLocalY)
        {
            if (_cutawayLocalY == cutawayLocalY)
            {
                return;
            }
            _cutawayLocalY = cutawayLocalY;
            foreach (SectionPresenter target in _objects.Values)
            {
                target.SetCutawayLocalY(cutawayLocalY);
            }
        }

        public void MarkDirty(int3 minBlock, int3 maxBlock, bool isUrgent)
        {
            int3 firstSection = minBlock >> 4;
            int3 lastSection = maxBlock >> 4;
            firstSection.y = math.max(firstSection.y, 0);
            lastSection.y = math.min(lastSection.y, _storage.SectionsPerColumn - 1);

            for (int sectionZ = firstSection.z; sectionZ <= lastSection.z; sectionZ++)
            {
                for (int sectionX = firstSection.x; sectionX <= lastSection.x; sectionX++)
                {
                    bool columnExists = _storage.TryGetColumn(new int2(sectionX, sectionZ), out _);
                    for (int sectionY = firstSection.y; sectionY <= lastSection.y; sectionY++)
                    {
                        var sectionPosition = new int3(sectionX, sectionY, sectionZ);
                        if (columnExists || _objects.ContainsKey(sectionPosition))
                        {
                            Enqueue(sectionPosition, isUrgent);
                        }
                    }
                }
            }
        }

        public void MarkAllDirty()
        {
            foreach (BlockColumn column in _storage.Columns)
            {
                for (int sectionY = 0; sectionY < _storage.SectionsPerColumn; sectionY++)
                {
                    Enqueue(new int3(column.Position.x, sectionY, column.Position.y), false);
                }
            }
        }

        public void RemoveColumn(int2 columnPosition)
        {
            for (int sectionY = 0; sectionY < _storage.SectionsPerColumn; sectionY++)
            {
                var sectionPosition = new int3(columnPosition.x, sectionY, columnPosition.y);
                _queued.Remove(sectionPosition);
                _urgent.Remove(sectionPosition);
                Release(sectionPosition);
            }
        }

        public void ClearAll()
        {
            _clearBuffer.Clear();
            foreach (int3 sectionPosition in _objects.Keys)
            {
                _clearBuffer.Add(sectionPosition);
            }
            for (int index = 0; index < _clearBuffer.Count; index++)
            {
                Release(_clearBuffer[index]);
            }
            _clearBuffer.Clear();
            _queued.Clear();
            _urgent.Clear();
            _heap.Clear();
        }

        public void Update()
        {
            using ProfilerMarker.AutoScope scope = UpdateMarker.Auto();
            Harvest(false, true);
            BuildUrgent();

            if (_heap.Count > 0 && math.distancesq(Focus, _heapFocus) > 64f)
            {
                RebuildHeapPriorities();
            }

            int buildLimit = ParallelBuildLimit;
            while (_heap.Count > 0 && _running.Count < buildLimit && _clock.CurrentMilliseconds < BudgetMilliseconds)
            {
                int3 sectionPosition = PopNearest();
                if (!_queued.Contains(sectionPosition))
                {
                    continue;
                }
                if (IsRunning(sectionPosition))
                {
                    _postponed.Add(sectionPosition);
                    continue;
                }
                _queued.Remove(sectionPosition);
                StartBuild(sectionPosition, false);
                if (IsSingleThreaded)
                {
                    Harvest(true, false);
                }
            }

            if (_postponed.Count > 0)
            {
                for (int index = 0; index < _postponed.Count; index++)
                {
                    PushHeap(_postponed[index]);
                }
                _postponed.Clear();
            }

            JobHandle.ScheduleBatchedJobs();
        }

        public void LateUpdate()
        {
            Harvest(false, true);
            for (int index = _cookingObjects.Count - 1; index >= 0; index--)
            {
                if (_clock.CurrentMilliseconds >= BudgetMilliseconds)
                {
                    break;
                }
                SectionPresenter target = _cookingObjects[index];
                target.FinishCooking(false);
                if (!target.IsCooking)
                {
                    _cookingObjects.RemoveAt(index);
                }
            }
            TrimWhenIdle();
        }

        public void CompleteAll()
        {
            Harvest(true, false);
            _urgent.Clear();
            int buildLimit = ParallelBuildLimit;

            while (_heap.Count > 0)
            {
                while (_heap.Count > 0 && _running.Count < buildLimit)
                {
                    int3 sectionPosition = PopNearest();
                    if (_queued.Remove(sectionPosition))
                    {
                        StartBuild(sectionPosition, false);
                    }
                }
                JobHandle.ScheduleBatchedJobs();
                Harvest(true, false);
            }

            _queued.Clear();
            for (int index = 0; index < _cookingObjects.Count; index++)
            {
                _cookingObjects[index].FinishCooking(true);
            }
            _cookingObjects.Clear();
        }

        public void ContributeMetrics(ref LandscapeMetrics metrics)
        {
            foreach (SectionPresenter target in _objects.Values)
            {
                Mesh mesh = target.Mesh;
                if (mesh != null)
                {
                    long indexCount = 0;
                    for (int subMeshIndex = 0; subMeshIndex < mesh.subMeshCount; subMeshIndex++)
                    {
                        indexCount += mesh.GetIndexCount(subMeshIndex);
                    }
                    metrics.SectionMeshCount++;
                    metrics.DrawCallCount += mesh.subMeshCount;
                    metrics.VertexCount += mesh.vertexCount;
                    metrics.TriangleCount += indexCount / 3;
                    metrics.MeshBytes += (long)mesh.vertexCount * SectionVertex.Size
                        + indexCount * (mesh.indexFormat == IndexFormat.UInt16 ? 2L : 4L);
                }
                if (target.HasColliders)
                {
                    metrics.ColliderSectionCount++;
                    metrics.ColliderBytes += target.ColliderBytes;
                }
            }
            metrics.QueuedSectionCount = _queued.Count;
            metrics.BuildingSectionCount = _running.Count;
            long buildBufferBytes = 0L;
            for (int index = 0; index < _running.Count; index++)
            {
                buildBufferBytes += _running[index].Build.MemoryBytes;
            }
            foreach (SectionBuild pooledBuild in _freeBuilds)
            {
                buildBufferBytes += pooledBuild.MemoryBytes;
            }
            metrics.WorkBufferBytes += buildBufferBytes;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;

            for (int index = 0; index < _running.Count; index++)
            {
                _running[index].Build.Dispose();
            }
            _running.Clear();

            while (_freeBuilds.Count > 0)
            {
                _freeBuilds.Pop().Dispose();
            }

            foreach (SectionPresenter target in _objects.Values)
            {
                target.Destroy();
            }
            _objects.Clear();

            while (_freeObjects.Count > 0)
            {
                _freeObjects.Pop().Destroy();
            }

            _cookingObjects.Clear();
            _heap.Clear();
            _queued.Clear();
            _urgent.Clear();
            _urgentBatch.Clear();
            _postponed.Clear();
            _clearBuffer.Clear();
        }

        internal void TrimWhenIdleNow()
        {
            while (_freeBuilds.Count > 1)
            {
                _freeBuilds.Pop().Dispose();
            }
            while (_freeObjects.Count > RetainedIdleObjects)
            {
                _freeObjects.Pop().Destroy();
            }
            _storage.TrimIdlePools();
        }

        private void TrimWhenIdle()
        {
            if (_queued.Count > 0 || _running.Count > 0)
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
                TrimWhenIdleNow();
            }
        }

        private void Enqueue(int3 sectionPosition, bool isUrgent)
        {
            if (_queued.Add(sectionPosition))
            {
                PushHeap(sectionPosition);
            }
            if (isUrgent)
            {
                _urgent.Add(sectionPosition);
            }
        }

        private void BuildUrgent()
        {
            if (_urgent.Count == 0)
            {
                return;
            }

            _urgentBatch.Clear();
            foreach (int3 sectionPosition in _urgent)
            {
                _urgentBatch.Add(sectionPosition);
            }
            _urgent.Clear();

            for (int index = 0; index < _urgentBatch.Count; index++)
            {
                int3 sectionPosition = _urgentBatch[index];
                FinishRunning(sectionPosition);
                if (_queued.Remove(sectionPosition))
                {
                    StartBuild(sectionPosition, true);
                }
            }

            JobHandle.ScheduleBatchedJobs();
            HarvestUrgentOnly();
            _urgentBatch.Clear();
        }

        private void StartBuild(int3 sectionPosition, bool isUrgent)
        {
            if (!NeedsBuild(sectionPosition) || (Policy != null && !Policy.CanBuildColumn(sectionPosition.xz)))
            {
                Release(sectionPosition);
                return;
            }

            NeighborhoodLayout layout = NeighborhoodLayout.ForLightLevels(Settings.EffectiveLightLevels);
            SectionBuild build = _freeBuilds.Count > 0 ? _freeBuilds.Pop() : new SectionBuild(layout);
            build.EnsureLayout(layout);
            _storage.CopyNeighborhood(
                sectionPosition.xz,
                sectionPosition.y,
                Settings.IsSolidBelowWorld,
                layout,
                build.NeighborhoodBlocks,
                build.NeighborhoodBoxSkyStart);

            bool shouldBuildColliders = Policy == null || Policy.ShouldBuildColliders(sectionPosition.xz);
            ColliderMode colliderMode = shouldBuildColliders ? Colliders : ColliderMode.None;
            build.Schedule(
                sectionPosition.xz,
                sectionPosition.y,
                _table.Blocks,
                _table.FaceTextureLayers,
                _table.FaceSurfaceStyles,
                _table.LightPalette,
                Settings,
                colliderMode);

            _running.Add(new RunningBuild
            {
                SectionPosition = sectionPosition,
                Build = build,
                IsUrgent = isUrgent,
            });
        }

        private void Harvest(bool shouldWait, bool shouldRespectBudget)
        {
            for (int index = 0; index < _running.Count; index++)
            {
                if (shouldRespectBudget && _clock.CurrentMilliseconds >= BudgetMilliseconds)
                {
                    return;
                }
                RunningBuild entry = _running[index];
                if (!shouldWait && !entry.Build.Handle.IsCompleted)
                {
                    continue;
                }
                entry.Build.Handle.Complete();
                Present(entry.SectionPosition, entry.Build);
                _freeBuilds.Push(entry.Build);
                _running.RemoveAt(index--);
                BuildsFinished++;
            }
        }

        private void HarvestUrgentOnly()
        {
            for (int index = 0; index < _running.Count; index++)
            {
                RunningBuild entry = _running[index];
                if (!entry.IsUrgent)
                {
                    continue;
                }
                entry.Build.Handle.Complete();
                Present(entry.SectionPosition, entry.Build);
                _freeBuilds.Push(entry.Build);
                _running.RemoveAt(index--);
                BuildsFinished++;
            }
        }

        private void FinishRunning(int3 sectionPosition)
        {
            for (int index = 0; index < _running.Count; index++)
            {
                if (!_running[index].SectionPosition.Equals(sectionPosition))
                {
                    continue;
                }
                RunningBuild entry = _running[index];
                entry.Build.Handle.Complete();
                Present(entry.SectionPosition, entry.Build);
                _freeBuilds.Push(entry.Build);
                _running.RemoveAt(index);
                BuildsFinished++;
                return;
            }
        }

        private bool IsRunning(int3 sectionPosition)
        {
            for (int index = 0; index < _running.Count; index++)
            {
                if (_running[index].SectionPosition.Equals(sectionPosition))
                {
                    return true;
                }
            }
            return false;
        }

        private void Present(int3 sectionPosition, SectionBuild build)
        {
            using ProfilerMarker.AutoScope scope = PresentMarker.Auto();
            bool hasGeometry = build.VertexCount > 0;
            bool hasColliders = (build.Colliders == ColliderMode.Boxes && build.Boxes.Length > 0)
                || (build.Colliders == ColliderMode.Mesh && build.CollisionVertexCount > 0);
            if (!_storage.TryGetColumn(sectionPosition.xz, out _) || (!hasGeometry && !hasColliders))
            {
                build.Cancel();
                Release(sectionPosition);
                return;
            }

            if (!_objects.TryGetValue(sectionPosition, out SectionPresenter target))
            {
                target = _freeObjects.Count > 0 ? _freeObjects.Pop() : new SectionPresenter(_parent);
                target.Show(sectionPosition, _useLocalSectionOrigin, _cutawayLocalY);
                _objects.Add(sectionPosition, target);
            }

            if (hasGeometry)
            {
                Mesh writableMesh = target.AcquireWritableMesh();
                if (writableMesh != null)
                {
                    build.Apply(writableMesh);
                    writableMesh.UploadMeshData(true);
                    target.SetMaterials(_registry.GetMaterials(build.PassMask));
                }
            }
            else
            {
                target.ClearVisualMesh();
            }

            target.ApplyColliders(build);
            if (target.IsCooking && !_cookingObjects.Contains(target))
            {
                _cookingObjects.Add(target);
            }
            build.Cancel();
        }

        private void Release(int3 sectionPosition)
        {
            if (!_objects.Remove(sectionPosition, out SectionPresenter target))
            {
                return;
            }
            target.Hide();
            _cookingObjects.Remove(target);
            if (_freeObjects.Count < MaxPooledObjects)
            {
                _freeObjects.Push(target);
            }
            else
            {
                target.Destroy();
            }
        }

        private bool NeedsBuild(int3 sectionPosition)
        {
            if (!_storage.TryGetColumn(sectionPosition.xz, out BlockColumn column))
            {
                return false;
            }
            SectionBlocks section = column.Sections[sectionPosition.y];
            if (!section.IsUniform)
            {
                return true;
            }
            BlockDescriptor descriptor = _table[section.UniformId];
            if (!descriptor.HasFlag(BlockFlags.IsVisible))
            {
                return Colliders != ColliderMode.None && descriptor.HasFlag(BlockFlags.IsCollidable);
            }
            if (descriptor.HasFlag(BlockFlags.IsOpaque))
            {
                return !IsUniformOpaque(sectionPosition + new int3(1, 0, 0))
                    || !IsUniformOpaque(sectionPosition + new int3(-1, 0, 0))
                    || !IsUniformOpaque(sectionPosition + new int3(0, 1, 0))
                    || !IsUniformOpaque(sectionPosition + new int3(0, -1, 0))
                    || !IsUniformOpaque(sectionPosition + new int3(0, 0, 1))
                    || !IsUniformOpaque(sectionPosition + new int3(0, 0, -1));
            }
            if (descriptor.HasFlag(BlockFlags.HidesSameNeighbor) && !descriptor.HasFlag(BlockFlags.IsCollidable))
            {
                ushort blockId = section.UniformId;
                return !IsUniformOpaqueOrSame(sectionPosition + new int3(1, 0, 0), blockId)
                    || !IsUniformOpaqueOrSame(sectionPosition + new int3(-1, 0, 0), blockId)
                    || !IsUniformOpaqueOrSame(sectionPosition + new int3(0, 1, 0), blockId)
                    || !IsUniformOpaqueOrSame(sectionPosition + new int3(0, -1, 0), blockId)
                    || !IsUniformOpaqueOrSame(sectionPosition + new int3(0, 0, 1), blockId)
                    || !IsUniformOpaqueOrSame(sectionPosition + new int3(0, 0, -1), blockId);
            }
            return true;
        }

        private bool IsUniformOpaque(int3 sectionPosition)
        {
            if (sectionPosition.y < 0)
            {
                return Settings.IsSolidBelowWorld;
            }
            if (sectionPosition.y >= _storage.SectionsPerColumn || !_storage.TryGetColumn(sectionPosition.xz, out BlockColumn column))
            {
                return false;
            }
            SectionBlocks section = column.Sections[sectionPosition.y];
            return section.IsUniform && _table[section.UniformId].HasFlag(BlockFlags.IsOpaque);
        }

        private bool IsUniformOpaqueOrSame(int3 sectionPosition, ushort blockId)
        {
            if (sectionPosition.y < 0)
            {
                return Settings.IsSolidBelowWorld;
            }
            if (sectionPosition.y >= _storage.SectionsPerColumn || !_storage.TryGetColumn(sectionPosition.xz, out BlockColumn column))
            {
                return false;
            }
            SectionBlocks section = column.Sections[sectionPosition.y];
            if (!section.IsUniform)
            {
                return false;
            }
            return section.UniformId == blockId || _table[section.UniformId].HasFlag(BlockFlags.IsOpaque);
        }

        private float DistanceSquaredToFocus(int3 sectionPosition, float3 focus)
        {
            float3 center = (float3)(sectionPosition * SectionGrid.Size) + (SectionGrid.Size * 0.5f);
            return math.distancesq(center, focus);
        }

        private void PushHeap(int3 sectionPosition)
        {
            var node = new HeapNode
            {
                SectionPosition = sectionPosition,
                DistanceSquared = DistanceSquaredToFocus(sectionPosition, _heapFocus),
            };
            int childIndex = _heap.Count;
            _heap.Add(node);
            SiftUp(childIndex);
        }

        private int3 PopNearest()
        {
            int3 nearest = _heap[0].SectionPosition;
            int lastIndex = _heap.Count - 1;
            if (lastIndex > 0)
            {
                _heap[0] = _heap[lastIndex];
                _heap.RemoveAt(lastIndex);
                SiftDown(0);
            }
            else
            {
                _heap.RemoveAt(0);
            }
            return nearest;
        }

        private void RebuildHeapPriorities()
        {
            _heapFocus = Focus;
            for (int index = 0; index < _heap.Count; index++)
            {
                HeapNode node = _heap[index];
                node.DistanceSquared = DistanceSquaredToFocus(node.SectionPosition, _heapFocus);
                _heap[index] = node;
            }
            for (int index = (_heap.Count >> 1) - 1; index >= 0; index--)
            {
                SiftDown(index);
            }
        }

        private void SiftUp(int index)
        {
            HeapNode node = _heap[index];
            while (index > 0)
            {
                int parentIndex = (index - 1) >> 1;
                if (_heap[parentIndex].DistanceSquared <= node.DistanceSquared)
                {
                    break;
                }
                _heap[index] = _heap[parentIndex];
                index = parentIndex;
            }
            _heap[index] = node;
        }

        private void SiftDown(int index)
        {
            int count = _heap.Count;
            HeapNode node = _heap[index];
            while (true)
            {
                int leftChild = (index << 1) + 1;
                if (leftChild >= count)
                {
                    break;
                }
                int smallestChild = leftChild;
                int rightChild = leftChild + 1;
                if (rightChild < count && _heap[rightChild].DistanceSquared < _heap[leftChild].DistanceSquared)
                {
                    smallestChild = rightChild;
                }
                if (node.DistanceSquared <= _heap[smallestChild].DistanceSquared)
                {
                    break;
                }
                _heap[index] = _heap[smallestChild];
                index = smallestChild;
            }
            _heap[index] = node;
        }
    }
}
