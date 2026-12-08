using System;
using Unity.Collections;
using UnityEngine;

namespace reromanlee.BlockyMesher.Clouds
{
    /// <summary>
    /// Persistent native binary cloud mask extracted from a tileable 2D texture or raw pixel span.
    /// Wraps seamlessly across negative and arbitrarily large cell coordinates via positive modulo.
    /// </summary>
    public sealed class CloudPatternMask : IDisposable
    {
        private NativeArray<byte> _cells;

        public int Width { get; }
        public int Height { get; }
        public bool IsDisposed => !_cells.IsCreated;
        internal NativeArray<byte> Cells => _cells;

        private CloudPatternMask(NativeArray<byte> cells, int width, int height)
        {
            _cells = cells;
            Width = width;
            Height = height;
        }

        /// <summary>Extracts a binary cloud mask from a readable Texture2D (uses alpha when transparent texels exist, else luminance).</summary>
        public static CloudPatternMask FromTexture(Texture2D texture, byte alphaThreshold = 128)
        {
            if (texture == null)
            {
                throw new ArgumentNullException(nameof(texture));
            }
            if (!texture.isReadable)
            {
                throw new ArgumentException($"Cloud pattern texture '{texture.name}' must have Read/Write enabled.", nameof(texture));
            }
            if (texture.width <= 0 || texture.height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(texture), "Cloud pattern texture dimensions must be positive.");
            }
            Color32[] pixels = texture.GetPixels32();
            return FromPixels(pixels, texture.width, texture.height, alphaThreshold);
        }

        /// <summary>Extracts a binary cloud mask from raw RGBA32 pixels (row-major bottom-to-top).</summary>
        public static CloudPatternMask FromPixels(ReadOnlySpan<Color32> pixels, int width, int height, byte alphaThreshold = 128)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Cloud pattern dimensions must be positive.");
            }
            int expectedLength = width * height;
            if (pixels.Length < expectedLength)
            {
                throw new ArgumentException($"Pixel span length ({pixels.Length}) is smaller than {width}x{height}.", nameof(pixels));
            }

            byte threshold = alphaThreshold < 1 ? (byte)1 : alphaThreshold;
            bool hasTransparentPixel = false;
            for (int index = 0; index < expectedLength; index++)
            {
                if (pixels[index].a < threshold)
                {
                    hasTransparentPixel = true;
                    break;
                }
            }

            var cells = new NativeArray<byte>(expectedLength, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (hasTransparentPixel)
            {
                for (int index = 0; index < expectedLength; index++)
                {
                    cells[index] = pixels[index].a >= threshold ? (byte)1 : (byte)0;
                }
            }
            else
            {
                for (int index = 0; index < expectedLength; index++)
                {
                    Color32 pixel = pixels[index];
                    int luminance = (pixel.r * 77 + pixel.g * 150 + pixel.b * 29) >> 8;
                    cells[index] = luminance >= threshold ? (byte)1 : (byte)0;
                }
            }

            return new CloudPatternMask(cells, width, height);
        }

        /// <summary>Creates a cloud pattern mask directly from binary 0/1 cell flags.</summary>
        public static CloudPatternMask FromMask(ReadOnlySpan<byte> mask, int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Cloud pattern dimensions must be positive.");
            }
            int expectedLength = width * height;
            if (mask.Length < expectedLength)
            {
                throw new ArgumentException($"Mask length ({mask.Length}) is smaller than {width}x{height}.", nameof(mask));
            }

            var cells = new NativeArray<byte>(expectedLength, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int index = 0; index < expectedLength; index++)
            {
                cells[index] = mask[index] != 0 ? (byte)1 : (byte)0;
            }
            return new CloudPatternMask(cells, width, height);
        }

        /// <summary>Returns a non-negative remainder in [0, divisor - 1] for any signed integer.</summary>
        public static int PositiveModulo(int value, int divisor)
        {
            int remainder = value % divisor;
            return remainder < 0 ? remainder + divisor : remainder;
        }

        /// <summary>Samples whether the infinite wrapped pattern is solid at the signed cloud cell coordinate.</summary>
        public bool IsSolid(int cellX, int cellZ)
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(CloudPatternMask));
            }
            int wrappedX = PositiveModulo(cellX, Width);
            int wrappedZ = PositiveModulo(cellZ, Height);
            return _cells[wrappedZ * Width + wrappedX] != 0;
        }

        public void Dispose()
        {
            if (_cells.IsCreated)
            {
                _cells.Dispose();
            }
        }
    }
}
