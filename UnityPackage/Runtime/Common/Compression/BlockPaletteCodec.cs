using System;
using System.Collections.Generic;

namespace reromanlee.BlockyMesher.Common.Compression
{
    /// <summary>
    /// Bit-packed palette codec for block arrays: maps distinct block IDs to compact indices
    /// using minimal bit width (0 bits for uniform spans, 1..16 bits otherwise).
    /// </summary>
    internal static class BlockPaletteCodec
    {
        public const int MaxBitsPerBlock = 16;

        public static byte[] Pack(ReadOnlySpan<ushort> blocks, List<int> palette, Dictionary<ushort, int> scratchLookup, out int bitsPerBlock)
        {
            palette.Clear();
            scratchLookup.Clear();
            for (int blockIndex = 0; blockIndex < blocks.Length; blockIndex++)
            {
                ushort blockId = blocks[blockIndex];
                if (scratchLookup.TryAdd(blockId, palette.Count))
                {
                    palette.Add(blockId);
                }
            }

            bitsPerBlock = BitsPerBlockFor(palette.Count);
            byte[] packed = new byte[RequiredByteLength(blocks.Length, bitsPerBlock)];
            if (bitsPerBlock == 0)
            {
                return packed;
            }

            for (int blockIndex = 0; blockIndex < blocks.Length; blockIndex++)
            {
                WriteBits(packed, blockIndex * bitsPerBlock, bitsPerBlock, scratchLookup[blocks[blockIndex]]);
            }
            return packed;
        }

        public static bool TryUnpack(ReadOnlySpan<byte> packed, int bitsPerBlock, ReadOnlySpan<int> palette, Span<ushort> destination)
        {
            if (!IsValidLayout(packed.Length, bitsPerBlock, palette.Length, destination.Length))
            {
                return false;
            }
            if (bitsPerBlock == 0)
            {
                destination.Fill((ushort)palette[0]);
                return true;
            }

            for (int blockIndex = 0; blockIndex < destination.Length; blockIndex++)
            {
                int paletteIndex = ReadBits(packed, blockIndex * bitsPerBlock, bitsPerBlock);
                if ((uint)paletteIndex >= (uint)palette.Length)
                {
                    return false;
                }
                destination[blockIndex] = (ushort)palette[paletteIndex];
            }
            return true;
        }

        public static ushort Read(ReadOnlySpan<byte> packed, int bitsPerBlock, ReadOnlySpan<int> palette, int blockIndex)
        {
            if (palette.Length == 0)
            {
                return 0;
            }
            if (bitsPerBlock == 0)
            {
                return (ushort)palette[0];
            }
            int paletteIndex = ReadBits(packed, blockIndex * bitsPerBlock, bitsPerBlock);
            if ((uint)paletteIndex >= (uint)palette.Length)
            {
                return 0;
            }
            return (ushort)palette[paletteIndex];
        }

        public static bool IsValidLayout(int packedByteLength, int bitsPerBlock, int paletteLength, int blockCount)
        {
            if (blockCount < 0 || paletteLength <= 0 || bitsPerBlock < 0 || bitsPerBlock > MaxBitsPerBlock)
            {
                return false;
            }
            if (bitsPerBlock == 0)
            {
                return packedByteLength >= 0;
            }
            return packedByteLength >= RequiredByteLength(blockCount, bitsPerBlock);
        }

        public static int RequiredByteLength(int blockCount, int bitsPerBlock)
        {
            if (blockCount <= 0 || bitsPerBlock <= 0)
            {
                return 0;
            }
            return (int)(((long)blockCount * bitsPerBlock + 7L) >> 3);
        }

        public static int BitsPerBlockFor(int paletteSize)
        {
            int bits = 0;
            while ((1 << bits) < paletteSize)
            {
                bits++;
            }
            return bits;
        }

        private static int ReadBits(ReadOnlySpan<byte> packed, int startBit, int bitCount)
        {
            int value = 0;
            int bitCursor = startBit;
            for (int offset = 0; offset < bitCount; offset++, bitCursor++)
            {
                value |= ((packed[bitCursor >> 3] >> (bitCursor & 7)) & 1) << offset;
            }
            return value;
        }

        private static void WriteBits(byte[] packed, int startBit, int bitCount, int value)
        {
            int bitCursor = startBit;
            for (int offset = 0; offset < bitCount; offset++, bitCursor++)
            {
                if (((value >> offset) & 1) != 0)
                {
                    packed[bitCursor >> 3] |= (byte)(1 << (bitCursor & 7));
                }
            }
        }
    }
}
