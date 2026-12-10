using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>
    /// Reusable native workspace for one section build sized to the active NeighborhoodLayout
    /// (32^3 at 7 light levels up to 48^3 at 15 light levels) running LightJob -> MeshJob + Colliders.
    /// </summary>
    internal sealed class SectionBuild : IDisposable
    {
        public static readonly Bounds FallbackSectionBounds = new Bounds(new Vector3(8f, 8f, 8f), new Vector3(16f, 16f, 16f));

        public static int MemoryBytesFor(int lightLevels)
        {
            NeighborhoodLayout layout = NeighborhoodLayout.ForLightLevels(lightLevels);
            return layout.Volume * (2 + 1 + 1 + 1 + 4) + layout.Area + 28;
        }

        private static readonly LightConnectionTable SharedConnectionTable = LightConnectionTable.Create();

        public int2 ColumnPosition { get; private set; }
        public int SectionY { get; private set; }
        public JobHandle Handle { get; private set; }
        public ColliderMode Colliders { get; private set; }
        public NeighborhoodLayout Layout => _layout;
        public int MemoryBytes => _layout.Volume * (2 + 1 + 1 + 1 + 4) + _layout.Area + 28;

        private NeighborhoodLayout _layout;
        private NativeArray<ushort> _blocks;
        private NativeArray<byte> _boxSkyStart;
        private NativeArray<byte> _flags;
        private NativeArray<byte> _sky;
        private NativeArray<byte> _blockLight;
        private NativeArray<int> _queue;
        private NativeArray<int> _passMask = new NativeArray<int>(1, Allocator.Persistent);
        private NativeArray<Bounds> _meshBounds = new NativeArray<Bounds>(1, Allocator.Persistent);
        private NativeList<BoxRange> _boxes = new NativeList<BoxRange>(Allocator.Persistent);

        private Mesh.MeshDataArray _meshData;
        private bool _hasMeshData;
        private Mesh.MeshDataArray _collisionData;
        private bool _hasCollisionData;
        private bool _isDisposed;

        public SectionBuild() : this(NeighborhoodLayout.Default)
        {
        }

        public SectionBuild(NeighborhoodLayout layout)
        {
            AllocateNeighborhoodBuffers(layout);
        }

        public NativeArray<ushort> NeighborhoodBlocks => _blocks;
        public NativeArray<byte> NeighborhoodBoxSkyStart => _boxSkyStart;
        internal NativeArray<byte> Flags => _flags;
        internal NativeArray<byte> Sky => _sky;
        internal NativeArray<byte> BlockLight => _blockLight;
        internal Mesh.MeshData Result => _meshData[0];

        public int PassMask => _passMask[0];
        public Bounds ComputedBounds => _meshBounds[0];
        public int VertexCount => _hasMeshData ? _meshData[0].vertexCount : 0;
        public NativeList<BoxRange> Boxes => _boxes;

        /// <summary>Ensures native neighborhood buffers match the requested light-level layout (0 B when unchanged).</summary>
        public void EnsureLayout(NeighborhoodLayout layout)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SectionBuild));
            }
            if (_layout.Size == layout.Size && _blocks.IsCreated)
            {
                _layout = layout;
                return;
            }
            Cancel();
            DisposeNeighborhoodBuffers();
            AllocateNeighborhoodBuffers(layout);
        }

        public JobHandle Schedule(
            int2 columnPosition,
            int sectionY,
            NativeArray<BlockDescriptor> blockDescriptors,
            NativeArray<byte> faceTextureLayers,
            NativeArray<byte> faceSurfaceStyles,
            NativeArray<Color32> lightPalette,
            BuildSettings settings,
            ColliderMode colliderMode = ColliderMode.None)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SectionBuild));
            }
            Cancel();
            NeighborhoodLayout targetLayout = NeighborhoodLayout.ForLightLevels(settings.EffectiveLightLevels);
            EnsureLayout(targetLayout);

            ColumnPosition = columnPosition;
            SectionY = sectionY;
            Colliders = colliderMode;

            _meshData = Mesh.AllocateWritableMeshData(1);
            _hasMeshData = true;
            int boxBottomY = sectionY * SectionGrid.Size - _layout.BorderBlocks;

            JobHandle lightHandle = new LightJob
            {
                Layout = _layout,
                Blocks = _blocks,
                BoxSkyStart = _boxSkyStart,
                BlockDescriptors = blockDescriptors,
                BoxBottomY = boxBottomY,
                IsSolidBelowWorld = settings.IsSolidBelowWorld,
                Flags = _flags,
                Sky = _sky,
                BlockLight = _blockLight,
                Queue = _queue,
            }.Schedule();

            JobHandle meshHandle = new MeshJob
            {
                Layout = _layout,
                Blocks = _blocks,
                Flags = _flags,
                Sky = _sky,
                BlockLight = _blockLight,
                BlockDescriptors = blockDescriptors,
                FaceTextureLayers = faceTextureLayers,
                FaceSurfaceStyles = faceSurfaceStyles,
                LightPalette = lightPalette,
                ConnectionTable = SharedConnectionTable,
                HasSmoothLighting = settings.HasSmoothLighting,
                IsGreedyMeshingEnabled = settings.IsGreedyMeshingEnabled,
                Output = _meshData[0],
                PassMask = _passMask,
                MeshBounds = _meshBounds,
            }.Schedule(lightHandle);

            JobHandle collisionHandle = default;
            if (colliderMode == ColliderMode.Mesh)
            {
                _collisionData = Mesh.AllocateWritableMeshData(1);
                _hasCollisionData = true;
                collisionHandle = new CollisionMeshJob
                {
                    Layout = _layout,
                    Flags = _flags,
                    Output = _collisionData[0],
                }.Schedule(lightHandle);
            }
            else if (colliderMode == ColliderMode.Boxes)
            {
                collisionHandle = new BoxMergeJob
                {
                    Layout = _layout,
                    Flags = _flags,
                    Boxes = _boxes,
                }.Schedule(lightHandle);
            }

            Handle = JobHandle.CombineDependencies(meshHandle, collisionHandle);
            return Handle;
        }

        public void Apply(Mesh mesh)
        {
            Handle.Complete();
            if (!_hasMeshData)
            {
                return;
            }
            Mesh.ApplyAndDisposeWritableMeshData(_meshData, mesh, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            _hasMeshData = false;
            mesh.bounds = _meshBounds[0];
        }

        public void ApplyCollision(Mesh mesh)
        {
            Handle.Complete();
            if (!_hasCollisionData)
            {
                return;
            }
            Mesh.ApplyAndDisposeWritableMeshData(_collisionData, mesh, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            _hasCollisionData = false;
            mesh.bounds = FallbackSectionBounds;
        }

        public void Cancel()
        {
            Handle.Complete();
            if (_hasMeshData)
            {
                _meshData.Dispose();
                _hasMeshData = false;
            }
            if (_hasCollisionData)
            {
                _collisionData.Dispose();
                _hasCollisionData = false;
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            Cancel();
            DisposeNeighborhoodBuffers();
            if (_passMask.IsCreated)
            {
                _passMask.Dispose();
            }
            if (_meshBounds.IsCreated)
            {
                _meshBounds.Dispose();
            }
            if (_boxes.IsCreated)
            {
                _boxes.Dispose();
            }
        }

        private void AllocateNeighborhoodBuffers(NeighborhoodLayout layout)
        {
            _layout = layout;
            _blocks = new NativeArray<ushort>(layout.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _boxSkyStart = new NativeArray<byte>(layout.Area, Allocator.Persistent);
            _flags = new NativeArray<byte>(layout.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _sky = new NativeArray<byte>(layout.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _blockLight = new NativeArray<byte>(layout.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _queue = new NativeArray<int>(layout.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void DisposeNeighborhoodBuffers()
        {
            if (_blocks.IsCreated)
            {
                _blocks.Dispose();
            }
            if (_boxSkyStart.IsCreated)
            {
                _boxSkyStart.Dispose();
            }
            if (_flags.IsCreated)
            {
                _flags.Dispose();
            }
            if (_sky.IsCreated)
            {
                _sky.Dispose();
            }
            if (_blockLight.IsCreated)
            {
                _blockLight.Dispose();
            }
            if (_queue.IsCreated)
            {
                _queue.Dispose();
            }
        }
    }
}
