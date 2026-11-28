using System;
using System.Collections.Generic;
using System.IO;
using reromanlee.BlockyMesher.Common.Compression;
using reromanlee.BlockyMesher.Common.Coordinates;
using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>
    /// Tracks per-section diffs from generated terrain as either sparse edit dictionaries or
    /// bit-packed section snapshots, serialized in CRC-32 framed binary format v2 with atomic rollback.
    /// </summary>
    internal sealed class EditJournal
    {
        public const uint Magic = 0x44454D42u;
        public const int FormatVersion = 2;
        public const int HeaderLengthBytes = 16;

        private const int CompactThresholdEdits = 128;
        private const int MaxSectionCount = 1_000_000;
        private const int MinSectionEncodedBytes = 3 * sizeof(int) + sizeof(byte) + sizeof(int);

        private sealed class SectionEdits
        {
            public Dictionary<ushort, ushort> Blocks = new Dictionary<ushort, ushort>();
            public int[] Palette;
            public byte[] Packed;
            public int BitsPerBlock;
            public bool ShouldCopyWhenUnloading;

            public bool HasCopy => Packed != null;

            public int Bytes => HasCopy
                ? Packed.Length + Palette.Length * sizeof(ushort)
                : Blocks.Count * (2 * sizeof(ushort));
        }

        private Dictionary<int3, SectionEdits> _sections = new Dictionary<int3, SectionEdits>();
        private readonly Dictionary<ushort, int> _packLookup = new Dictionary<ushort, int>();
        private readonly List<int> _paletteScratch = new List<int>();
        private readonly ushort[] _blockScratch = new ushort[SectionGrid.Volume];
        private byte[] _serializeBuffer = Array.Empty<byte>();

        public int SectionCount => _sections.Count;

        public long Bytes
        {
            get
            {
                long totalBytes = 0;
                foreach (SectionEdits edits in _sections.Values)
                {
                    totalBytes += edits.Bytes;
                }
                return totalBytes;
            }
        }

        public void RecordBlock(int3 blockPosition, ushort blockId)
        {
            SectionEdits edits = GetOrAddSection(blockPosition >> 4);
            if (edits.HasCopy || edits.ShouldCopyWhenUnloading)
            {
                edits.ShouldCopyWhenUnloading = true;
            }
            else
            {
                edits.Blocks[(ushort)SectionGrid.Index(blockPosition & 15)] = blockId;
            }
        }

        /// <summary>Marks a section touched by an area operation so it snapshots on unload or save.</summary>
        public void RecordSection(int3 sectionPosition)
        {
            GetOrAddSection(sectionPosition).ShouldCopyWhenUnloading = true;
        }

        /// <summary>Snapshots sections marked for full copy or exceeding the sparse threshold before column unload.</summary>
        public void Unloading(BlockStorage storage, BlockColumn column)
        {
            for (int sectionY = 0; sectionY < column.Sections.Length; sectionY++)
            {
                if (_sections.TryGetValue(new int3(column.Position.x, sectionY, column.Position.y), out SectionEdits edits)
                    && (edits.ShouldCopyWhenUnloading || (edits.Blocks != null && edits.Blocks.Count > CompactThresholdEdits)))
                {
                    Compact(storage, column, sectionY, edits);
                }
            }
        }

        /// <summary>Replays recorded edits onto a freshly generated column and returns whether any applied.</summary>
        public bool Apply(BlockStorage storage, BlockColumn column)
        {
            bool hasChanged = false;
            for (int sectionY = 0; sectionY < column.Sections.Length; sectionY++)
            {
                if (!_sections.TryGetValue(new int3(column.Position.x, sectionY, column.Position.y), out SectionEdits edits))
                {
                    continue;
                }
                if (edits.HasCopy)
                {
                    if (BlockPaletteCodec.TryUnpack(edits.Packed, edits.BitsPerBlock, edits.Palette, _blockScratch))
                    {
                        storage.ReplaceSection(column, sectionY, _blockScratch);
                        hasChanged = true;
                    }
                }
                else
                {
                    foreach (KeyValuePair<ushort, ushort> edit in edits.Blocks)
                    {
                        storage.SetInSection(column, sectionY, edit.Key, edit.Value);
                    }
                    hasChanged = true;
                }
            }
            if (hasChanged)
            {
                storage.RecomputeSkyStart(column);
            }
            return hasChanged;
        }

        public void Clear()
        {
            _sections.Clear();
        }

        /// <summary>Serializes all edits (including loaded pending sections) into a newly allocated v2 frame.</summary>
        public byte[] Save(BlockStorage storage)
        {
            FlushPendingCopies(storage);
            int payloadLengthBytes = ComputePayloadLengthBytes();
            byte[] buffer = new byte[HeaderLengthBytes + payloadLengthBytes];
            WriteFrame(buffer, payloadLengthBytes);
            return buffer;
        }

        /// <summary>Serializes all edits directly into output using a reusable frame buffer without double copying.</summary>
        public void SaveTo(BlockStorage storage, Stream output)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }
            FlushPendingCopies(storage);
            int payloadLengthBytes = ComputePayloadLengthBytes();
            int totalLengthBytes = HeaderLengthBytes + payloadLengthBytes;
            if (_serializeBuffer.Length < totalLengthBytes)
            {
                _serializeBuffer = new byte[totalLengthBytes];
            }
            WriteFrame(_serializeBuffer, payloadLengthBytes);
            output.Write(_serializeBuffer, 0, totalLengthBytes);
        }

        /// <summary>Replaces all recorded edits atomically from a v2 byte array; throws InvalidDataException on corruption.</summary>
        public void Load(byte[] data)
        {
            if (data == null)
            {
                throw new InvalidDataException("Edit journal buffer is null.");
            }
            Load(data.AsSpan());
        }

        /// <summary>
        /// Validates and parses a v2 frame into a staging table before swapping state, guaranteeing
        /// existing edits remain intact if any header, CRC-32, bounds, or codec check fails.
        /// </summary>
        public void Load(ReadOnlySpan<byte> data)
        {
            if (data.Length < HeaderLengthBytes)
            {
                throw new InvalidDataException($"Edit journal header is truncated ({data.Length} bytes, minimum {HeaderLengthBytes}).");
            }

            uint magic = ReadUInt32(data, 0);
            if (magic != Magic)
            {
                throw new InvalidDataException($"Invalid edit journal magic 0x{magic:X8}; expected 0x{Magic:X8}.");
            }

            int formatVersion = ReadInt32(data, 4);
            if (formatVersion != FormatVersion)
            {
                throw new InvalidDataException($"Unsupported edit journal format version {formatVersion}; expected {FormatVersion}.");
            }

            int payloadLengthBytes = ReadInt32(data, 8);
            int actualPayloadLengthBytes = data.Length - HeaderLengthBytes;
            if (payloadLengthBytes < 0 || payloadLengthBytes != actualPayloadLengthBytes)
            {
                throw new InvalidDataException($"Edit journal payload length mismatch (header {payloadLengthBytes}, actual {actualPayloadLengthBytes}).");
            }

            uint expectedCrc32 = ReadUInt32(data, 12);
            ReadOnlySpan<byte> payload = data.Slice(HeaderLengthBytes, payloadLengthBytes);
            uint actualCrc32 = Crc32Checksum.Compute(payload);
            if (actualCrc32 != expectedCrc32)
            {
                throw new InvalidDataException($"Edit journal CRC-32 mismatch (expected 0x{expectedCrc32:X8}, actual 0x{actualCrc32:X8}).");
            }

            int cursor = 0;
            if (!TryReadInt32(payload, ref cursor, out int sectionCount) || sectionCount < 0 || sectionCount > MaxSectionCount)
            {
                throw new InvalidDataException($"Invalid edit journal section count {sectionCount}.");
            }
            if ((long)sectionCount * MinSectionEncodedBytes > payload.Length - cursor)
            {
                throw new InvalidDataException($"Edit journal section count {sectionCount} exceeds payload capacity.");
            }

            var staging = new Dictionary<int3, SectionEdits>(sectionCount);
            for (int sectionIndex = 0; sectionIndex < sectionCount; sectionIndex++)
            {
                if (!TryReadInt32(payload, ref cursor, out int sectionX)
                    || !TryReadInt32(payload, ref cursor, out int sectionY)
                    || !TryReadInt32(payload, ref cursor, out int sectionZ)
                    || !TryReadByte(payload, ref cursor, out byte hasCopyFlag))
                {
                    throw new InvalidDataException("Edit journal section header is truncated.");
                }
                if (hasCopyFlag != 0 && hasCopyFlag != 1)
                {
                    throw new InvalidDataException($"Invalid edit journal section flag {hasCopyFlag}.");
                }

                var key = new int3(sectionX, sectionY, sectionZ);
                var edits = new SectionEdits();
                if (hasCopyFlag == 1)
                {
                    if (!TryReadInt32(payload, ref cursor, out int bitsPerBlock)
                        || !TryReadInt32(payload, ref cursor, out int paletteLength))
                    {
                        throw new InvalidDataException("Edit journal compressed section header is truncated.");
                    }
                    if (bitsPerBlock < 0 || bitsPerBlock > BlockPaletteCodec.MaxBitsPerBlock)
                    {
                        throw new InvalidDataException($"Invalid edit journal bits per block {bitsPerBlock}.");
                    }
                    if (paletteLength < 1 || paletteLength > SectionGrid.Volume)
                    {
                        throw new InvalidDataException($"Invalid edit journal palette length {paletteLength}.");
                    }
                    if ((long)paletteLength * sizeof(ushort) > payload.Length - cursor)
                    {
                        throw new InvalidDataException("Edit journal palette exceeds payload length.");
                    }

                    int[] palette = new int[paletteLength];
                    for (int paletteIndex = 0; paletteIndex < paletteLength; paletteIndex++)
                    {
                        if (!TryReadUInt16(payload, ref cursor, out ushort blockId))
                        {
                            throw new InvalidDataException("Edit journal palette entry is truncated.");
                        }
                        palette[paletteIndex] = blockId;
                    }

                    if (!TryReadInt32(payload, ref cursor, out int packedLength))
                    {
                        throw new InvalidDataException("Edit journal packed length is truncated.");
                    }
                    if (packedLength < 0
                        || packedLength > payload.Length - cursor
                        || packedLength > SectionGrid.Volume * sizeof(ushort)
                        || !BlockPaletteCodec.IsValidLayout(packedLength, bitsPerBlock, paletteLength, SectionGrid.Volume))
                    {
                        throw new InvalidDataException($"Invalid edit journal packed length {packedLength} for {bitsPerBlock} bits per block.");
                    }

                    ReadOnlySpan<byte> packedSlice = payload.Slice(cursor, packedLength);
                    cursor += packedLength;
                    if (!BlockPaletteCodec.TryUnpack(packedSlice, bitsPerBlock, palette, _blockScratch))
                    {
                        throw new InvalidDataException("Edit journal packed section contains out-of-range palette indices.");
                    }

                    edits.Blocks = null;
                    edits.BitsPerBlock = bitsPerBlock;
                    edits.Palette = palette;
                    edits.Packed = packedLength == 0 ? Array.Empty<byte>() : packedSlice.ToArray();
                }
                else
                {
                    if (!TryReadInt32(payload, ref cursor, out int editCount) || editCount < 0 || editCount > SectionGrid.Volume)
                    {
                        throw new InvalidDataException($"Invalid edit journal sparse edit count {editCount}.");
                    }
                    if ((long)editCount * (2 * sizeof(ushort)) > payload.Length - cursor)
                    {
                        throw new InvalidDataException("Edit journal sparse edit entries exceed payload length.");
                    }

                    var blocks = new Dictionary<ushort, ushort>(editCount);
                    for (int editIndex = 0; editIndex < editCount; editIndex++)
                    {
                        if (!TryReadUInt16(payload, ref cursor, out ushort blockIndex)
                            || !TryReadUInt16(payload, ref cursor, out ushort blockId))
                        {
                            throw new InvalidDataException("Edit journal sparse edit entry is truncated.");
                        }
                        if (blockIndex >= SectionGrid.Volume)
                        {
                            throw new InvalidDataException($"Edit journal block index {blockIndex} is outside section bounds.");
                        }
                        blocks[blockIndex] = blockId;
                    }
                    edits.Blocks = blocks;
                }

                staging[key] = edits;
            }

            if (cursor != payload.Length)
            {
                throw new InvalidDataException($"Edit journal payload contains {payload.Length - cursor} unexpected trailing bytes.");
            }

            _sections = staging;
        }

        /// <summary>Test hook reporting whether a section is currently stored as a compressed snapshot.</summary>
        internal bool IsKeptAsCopy(int3 sectionPosition)
        {
            return _sections.TryGetValue(sectionPosition, out SectionEdits edits) && edits.HasCopy;
        }

        private SectionEdits GetOrAddSection(int3 sectionPosition)
        {
            if (!_sections.TryGetValue(sectionPosition, out SectionEdits edits))
            {
                edits = new SectionEdits();
                _sections.Add(sectionPosition, edits);
            }
            return edits;
        }

        private void FlushPendingCopies(BlockStorage storage)
        {
            if (storage == null)
            {
                return;
            }
            foreach (KeyValuePair<int3, SectionEdits> entry in _sections)
            {
                SectionEdits edits = entry.Value;
                if ((edits.ShouldCopyWhenUnloading || (edits.Blocks != null && edits.Blocks.Count > CompactThresholdEdits))
                    && entry.Key.y >= 0
                    && entry.Key.y < storage.SectionsPerColumn
                    && storage.TryGetColumn(entry.Key.xz, out BlockColumn column))
                {
                    Compact(storage, column, entry.Key.y, edits);
                }
            }
        }

        private void Compact(BlockStorage storage, BlockColumn column, int sectionIndex, SectionEdits edits)
        {
            storage.CopySection(column, sectionIndex, _blockScratch);
            byte[] packed = BlockPaletteCodec.Pack(_blockScratch, _paletteScratch, _packLookup, out int bitsPerBlock);
            int copyBytes = packed.Length + _paletteScratch.Count * sizeof(ushort);
            if (!edits.ShouldCopyWhenUnloading && edits.Blocks != null && edits.Blocks.Count * (2 * sizeof(ushort)) <= copyBytes)
            {
                return;
            }
            edits.Palette = _paletteScratch.Count > 0 ? _paletteScratch.ToArray() : new int[] { 0 };
            edits.Packed = packed;
            edits.BitsPerBlock = bitsPerBlock;
            edits.Blocks = null;
            edits.ShouldCopyWhenUnloading = false;
        }

        private int ComputePayloadLengthBytes()
        {
            long payloadLength = sizeof(int);
            foreach (SectionEdits edits in _sections.Values)
            {
                payloadLength += 3 * sizeof(int) + sizeof(byte);
                if (edits.HasCopy)
                {
                    payloadLength += 3 * sizeof(int) + (long)edits.Palette.Length * sizeof(ushort) + edits.Packed.Length;
                }
                else
                {
                    payloadLength += sizeof(int) + (long)edits.Blocks.Count * (2 * sizeof(ushort));
                }
            }
            if (payloadLength > int.MaxValue - HeaderLengthBytes)
            {
                throw new InvalidOperationException("Edit journal exceeds maximum serializable byte length.");
            }
            return (int)payloadLength;
        }

        private void WriteFrame(byte[] destination, int payloadLengthBytes)
        {
            int cursor = HeaderLengthBytes;
            WriteInt32(destination, ref cursor, _sections.Count);
            foreach (KeyValuePair<int3, SectionEdits> entry in _sections)
            {
                WriteInt32(destination, ref cursor, entry.Key.x);
                WriteInt32(destination, ref cursor, entry.Key.y);
                WriteInt32(destination, ref cursor, entry.Key.z);
                SectionEdits edits = entry.Value;
                if (edits.HasCopy)
                {
                    destination[cursor++] = 1;
                    WriteInt32(destination, ref cursor, edits.BitsPerBlock);
                    WriteInt32(destination, ref cursor, edits.Palette.Length);
                    for (int paletteIndex = 0; paletteIndex < edits.Palette.Length; paletteIndex++)
                    {
                        WriteUInt16(destination, ref cursor, (ushort)edits.Palette[paletteIndex]);
                    }
                    WriteInt32(destination, ref cursor, edits.Packed.Length);
                    if (edits.Packed.Length > 0)
                    {
                        Buffer.BlockCopy(edits.Packed, 0, destination, cursor, edits.Packed.Length);
                        cursor += edits.Packed.Length;
                    }
                }
                else
                {
                    destination[cursor++] = 0;
                    WriteInt32(destination, ref cursor, edits.Blocks.Count);
                    foreach (KeyValuePair<ushort, ushort> edit in edits.Blocks)
                    {
                        WriteUInt16(destination, ref cursor, edit.Key);
                        WriteUInt16(destination, ref cursor, edit.Value);
                    }
                }
            }

            uint payloadCrc32 = Crc32Checksum.Compute(new ReadOnlySpan<byte>(destination, HeaderLengthBytes, payloadLengthBytes));
            int headerCursor = 0;
            WriteUInt32(destination, ref headerCursor, Magic);
            WriteInt32(destination, ref headerCursor, FormatVersion);
            WriteInt32(destination, ref headerCursor, payloadLengthBytes);
            WriteUInt32(destination, ref headerCursor, payloadCrc32);
        }

        private static bool TryReadByte(ReadOnlySpan<byte> source, ref int cursor, out byte value)
        {
            if (cursor + 1 > source.Length)
            {
                value = 0;
                return false;
            }
            value = source[cursor++];
            return true;
        }

        private static bool TryReadUInt16(ReadOnlySpan<byte> source, ref int cursor, out ushort value)
        {
            if (cursor + 2 > source.Length)
            {
                value = 0;
                return false;
            }
            value = (ushort)(source[cursor] | (source[cursor + 1] << 8));
            cursor += 2;
            return true;
        }

        private static bool TryReadInt32(ReadOnlySpan<byte> source, ref int cursor, out int value)
        {
            if (cursor + 4 > source.Length)
            {
                value = 0;
                return false;
            }
            value = ReadInt32(source, cursor);
            cursor += 4;
            return true;
        }

        private static int ReadInt32(ReadOnlySpan<byte> source, int offset)
        {
            return (int)ReadUInt32(source, offset);
        }

        private static uint ReadUInt32(ReadOnlySpan<byte> source, int offset)
        {
            return (uint)source[offset]
                | ((uint)source[offset + 1] << 8)
                | ((uint)source[offset + 2] << 16)
                | ((uint)source[offset + 3] << 24);
        }

        private static void WriteUInt16(byte[] destination, ref int cursor, ushort value)
        {
            destination[cursor++] = (byte)value;
            destination[cursor++] = (byte)(value >> 8);
        }

        private static void WriteInt32(byte[] destination, ref int cursor, int value)
        {
            WriteUInt32(destination, ref cursor, (uint)value);
        }

        private static void WriteUInt32(byte[] destination, ref int cursor, uint value)
        {
            destination[cursor++] = (byte)value;
            destination[cursor++] = (byte)(value >> 8);
            destination[cursor++] = (byte)(value >> 16);
            destination[cursor++] = (byte)(value >> 24);
        }
    }
}
