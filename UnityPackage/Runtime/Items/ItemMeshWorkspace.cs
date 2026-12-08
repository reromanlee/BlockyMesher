using System;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Items
{
    /// <summary>
    /// Reusable native workspace for zero-allocation steady-state 3D item mesh generation.
    /// Owns persistent scratch pixel and bounds buffers released idempotently on Dispose.
    /// </summary>
    public sealed class ItemMeshWorkspace : IDisposable
    {
        private NativeArray<Color32> _pixelScratch;
        private NativeArray<Bounds> _boundsBuffer;
        private bool _isDisposed;

        public ItemMeshWorkspace(int initialPixelCapacity = 256)
        {
            int capacity = Mathf.Max(16, initialPixelCapacity);
            _pixelScratch = new NativeArray<Color32>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _boundsBuffer = new NativeArray<Bounds>(1, Allocator.Persistent);
        }

        public bool IsDisposed => _isDisposed;

        /// <summary>Extrudes a readable Texture2D directly into <paramref name="destinationMesh"/>.</summary>
        public void BuildInto(Texture2D texture, Mesh destinationMesh, ItemBuildSettings settings)
        {
            if (texture == null)
            {
                throw new ArgumentNullException(nameof(texture));
            }
            BuildRegionInto(texture, new RectInt(0, 0, texture.width, texture.height), destinationMesh, settings);
        }

        /// <summary>Extrudes a Sprite's texture sub-rect directly into <paramref name="destinationMesh"/>.</summary>
        public void BuildInto(Sprite sprite, Mesh destinationMesh, ItemBuildSettings settings)
        {
            if (sprite == null)
            {
                throw new ArgumentNullException(nameof(sprite));
            }
            if (sprite.texture == null)
            {
                throw new ArgumentException($"Sprite '{sprite.name}' has no backing Texture2D.", nameof(sprite));
            }
            Rect textureRect = sprite.textureRect;
            var region = new RectInt(
                Mathf.FloorToInt(textureRect.x),
                Mathf.FloorToInt(textureRect.y),
                Mathf.RoundToInt(textureRect.width),
                Mathf.RoundToInt(textureRect.height));
            BuildRegionInto(sprite.texture, region, destinationMesh, settings);
        }

        /// <summary>Extrudes a raw Color32 pixel span (row-major bottom-to-top) into <paramref name="destinationMesh"/>.</summary>
        public void BuildInto(
            ReadOnlySpan<Color32> pixels,
            int width,
            int height,
            Mesh destinationMesh,
            ItemBuildSettings settings)
        {
            ThrowIfDisposed();
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Item texture dimensions must be positive.");
            }
            int expectedLength = checked(width * height);
            if (pixels.Length < expectedLength)
            {
                throw new ArgumentException($"Pixel span requires at least {expectedLength} elements for {width}x{height}, got {pixels.Length}.", nameof(pixels));
            }

            EnsurePixelCapacity(expectedLength);
            pixels.Slice(0, expectedLength).CopyTo(_pixelScratch.AsSpan().Slice(0, expectedLength));
            ExecuteIntoMesh(_pixelScratch, width, width, height, 0, 0, width, height, destinationMesh, settings);
        }

        /// <summary>Extrudes a native Color32 pixel array directly with zero managed copies.</summary>
        public void BuildInto(
            NativeArray<Color32> pixels,
            int textureWidth,
            int textureHeight,
            RectInt region,
            Mesh destinationMesh,
            ItemBuildSettings settings)
        {
            ThrowIfDisposed();
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }
            if (!pixels.IsCreated)
            {
                throw new ArgumentException("Pixel NativeArray is not created.", nameof(pixels));
            }
            ValidateRegion(textureWidth, textureHeight, region, pixels.Length);
            int totalPixels = textureWidth * textureHeight;
            EnsurePixelCapacity(totalPixels);
            NativeArray<Color32>.Copy(pixels, 0, _pixelScratch, 0, totalPixels);
            ExecuteIntoMesh(
                _pixelScratch,
                textureWidth,
                textureWidth,
                textureHeight,
                region.x,
                region.y,
                region.width,
                region.height,
                destinationMesh,
                settings);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            if (_pixelScratch.IsCreated)
            {
                _pixelScratch.Dispose();
                _pixelScratch = default;
            }
            if (_boundsBuffer.IsCreated)
            {
                _boundsBuffer.Dispose();
                _boundsBuffer = default;
            }
        }

        private void BuildRegionInto(Texture2D texture, RectInt region, Mesh destinationMesh, ItemBuildSettings settings)
        {
            ThrowIfDisposed();
            if (destinationMesh == null)
            {
                throw new ArgumentNullException(nameof(destinationMesh));
            }
            if (!texture.isReadable)
            {
                throw new ArgumentException(
                    $"Texture '{texture.name}' is not readable; enable Read/Write in Texture Importer or pass Color32 pixels directly.",
                    nameof(texture));
            }

            int textureWidth = texture.width;
            int textureHeight = texture.height;
            ValidateRegion(textureWidth, textureHeight, region, textureWidth * textureHeight);

            if (texture.format == TextureFormat.RGBA32)
            {
                NativeArray<Color32> rawPixels = texture.GetRawTextureData<Color32>();
                if (rawPixels.Length >= textureWidth * textureHeight)
                {
                    ExecuteIntoMesh(
                        rawPixels,
                        textureWidth,
                        textureWidth,
                        textureHeight,
                        region.x,
                        region.y,
                        region.width,
                        region.height,
                        destinationMesh,
                        settings);
                    return;
                }
            }

            Color32[] managedPixels = texture.GetPixels32();
            EnsurePixelCapacity(managedPixels.Length);
            managedPixels.AsSpan().CopyTo(_pixelScratch.AsSpan().Slice(0, managedPixels.Length));
            ExecuteIntoMesh(
                _pixelScratch,
                textureWidth,
                textureWidth,
                textureHeight,
                region.x,
                region.y,
                region.width,
                region.height,
                destinationMesh,
                settings);
        }

        private void ExecuteIntoMesh(
            NativeArray<Color32> pixels,
            int pixelRowStride,
            int textureWidth,
            int textureHeight,
            int regionX,
            int regionY,
            int regionWidth,
            int regionHeight,
            Mesh destinationMesh,
            ItemBuildSettings settings)
        {
            ItemBuildSettings sanitized = settings.Sanitized();
            Mesh.MeshDataArray meshDataArray = Mesh.AllocateWritableMeshData(1);
            bool isApplied = false;
            try
            {
                var job = new ItemMeshJob
                {
                    Pixels = pixels,
                    PixelRowStride = pixelRowStride,
                    TextureWidth = textureWidth,
                    TextureHeight = textureHeight,
                    RegionX = regionX,
                    RegionY = regionY,
                    RegionWidth = regionWidth,
                    RegionHeight = regionHeight,
                    AlphaThreshold = sanitized.AlphaThreshold,
                    Pivot = sanitized.Pivot,
                    PreserveAspectRatio = sanitized.PreserveAspectRatio,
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

        private void EnsurePixelCapacity(int requiredPixels)
        {
            if (_pixelScratch.IsCreated && _pixelScratch.Length >= requiredPixels)
            {
                return;
            }
            int nextCapacity = _pixelScratch.IsCreated ? _pixelScratch.Length : 256;
            while (nextCapacity < requiredPixels)
            {
                nextCapacity *= 2;
            }
            if (_pixelScratch.IsCreated)
            {
                _pixelScratch.Dispose();
            }
            _pixelScratch = new NativeArray<Color32>(nextCapacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(ItemMeshWorkspace));
            }
        }

        private static void ValidateRegion(int textureWidth, int textureHeight, RectInt region, int pixelCount)
        {
            if (textureWidth <= 0 || textureHeight <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(textureWidth), "Texture dimensions must be positive.");
            }
            if (region.x < 0 || region.y < 0 || region.width <= 0 || region.height <= 0
                || region.x + region.width > textureWidth
                || region.y + region.height > textureHeight)
            {
                throw new ArgumentOutOfRangeException(nameof(region), $"Region {region} lies outside {textureWidth}x{textureHeight} texture bounds.");
            }
            long requiredPixels = (long)textureWidth * textureHeight;
            if (pixelCount < requiredPixels)
            {
                throw new ArgumentException($"Pixel buffer requires {requiredPixels} pixels, got {pixelCount}.");
            }
        }
    }
}
