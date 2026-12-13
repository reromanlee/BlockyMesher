using System;
using System.Collections.Generic;
using System.IO;
using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>
    /// Lossless horizontal Y-slice strip codec converting between <see cref="VoxelModelAsset"/> grids and
    /// <c>(SizeX * SizeY) x SizeZ</c> RGBA32 <see cref="Texture2D"/> / .png strips for external pixel editors.
    /// </summary>
    public static class VoxelSliceStripCodec
    {
        public const byte DefaultAlphaThreshold = 128;

        /// <summary>Renders a <see cref="VoxelModelAsset"/> into a new <c>(SizeX * SizeY) x SizeZ</c> RGBA32 Texture2D.</summary>
        public static Texture2D ExportToTexture(VoxelModelAsset model)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            int sizeX = model.SizeX;
            int sizeY = model.SizeY;
            int sizeZ = model.SizeZ;
            int stripWidth = sizeX * sizeY;
            int stripHeight = sizeZ;

            var pixels = new Color32[stripWidth * stripHeight];
            for (int y = 0; y < sizeY; y++)
            {
                int sliceOffsetX = y * sizeX;
                for (int z = 0; z < sizeZ; z++)
                {
                    int rowOffset = z * stripWidth + sliceOffsetX;
                    for (int x = 0; x < sizeX; x++)
                    {
                        byte paletteIndex = model.GetVoxel(x, y, z);
                        pixels[rowOffset + x] = paletteIndex == 0
                            ? default
                            : model.ResolveColor(paletteIndex);
                    }
                }
            }

            var texture = new Texture2D(stripWidth, stripHeight, TextureFormat.RGBA32, false)
            {
                name = string.IsNullOrEmpty(model.name) ? "VoxelSlices" : $"{model.name}_Slices",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>Encodes a <see cref="VoxelModelAsset"/> into lossless PNG slice-strip bytes.</summary>
        public static byte[] ExportToPngBytes(VoxelModelAsset model)
        {
            Texture2D texture = ExportToTexture(model);
            try
            {
                return texture.EncodeToPNG();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>Atomically writes a <see cref="VoxelModelAsset"/> slice strip to <paramref name="filePath"/>.</summary>
        public static void ExportToPngFile(VoxelModelAsset model, string filePath)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Target PNG file path must be non-empty.", nameof(filePath));
            }

            byte[] pngBytes = ExportToPngBytes(model);
            string fullPath = Path.GetFullPath(filePath);
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(tempPath, pngBytes);
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
                File.Move(tempPath, fullPath);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        /// <summary>Imports a PNG file into <paramref name="destinationModel"/> atomically on success.</summary>
        public static bool TryImportFromPngFile(
            string filePath,
            Vector3Int modelSize,
            VoxelModelAsset destinationModel,
            out string errorMessage,
            byte alphaThreshold = DefaultAlphaThreshold)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                errorMessage = $"PNG slice strip file '{filePath}' does not exist.";
                return false;
            }
            byte[] pngBytes = File.ReadAllBytes(filePath);
            return TryImportFromPngBytes(pngBytes, modelSize, destinationModel, out errorMessage, alphaThreshold);
        }

        /// <summary>Decodes PNG slice-strip bytes into <paramref name="destinationModel"/> atomically on success.</summary>
        public static bool TryImportFromPngBytes(
            byte[] pngBytes,
            Vector3Int modelSize,
            VoxelModelAsset destinationModel,
            out string errorMessage,
            byte alphaThreshold = DefaultAlphaThreshold)
        {
            if (pngBytes == null || pngBytes.Length == 0)
            {
                errorMessage = "PNG slice strip byte buffer is empty.";
                return false;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(pngBytes, false))
                {
                    errorMessage = "Failed to decode PNG slice strip image data.";
                    return false;
                }
                return TryImportFromTexture(texture, modelSize, destinationModel, out errorMessage, alphaThreshold);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>Imports a readable horizontal Y-slice <see cref="Texture2D"/> into <paramref name="destinationModel"/>.</summary>
        public static bool TryImportFromTexture(
            Texture2D stripTexture,
            Vector3Int modelSize,
            VoxelModelAsset destinationModel,
            out string errorMessage,
            byte alphaThreshold = DefaultAlphaThreshold)
        {
            if (stripTexture == null)
            {
                errorMessage = "Slice strip texture is null.";
                return false;
            }
            if (!stripTexture.isReadable)
            {
                errorMessage = $"Slice strip texture '{stripTexture.name}' is not readable; enable Read/Write in Texture Importer.";
                return false;
            }

            Color32[] pixels = stripTexture.GetPixels32();
            return TryImportFromPixels(
                pixels,
                stripTexture.width,
                stripTexture.height,
                modelSize,
                destinationModel,
                out errorMessage,
                alphaThreshold);
        }

        /// <summary>
        /// Deterministically indexes up to 255 distinct solid RGB colors from a <c>(SizeX * SizeY) x SizeZ</c>
        /// pixel buffer into <paramref name="destinationModel"/> without mutating the target on validation errors.
        /// </summary>
        public static bool TryImportFromPixels(
            ReadOnlySpan<Color32> pixels,
            int stripWidth,
            int stripHeight,
            Vector3Int modelSize,
            VoxelModelAsset destinationModel,
            out string errorMessage,
            byte alphaThreshold = DefaultAlphaThreshold)
        {
            if (destinationModel == null)
            {
                errorMessage = "Destination VoxelModelAsset is null.";
                return false;
            }
            if (modelSize.x < VoxelModelAsset.MinDimension || modelSize.x > VoxelModelAsset.MaxDimension
                || modelSize.y < VoxelModelAsset.MinDimension || modelSize.y > VoxelModelAsset.MaxDimension
                || modelSize.z < VoxelModelAsset.MinDimension || modelSize.z > VoxelModelAsset.MaxDimension)
            {
                errorMessage = $"Model size {modelSize.x}x{modelSize.y}x{modelSize.z} lies outside {VoxelModelAsset.MinDimension}..{VoxelModelAsset.MaxDimension}.";
                return false;
            }

            int expectedWidth = modelSize.x * modelSize.y;
            int expectedHeight = modelSize.z;
            if (stripWidth != expectedWidth || stripHeight != expectedHeight)
            {
                errorMessage = $"Expected slice strip dimensions {expectedWidth}x{expectedHeight} for model {modelSize.x}x{modelSize.y}x{modelSize.z}, got {stripWidth}x{stripHeight}.";
                return false;
            }
            if (pixels.Length < expectedWidth * expectedHeight)
            {
                errorMessage = $"Slice strip pixel buffer length {pixels.Length} is smaller than {expectedWidth * expectedHeight}.";
                return false;
            }

            byte threshold = alphaThreshold < 1 ? (byte)1 : alphaThreshold;
            int volume = modelSize.x * modelSize.y * modelSize.z;
            var stagedVoxels = new byte[volume];
            var paletteEntries = new List<Color32>(16) { default };
            var paletteLookup = new Dictionary<uint, byte>();
            var overflowColors = new HashSet<uint>();

            for (int y = 0; y < modelSize.y; y++)
            {
                int sliceOffsetX = y * modelSize.x;
                for (int z = 0; z < modelSize.z; z++)
                {
                    int stripRowOffset = z * expectedWidth + sliceOffsetX;
                    for (int x = 0; x < modelSize.x; x++)
                    {
                        Color32 pixel = pixels[stripRowOffset + x];
                        int voxelOffset = VoxelModelAsset.IndexOf(x, y, z, modelSize.x, modelSize.z);
                        if (pixel.a < threshold)
                        {
                            stagedVoxels[voxelOffset] = 0;
                            continue;
                        }

                        uint packedRgb = PackRgb(pixel);
                        if (!paletteLookup.TryGetValue(packedRgb, out byte colorIndex))
                        {
                            if (paletteEntries.Count >= VoxelModelAsset.MaxPaletteLength)
                            {
                                overflowColors.Add(packedRgb);
                                continue;
                            }
                            colorIndex = (byte)paletteEntries.Count;
                            paletteEntries.Add(new Color32(pixel.r, pixel.g, pixel.b, 255));
                            paletteLookup.Add(packedRgb, colorIndex);
                        }
                        stagedVoxels[voxelOffset] = colorIndex;
                    }
                }
            }

            if (overflowColors.Count > 0)
            {
                int totalDistinctSolidColors = paletteLookup.Count + overflowColors.Count;
                errorMessage = $"Slice strip contains {totalDistinctSolidColors} distinct solid colors, exceeding the {VoxelModelAsset.MaxSolidColorCount}-color VoxelModelAsset palette limit.";
                return false;
            }

            if (paletteEntries.Count < 2)
            {
                paletteEntries.Add(new Color32(255, 255, 255, 255));
            }

            destinationModel.Resize(modelSize.x, modelSize.y, modelSize.z, false);
            destinationModel.Palette = paletteEntries.ToArray();
            Array.Copy(stagedVoxels, 0, destinationModel.Voxels, 0, volume);
            if (EditorUtility.IsPersistent(destinationModel))
            {
                EditorUtility.SetDirty(destinationModel);
            }
            errorMessage = null;
            return true;
        }

        private static uint PackRgb(Color32 color)
        {
            return (uint)(color.r | (color.g << 8) | (color.b << 16));
        }
    }
}
