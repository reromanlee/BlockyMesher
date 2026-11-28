using System;

namespace reromanlee.BlockyMesher.Common.Compression
{
    /// <summary>Allocation-free IEEE 802.3 CRC-32 checksum for binary journal integrity validation.</summary>
    internal static class Crc32Checksum
    {
        private const uint Polynomial = 0xEDB88320u;

        public static uint Compute(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            for (int byteIndex = 0; byteIndex < data.Length; byteIndex++)
            {
                crc ^= data[byteIndex];
                for (int bitIndex = 0; bitIndex < 8; bitIndex++)
                {
                    uint mask = (uint)-(int)(crc & 1u);
                    crc = (crc >> 1) ^ (Polynomial & mask);
                }
            }
            return ~crc;
        }
    }
}
