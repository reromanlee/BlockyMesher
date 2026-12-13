using System;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>
    /// Palette-indexed 3D sub-voxel model asset (stations, multi-block furniture, doors, and socketed character gear)
    /// stored with X fastest, then Z, then Y. Palette index 0 is reserved for air; 1..255 store solid Color32 entries.
    /// </summary>
    [CreateAssetMenu(fileName = "VoxelModel", menuName = "BlockyMesher/Voxel Model")]
    public sealed class VoxelModelAsset : ScriptableObject
    {
        public const int MinDimension = 1;
        public const int MaxDimension = 64;
        public const int DefaultDimension = 8;
        public const int MinPixelsPerUnit = 1;
        public const int MaxPixelsPerUnit = 64;
        public const int DefaultPixelsPerUnit = 8;
        public const int MaxSolidColorCount = 255;
        public const int MaxPaletteLength = 256;

        [Tooltip("Sub-voxel width along X (1..64; 8 = 1 block wide, 16 = 2 blocks wide at 8 PPU).")]
        [SerializeField, Range(MinDimension, MaxDimension)] private int sizeX = DefaultDimension;

        [Tooltip("Sub-voxel height along Y (1..64; 8 = 1 block tall, 16 = 2 blocks tall at 8 PPU).")]
        [SerializeField, Range(MinDimension, MaxDimension)] private int sizeY = DefaultDimension;

        [Tooltip("Sub-voxel depth along Z (1..64; 8 = 1 block deep at 8 PPU).")]
        [SerializeField, Range(MinDimension, MaxDimension)] private int sizeZ = DefaultDimension;

        [Tooltip("Sub-voxel density per scene unit (1..64; default 8 matches 8x8x8 pixels per 1x1x1 block).")]
        [SerializeField, Range(MinPixelsPerUnit, MaxPixelsPerUnit)] private int pixelsPerUnit = DefaultPixelsPerUnit;

        [Tooltip("Normalized origin inside model bounds; (0.5, 0, 0.5) centers X/Z with bottom resting at Y = 0.")]
        [SerializeField] private Vector3 pivot = new Vector3(0.5f, 0f, 0.5f);

        [Tooltip("Indexed Color32 palette (up to 256 entries; index 0 is reserved for air, 1..255 are solid colors).")]
        [SerializeField] private Color32[] palette = CreateDefaultPalette();

        [SerializeField, HideInInspector] private byte[] voxels = new byte[DefaultDimension * DefaultDimension * DefaultDimension];
        [SerializeField, HideInInspector] private int allocatedSizeX = DefaultDimension;
        [SerializeField, HideInInspector] private int allocatedSizeY = DefaultDimension;
        [SerializeField, HideInInspector] private int allocatedSizeZ = DefaultDimension;

        public int SizeX => Mathf.Clamp(sizeX, MinDimension, MaxDimension);
        public int SizeY => Mathf.Clamp(sizeY, MinDimension, MaxDimension);
        public int SizeZ => Mathf.Clamp(sizeZ, MinDimension, MaxDimension);
        public Vector3Int Size => new Vector3Int(SizeX, SizeY, SizeZ);
        public int Volume => SizeX * SizeY * SizeZ;

        public int PixelsPerUnit
        {
            get => Mathf.Clamp(pixelsPerUnit, MinPixelsPerUnit, MaxPixelsPerUnit);
            set => pixelsPerUnit = Mathf.Clamp(value, MinPixelsPerUnit, MaxPixelsPerUnit);
        }

        public Vector3 Pivot
        {
            get => pivot;
            set => pivot = value;
        }

        public Vector3 LocalSize
        {
            get
            {
                float invPixelsPerUnit = 1f / PixelsPerUnit;
                return new Vector3(SizeX * invPixelsPerUnit, SizeY * invPixelsPerUnit, SizeZ * invPixelsPerUnit);
            }
        }

        public Color32[] Palette
        {
            get
            {
                EnsurePalette();
                return palette;
            }
            set
            {
                palette = value;
                EnsurePalette();
            }
        }

        public byte[] Voxels
        {
            get
            {
                EnsureVoxelArray();
                return voxels;
            }
        }

        /// <summary>Creates a clamped in-memory <see cref="VoxelModelAsset"/> with default palette and zeroed voxels.</summary>
        public static VoxelModelAsset Create(
            int width = DefaultDimension,
            int height = DefaultDimension,
            int depth = DefaultDimension,
            int modelPixelsPerUnit = DefaultPixelsPerUnit,
            Vector3? modelPivot = null)
        {
            var asset = CreateInstance<VoxelModelAsset>();
            asset.pixelsPerUnit = Mathf.Clamp(modelPixelsPerUnit, MinPixelsPerUnit, MaxPixelsPerUnit);
            if (modelPivot.HasValue)
            {
                asset.pivot = modelPivot.Value;
            }
            asset.Resize(width, height, depth, false);
            asset.EnsurePalette();
            return asset;
        }

        public static int IndexOf(int x, int y, int z, int width, int depth)
        {
            return x + (z + y * depth) * width;
        }

        public bool IsInBounds(int x, int y, int z)
        {
            return (uint)x < (uint)SizeX && (uint)y < (uint)SizeY && (uint)z < (uint)SizeZ;
        }

        public byte GetVoxel(int x, int y, int z)
        {
            EnsureVoxelArray();
            if (!IsInBounds(x, y, z))
            {
                return 0;
            }
            return voxels[IndexOf(x, y, z, SizeX, SizeZ)];
        }

        public byte GetVoxel(Vector3Int position) => GetVoxel(position.x, position.y, position.z);

        public bool SetVoxel(int x, int y, int z, byte paletteIndex)
        {
            EnsureVoxelArray();
            if (!IsInBounds(x, y, z))
            {
                return false;
            }
            voxels[IndexOf(x, y, z, SizeX, SizeZ)] = paletteIndex;
            return true;
        }

        public bool SetVoxel(Vector3Int position, byte paletteIndex) => SetVoxel(position.x, position.y, position.z, paletteIndex);

        public Color32 ResolveColor(byte paletteIndex)
        {
            if (paletteIndex == 0)
            {
                return default;
            }
            EnsurePalette();
            if (paletteIndex < palette.Length)
            {
                Color32 entry = palette[paletteIndex];
                return new Color32(entry.r, entry.g, entry.b, 255);
            }
            return new Color32(255, 255, 255, 255);
        }

        public void ClearVoxels()
        {
            EnsureVoxelArray();
            Array.Clear(voxels, 0, voxels.Length);
        }

        public int CountSolidVoxels()
        {
            EnsureVoxelArray();
            int count = 0;
            for (int index = 0; index < voxels.Length; index++)
            {
                if (voxels[index] != 0)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Resizes the 3D voxel grid to clamped 1..64 bounds, optionally preserving overlapping coordinates.</summary>
        public void Resize(int newSizeX, int newSizeY, int newSizeZ, bool shouldPreserveVoxels = true)
        {
            int targetX = Mathf.Clamp(newSizeX, MinDimension, MaxDimension);
            int targetY = Mathf.Clamp(newSizeY, MinDimension, MaxDimension);
            int targetZ = Mathf.Clamp(newSizeZ, MinDimension, MaxDimension);
            int targetVolume = targetX * targetY * targetZ;

            if (shouldPreserveVoxels
                && voxels != null
                && targetX == allocatedSizeX
                && targetY == allocatedSizeY
                && targetZ == allocatedSizeZ
                && voxels.Length == targetVolume)
            {
                sizeX = targetX;
                sizeY = targetY;
                sizeZ = targetZ;
                return;
            }

            var resized = new byte[targetVolume];
            if (shouldPreserveVoxels && voxels != null && voxels.Length > 0)
            {
                int oldX = allocatedSizeX > 0 ? allocatedSizeX : targetX;
                int oldY = allocatedSizeY > 0 ? allocatedSizeY : targetY;
                int oldZ = allocatedSizeZ > 0 ? allocatedSizeZ : targetZ;
                if (oldX * oldY * oldZ == voxels.Length)
                {
                    int copyX = Mathf.Min(oldX, targetX);
                    int copyY = Mathf.Min(oldY, targetY);
                    int copyZ = Mathf.Min(oldZ, targetZ);
                    for (int y = 0; y < copyY; y++)
                    {
                        for (int z = 0; z < copyZ; z++)
                        {
                            Array.Copy(
                                voxels,
                                IndexOf(0, y, z, oldX, oldZ),
                                resized,
                                IndexOf(0, y, z, targetX, targetZ),
                                copyX);
                        }
                    }
                }
                else
                {
                    Array.Copy(voxels, 0, resized, 0, Mathf.Min(voxels.Length, targetVolume));
                }
            }

            sizeX = targetX;
            sizeY = targetY;
            sizeZ = targetZ;
            allocatedSizeX = targetX;
            allocatedSizeY = targetY;
            allocatedSizeZ = targetZ;
            voxels = resized;
        }

        private void OnValidate()
        {
            sizeX = Mathf.Clamp(sizeX, MinDimension, MaxDimension);
            sizeY = Mathf.Clamp(sizeY, MinDimension, MaxDimension);
            sizeZ = Mathf.Clamp(sizeZ, MinDimension, MaxDimension);
            pixelsPerUnit = Mathf.Clamp(pixelsPerUnit, MinPixelsPerUnit, MaxPixelsPerUnit);
            EnsurePalette();
            EnsureVoxelArray();
        }

        private void EnsurePalette()
        {
            if (palette == null || palette.Length < 2)
            {
                Color32[] defaults = CreateDefaultPalette();
                if (palette != null && palette.Length == 1 && palette[0].a > 0)
                {
                    defaults[1] = new Color32(palette[0].r, palette[0].g, palette[0].b, 255);
                }
                palette = defaults;
            }
            else if (palette.Length > MaxPaletteLength)
            {
                var trimmed = new Color32[MaxPaletteLength];
                Array.Copy(palette, 0, trimmed, 0, MaxPaletteLength);
                palette = trimmed;
            }
            palette[0] = default;
        }

        private void EnsureVoxelArray()
        {
            int targetX = Mathf.Clamp(sizeX, MinDimension, MaxDimension);
            int targetY = Mathf.Clamp(sizeY, MinDimension, MaxDimension);
            int targetZ = Mathf.Clamp(sizeZ, MinDimension, MaxDimension);
            int expectedVolume = targetX * targetY * targetZ;
            if (voxels == null
                || voxels.Length != expectedVolume
                || allocatedSizeX != targetX
                || allocatedSizeY != targetY
                || allocatedSizeZ != targetZ)
            {
                Resize(targetX, targetY, targetZ, true);
            }
        }

        private static Color32[] CreateDefaultPalette()
        {
            return new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(168, 119, 76, 255),
                new Color32(126, 84, 51, 255),
                new Color32(214, 173, 122, 255),
                new Color32(128, 134, 145, 255),
                new Color32(84, 90, 100, 255),
                new Color32(236, 240, 245, 255),
                new Color32(201, 74, 62, 255),
                new Color32(235, 168, 68, 255),
                new Color32(94, 166, 92, 255),
                new Color32(76, 146, 209, 255),
                new Color32(46, 50, 58, 255),
            };
        }
    }
}
