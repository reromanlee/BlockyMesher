using System;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Props
{
    /// <summary>
    /// Reusable native workspace for zero-allocation steady-state 3D voxel prop mesh generation.
    /// Owns persistent voxel, palette, and bounds buffers released idempotently on Dispose.
    /// </summary>
    public sealed class VoxelMeshWorkspace : IDisposable
    {
        private NativeArray<byte> _voxelScratch;
        private NativeArray<Color32> _paletteScratch;
        private NativeArray<Bounds> _boundsBuffer;
        private bool _isDisposed;

        public VoxelMeshWorkspace(int initialVoxelCapacity = 512)
        {
            int capacity = Mathf.Clamp(
                initialVoxelCapacity,
                16,
                VoxelModelAsset.MaxDimension * VoxelModelAsset.MaxDimension * VoxelModelAsset.MaxDimension);
            _voxelScratch = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _paletteScratch = new NativeArray<Color32>(VoxelModelAsset.MaxPaletteLength, Allocator.Persistent);
            _boundsBuffer = new NativeArray<Bounds>(1, Allocator.Persistent);
        }

        public bool IsDisposed => _isDisposed;

        /// <summary>Builds a <see cref="VoxelModelAsset"/> into <paramref name="destinationMesh"/> using default settings.</summary>
        public void BuildInto(VoxelModelAsset model, Mesh destinationMesh)
        {
            BuildInto(model, destinationMesh, VoxelBuildSettings.Default);
        }

        /// <summary>Builds a <see cref="VoxelModelAsset"/> directly into <paramref name="destinationMesh"/> with zero steady-state allocations.</summary>
        public void BuildInto(VoxelModelAsset model, Mesh destinationMesh, VoxelBuildSettings settings)
        {
            ThrowIfDisposed();
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }

            VoxelBuildSettings effectiveSettings = settings.Sanitized();
            effectiveSettings.PixelsPerUnit = effectiveSettings.ResolvePixelsPerUnit(model.PixelsPerUnit);
            effectiveSettings.Pivot = effectiveSettings.ResolvePivot(model.Pivot);
            effectiveSettings.HasPivotOverride = true;

            BuildInto(
                model.Voxels.AsSpan(),
                model.SizeX,
                model.SizeY,
                model.SizeZ,
                model.Palette.AsSpan(),
                destinationMesh,
                effectiveSettings);
        }

        /// <summary>Builds raw palette-indexed voxels (X fastest, then Z, then Y) into <paramref name="destinationMesh"/>.</summary>
        public void BuildInto(
            ReadOnlySpan<byte> voxels,
            int sizeX,
            int sizeY,
            int sizeZ,
            ReadOnlySpan<Color32> palette,
            Mesh destinationMesh,
            VoxelBuildSettings settings)
        {
            ThrowIfDisposed();
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }
            ValidateDimensions(sizeX, sizeY, sizeZ, voxels.Length);

            int volume = sizeX * sizeY * sizeZ;
            EnsureVoxelCapacity(volume);
            voxels.Slice(0, volume).CopyTo(_voxelScratch.AsSpan().Slice(0, volume));

            Span<Color32> paletteSpan = _paletteScratch.AsSpan();
            paletteSpan.Clear();
            int copyPaletteCount = Mathf.Min(palette.Length, VoxelModelAsset.MaxPaletteLength);
            if (copyPaletteCount > 0)
            {
                palette.Slice(0, copyPaletteCount).CopyTo(paletteSpan.Slice(0, copyPaletteCount));
            }
            paletteSpan[0] = default;

            ExecuteIntoMesh(_voxelScratch, sizeX, sizeY, sizeZ, _paletteScratch, destinationMesh, settings);
        }

        /// <summary>Builds native palette-indexed voxel arrays directly with zero managed copies.</summary>
        public void BuildInto(
            NativeArray<byte> voxels,
            int sizeX,
            int sizeY,
            int sizeZ,
            NativeArray<Color32> palette,
            Mesh destinationMesh,
            VoxelBuildSettings settings)
        {
            ThrowIfDisposed();
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }
            if (!voxels.IsCreated)
            {
                throw new ArgumentException("Voxel NativeArray is not created.", nameof(voxels));
            }
            if (!palette.IsCreated)
            {
                throw new ArgumentException("Palette NativeArray is not created.", nameof(palette));
            }
            ValidateDimensions(sizeX, sizeY, sizeZ, voxels.Length);

            int volume = sizeX * sizeY * sizeZ;
            EnsureVoxelCapacity(volume);
            NativeArray<byte>.Copy(voxels, 0, _voxelScratch, 0, volume);

            Span<Color32> paletteSpan = _paletteScratch.AsSpan();
            paletteSpan.Clear();
            int copyPaletteCount = Mathf.Min(palette.Length, VoxelModelAsset.MaxPaletteLength);
            if (copyPaletteCount > 0)
            {
                NativeArray<Color32>.Copy(palette, 0, _paletteScratch, 0, copyPaletteCount);
            }
            paletteSpan[0] = default;

            ExecuteIntoMesh(_voxelScratch, sizeX, sizeY, sizeZ, _paletteScratch, destinationMesh, settings);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            if (_voxelScratch.IsCreated)
            {
                _voxelScratch.Dispose();
                _voxelScratch = default;
            }
            if (_paletteScratch.IsCreated)
            {
                _paletteScratch.Dispose();
                _paletteScratch = default;
            }
            if (_boundsBuffer.IsCreated)
            {
                _boundsBuffer.Dispose();
                _boundsBuffer = default;
            }
        }

        private void ExecuteIntoMesh(
            NativeArray<byte> voxels,
            int sizeX,
            int sizeY,
            int sizeZ,
            NativeArray<Color32> palette,
            Mesh destinationMesh,
            VoxelBuildSettings settings)
        {
            VoxelBuildSettings sanitized = settings.Sanitized();
            int pixelsPerUnit = sanitized.ResolvePixelsPerUnit(VoxelModelAsset.DefaultPixelsPerUnit);
            Vector3 pivot = sanitized.HasPivotOverride ? sanitized.Pivot : new Vector3(0.5f, 0f, 0.5f);

            Mesh.MeshDataArray meshDataArray = Mesh.AllocateWritableMeshData(1);
            bool isApplied = false;
            try
            {
                var job = new VoxelMeshJob
                {
                    Voxels = voxels,
                    Palette = palette,
                    SizeX = sizeX,
                    SizeY = sizeY,
                    SizeZ = sizeZ,
                    PixelsPerUnit = pixelsPerUnit,
                    Pivot = pivot,
                    IsGreedyMeshingEnabled = sanitized.IsGreedyMeshingEnabled,
                    Output = meshDataArray[0],
                    MeshBounds = _boundsBuffer,
                };
                job.Run();

                Mesh.ApplyAndDisposeWritableMeshData(
                    meshDataArray,
                    destinationMesh,
                    MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                isApplied = true;
                destinationMesh.bounds = _boundsBuffer[0];
                if (sanitized.ShouldMarkNoLongerReadable)
                {
                    destinationMesh.UploadMeshData(true);
                }
            }
            finally
            {
                if (!isApplied)
                {
                    meshDataArray.Dispose();
                }
            }
        }

        private void EnsureVoxelCapacity(int requiredVoxels)
        {
            if (_voxelScratch.IsCreated && _voxelScratch.Length >= requiredVoxels)
            {
                return;
            }
            int nextCapacity = _voxelScratch.IsCreated ? _voxelScratch.Length : 512;
            while (nextCapacity < requiredVoxels)
            {
                nextCapacity *= 2;
            }
            if (_voxelScratch.IsCreated)
            {
                _voxelScratch.Dispose();
            }
            _voxelScratch = new NativeArray<byte>(nextCapacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(VoxelMeshWorkspace));
            }
        }

        private static void ValidateDimensions(int sizeX, int sizeY, int sizeZ, int voxelCount)
        {
            if (sizeX < VoxelModelAsset.MinDimension || sizeX > VoxelModelAsset.MaxDimension)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeX), sizeX, $"Voxel X size must be in {VoxelModelAsset.MinDimension}..{VoxelModelAsset.MaxDimension}.");
            }
            if (sizeY < VoxelModelAsset.MinDimension || sizeY > VoxelModelAsset.MaxDimension)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeY), sizeY, $"Voxel Y size must be in {VoxelModelAsset.MinDimension}..{VoxelModelAsset.MaxDimension}.");
            }
            if (sizeZ < VoxelModelAsset.MinDimension || sizeZ > VoxelModelAsset.MaxDimension)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeZ), sizeZ, $"Voxel Z size must be in {VoxelModelAsset.MinDimension}..{VoxelModelAsset.MaxDimension}.");
            }
            int requiredVoxels = sizeX * sizeY * sizeZ;
            if (voxelCount < requiredVoxels)
            {
                throw new ArgumentException($"Voxel buffer requires at least {requiredVoxels} bytes for {sizeX}x{sizeY}x{sizeZ}, got {voxelCount}.");
            }
        }
    }
}
