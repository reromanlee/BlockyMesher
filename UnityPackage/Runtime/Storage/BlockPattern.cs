using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Compression;
using UnityEngine;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>
    /// Bit-packed 3D block asset (structures, vehicles, stamps) laid out with X fastest, then Z, then Y.
    /// Serialized fields preserve v1 asset compatibility.
    /// </summary>
    [CreateAssetMenu(fileName = "BlockPattern", menuName = "BlockyMesher/Block Pattern")]
    public sealed class BlockPattern : ScriptableObject
    {
        [SerializeField] private Vector3Int size;
        [SerializeField] private int[] palette = { 0 };
        [SerializeField] private int bitsPerBlock;
        [SerializeField] private byte[] packed = Array.Empty<byte>();

        public Vector3Int Size => size;

        public int Volume => size.x > 0 && size.y > 0 && size.z > 0 ? size.x * size.y * size.z : 0;

        /// <summary>Serialized compressed byte size of the bit-packed payload and palette.</summary>
        public int CompressedBytes => (packed != null ? packed.Length : 0) + (palette != null ? palette.Length : 0) * sizeof(int);

        /// <summary>Creates a compressed pattern from flat block IDs ordered X fastest, then Z, then Y.</summary>
        public static BlockPattern Create(Vector3Int size, ReadOnlySpan<ushort> blocks)
        {
            long expectedVolume = (long)size.x * size.y * size.z;
            if (size.x < 0 || size.y < 0 || size.z < 0 || blocks.Length != expectedVolume)
            {
                throw new ArgumentException($"Pattern of size {size} requires {expectedVolume} blocks, got {blocks.Length}.", nameof(blocks));
            }
            var pattern = CreateInstance<BlockPattern>();
            var paletteList = new List<int>();
            var paletteLookup = new Dictionary<ushort, int>();
            pattern.size = size;
            pattern.packed = BlockPaletteCodec.Pack(blocks, paletteList, paletteLookup, out pattern.bitsPerBlock);
            pattern.palette = paletteList.Count > 0 ? paletteList.ToArray() : new int[] { 0 };
            return pattern;
        }

        public ushort GetBlock(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size.x || y >= size.y || z >= size.z)
            {
                return 0;
            }
            if (palette == null || palette.Length == 0)
            {
                return 0;
            }
            ReadOnlySpan<byte> packedSpan = packed ?? Array.Empty<byte>();
            if (!BlockPaletteCodec.IsValidLayout(packedSpan.Length, bitsPerBlock, palette.Length, Volume))
            {
                return 0;
            }
            return BlockPaletteCodec.Read(packedSpan, bitsPerBlock, palette, x + (z + y * size.z) * size.x);
        }

        /// <summary>Unpacks every block into destination with zero heap allocation.</summary>
        public void CopyTo(Span<ushort> destination)
        {
            int volume = Volume;
            if (destination.Length != volume)
            {
                throw new ArgumentException($"Destination length {destination.Length} must match pattern volume {volume}.", nameof(destination));
            }
            if (volume == 0)
            {
                return;
            }
            ReadOnlySpan<byte> packedSpan = packed ?? Array.Empty<byte>();
            ReadOnlySpan<int> paletteSpan = palette ?? Array.Empty<int>();
            if (!BlockPaletteCodec.TryUnpack(packedSpan, bitsPerBlock, paletteSpan, destination))
            {
                destination.Clear();
            }
        }

        /// <summary>Allocates and returns every block in the same X-Z-Y order accepted by Create.</summary>
        public ushort[] GetBlocks()
        {
            int volume = Volume;
            if (volume == 0)
            {
                return Array.Empty<ushort>();
            }
            ushort[] blocks = new ushort[volume];
            CopyTo(blocks);
            return blocks;
        }
    }
}
