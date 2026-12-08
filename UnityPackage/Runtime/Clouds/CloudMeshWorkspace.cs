using System;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Clouds
{
    /// <summary>
    /// Reusable persistent Burst scratch workspace for zero-allocation steady-state cloud mesh rebuilds.
    /// </summary>
    public sealed class CloudMeshWorkspace : IDisposable
    {
        public const string ShaderName = "reromanlee/BlockyMesher/Clouds";

        private NativeArray<byte> _windowMask;
        private NativeArray<byte> _visitedMask;
        private NativeList<CloudVertex> _vertices;
        private NativeList<int> _indices;
        private NativeArray<Bounds> _boundsOutput;
        private bool _isDisposed;

        public bool IsDisposed => _isDisposed;

        public CloudMeshWorkspace(int initialViewRadiusCells = 24)
        {
            int radius = Mathf.Clamp(initialViewRadiusCells, 1, CloudSettings.MaximumViewRadiusCells);
            int diameter = radius * 2 + 1;
            int area = diameter * diameter;
            _windowMask = new NativeArray<byte>(area, Allocator.Persistent);
            _visitedMask = new NativeArray<byte>(area, Allocator.Persistent);
            _vertices = new NativeList<CloudVertex>(Mathf.Max(256, area * 2), Allocator.Persistent);
            _indices = new NativeList<int>(Mathf.Max(384, area * 3), Allocator.Persistent);
            _boundsOutput = new NativeArray<Bounds>(1, Allocator.Persistent);
        }

        /// <summary>
        /// Rebuilds the circular cloud sliding window centered at (originCellX, originCellZ) directly into targetMesh.
        /// Allocates zero managed memory in steady state once native capacities cover ViewRadiusCells.
        /// </summary>
        public Bounds BuildInto(
            CloudPatternMask pattern,
            int originCellX,
            int originCellZ,
            Mesh targetMesh,
            CloudSettings settings)
        {
            ThrowIfDisposed();
            if (pattern == null)
            {
                throw new ArgumentNullException(nameof(pattern));
            }
            if (pattern.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(CloudPatternMask));
            }
            if (targetMesh == null)
            {
                throw new ArgumentNullException(nameof(targetMesh));
            }

            CloudSettings sanitized = settings.Sanitized();
            EnsureWindowCapacity(sanitized.ViewRadiusCells);

            Mesh.MeshDataArray meshDataArray = Mesh.AllocateWritableMeshData(1);
            var job = new CloudMeshJob
            {
                PatternCells = pattern.Cells,
                PatternWidth = pattern.Width,
                PatternHeight = pattern.Height,
                OriginCellX = originCellX,
                OriginCellZ = originCellZ,
                ViewRadiusCells = sanitized.ViewRadiusCells,
                CellSizeMeters = sanitized.CellSizeMeters,
                ThicknessMeters = sanitized.ThicknessMeters,
                RenderMode = sanitized.RenderMode,
                WindowMask = _windowMask,
                VisitedMask = _visitedMask,
                Vertices = _vertices,
                Indices = _indices,
                Output = meshDataArray[0],
                MeshBounds = _boundsOutput,
            };

            try
            {
                job.Run();
            }
            catch
            {
                meshDataArray.Dispose();
                throw;
            }

            Bounds tightBounds = _boundsOutput[0];
            Mesh.ApplyAndDisposeWritableMeshData(
                meshDataArray,
                targetMesh,
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            targetMesh.bounds = tightBounds;
            return tightBounds;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            if (_windowMask.IsCreated)
            {
                _windowMask.Dispose();
            }
            if (_visitedMask.IsCreated)
            {
                _visitedMask.Dispose();
            }
            if (_vertices.IsCreated)
            {
                _vertices.Dispose();
            }
            if (_indices.IsCreated)
            {
                _indices.Dispose();
            }
            if (_boundsOutput.IsCreated)
            {
                _boundsOutput.Dispose();
            }
        }

        private void EnsureWindowCapacity(int viewRadiusCells)
        {
            int diameter = viewRadiusCells * 2 + 1;
            int requiredArea = diameter * diameter;
            if (_windowMask.Length >= requiredArea)
            {
                return;
            }
            if (_windowMask.IsCreated)
            {
                _windowMask.Dispose();
            }
            if (_visitedMask.IsCreated)
            {
                _visitedMask.Dispose();
            }
            _windowMask = new NativeArray<byte>(requiredArea, Allocator.Persistent);
            _visitedMask = new NativeArray<byte>(requiredArea, Allocator.Persistent);
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(CloudMeshWorkspace));
            }
        }
    }
}
