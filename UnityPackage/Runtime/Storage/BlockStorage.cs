using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>
    /// Main-thread column and section block storage with uniform-section compression, bounded native
    /// buffer pooling, direct 64 KB neighborhood slice copying, and batched pattern placement/export.
    /// </summary>
    internal sealed class BlockStorage : IDisposable
    {
        public const int DefaultMaxPooledColumnCount = 64;
        public const int DefaultMaxPooledSectionArrayCount = 256;

        private const int MaxRetainedPatternScratchBlocks = SectionGrid.Volume * 4;

        public readonly int SectionsPerColumn;
        public readonly int HeightBlocks;

        private readonly NativeArray<BlockDescriptor> _blockDescriptors;
        private readonly int _maxPooledColumnCount;
        private readonly int _maxPooledSectionArrayCount;
        private readonly Dictionary<int2, BlockColumn> _columns = new Dictionary<int2, BlockColumn>();
        private readonly Stack<BlockColumn> _freeColumns = new Stack<BlockColumn>();
        private readonly Stack<NativeArray<ushort>> _freeArrays = new Stack<NativeArray<ushort>>();
        private readonly List<int2> _clearBuffer = new List<int2>();
        private ushort[] _patternScratch = Array.Empty<ushort>();
        private bool _isDisposed;

        public BlockStorage(
            int sectionsPerColumn,
            NativeArray<BlockDescriptor> blockDescriptors,
            int maxPooledColumnCount = DefaultMaxPooledColumnCount,
            int maxPooledSectionArrayCount = DefaultMaxPooledSectionArrayCount)
        {
            if (sectionsPerColumn <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sectionsPerColumn), sectionsPerColumn, "Sections per column must be positive.");
            }
            SectionsPerColumn = sectionsPerColumn;
            HeightBlocks = sectionsPerColumn * SectionGrid.Size;
            _blockDescriptors = blockDescriptors;
            _maxPooledColumnCount = math.max(0, maxPooledColumnCount);
            _maxPooledSectionArrayCount = math.max(0, maxPooledSectionArrayCount);
        }

        public int ColumnCount => _columns.Count;
        public int MixedSectionCount { get; private set; }
        public int PooledArrayCount => _freeArrays.Count;
        public int PooledColumnCount => _freeColumns.Count;
        public int ColumnTopologyRevision { get; private set; }

        /// <summary>Native memory occupied by active and pooled section arrays plus column skylight heightmaps.</summary>
        public long MemoryBytes => (long)(MixedSectionCount + _freeArrays.Count) * SectionGrid.Volume * sizeof(ushort)
            + (long)(_columns.Count + _freeColumns.Count) * SectionGrid.Area * sizeof(ushort);

        public Dictionary<int2, BlockColumn>.ValueCollection Columns => _columns.Values;

        public bool TryGetColumn(int2 position, out BlockColumn column) => _columns.TryGetValue(position, out column);

        /// <summary>Adds an all-air column at position, or returns the existing column.</summary>
        public BlockColumn AddColumn(int2 position)
        {
            if (_columns.TryGetValue(position, out BlockColumn column))
            {
                return column;
            }
            column = _freeColumns.Count > 0 ? _freeColumns.Pop() : new BlockColumn(SectionsPerColumn);
            column.Reset(position);
            _columns.Add(position, column);
            ColumnTopologyRevision++;
            return column;
        }

        public void RemoveColumn(int2 position)
        {
            if (!_columns.Remove(position, out BlockColumn column))
            {
                return;
            }
            ColumnTopologyRevision++;
            for (int sectionIndex = 0; sectionIndex < column.Sections.Length; sectionIndex++)
            {
                MakeUniform(ref column.Sections[sectionIndex], 0);
            }
            if (_freeColumns.Count < _maxPooledColumnCount)
            {
                _freeColumns.Push(column);
            }
            else
            {
                column.Dispose();
            }
        }

        /// <summary>Removes all active columns, returning native buffers up to the configured pool ceilings.</summary>
        public void Clear()
        {
            _clearBuffer.Clear();
            foreach (int2 position in _columns.Keys)
            {
                _clearBuffer.Add(position);
            }
            for (int index = 0; index < _clearBuffer.Count; index++)
            {
                RemoveColumn(_clearBuffer[index]);
            }
            _clearBuffer.Clear();
        }

        /// <summary>Disposes excess pooled native buffers and oversized scratch arrays to reclaim idle RAM.</summary>
        public void TrimIdlePools(int retainedColumnCount = 4, int retainedArrayCount = 16)
        {
            int targetColumns = math.clamp(retainedColumnCount, 0, _maxPooledColumnCount);
            int targetArrays = math.clamp(retainedArrayCount, 0, _maxPooledSectionArrayCount);
            while (_freeColumns.Count > targetColumns)
            {
                _freeColumns.Pop().Dispose();
            }
            while (_freeArrays.Count > targetArrays)
            {
                _freeArrays.Pop().Dispose();
            }
            if (_patternScratch.Length > MaxRetainedPatternScratchBlocks)
            {
                _patternScratch = Array.Empty<ushort>();
            }
        }

        /// <summary>Finds the highest non-air block Y at (worldX, worldZ) in loaded columns, skipping uniform air sections.</summary>
        public bool TryGetSurfaceY(int worldX, int worldZ, out int surfaceY)
        {
            if (!_columns.TryGetValue(new int2(worldX >> 4, worldZ >> 4), out BlockColumn column))
            {
                surfaceY = 0;
                return false;
            }
            int localX = worldX & 15;
            int localZ = worldZ & 15;
            int y = HeightBlocks - 1;
            while (y >= 0)
            {
                ref SectionBlocks section = ref column.Sections[y >> 4];
                if (section.IsUniform)
                {
                    if (section.UniformId != 0)
                    {
                        surfaceY = y;
                        return true;
                    }
                    y = (y & ~15) - 1;
                    continue;
                }
                if (section.Blocks[SectionGrid.Index(localX, y & 15, localZ)] != 0)
                {
                    surfaceY = y;
                    return true;
                }
                y--;
            }
            surfaceY = 0;
            return false;
        }

        /// <summary>Reads one block ID; coordinates outside loaded columns or world height return air (0).</summary>
        public ushort GetBlock(int3 position)
        {
            if (position.y < 0 || position.y >= HeightBlocks || !_columns.TryGetValue(SectionGrid.ColumnOf(position), out BlockColumn column))
            {
                return 0;
            }
            return column.Sections[position.y >> 4][SectionGrid.Index(position & 15)];
        }

        public BlockEditResult SetBlock(int3 position, ushort blockId, bool shouldCreateColumn)
        {
            var result = new BlockEditResult();
            if (position.y < 0 || position.y >= HeightBlocks)
            {
                return result;
            }
            int2 columnPosition = SectionGrid.ColumnOf(position);
            if (!_columns.TryGetValue(columnPosition, out BlockColumn column))
            {
                if (!shouldCreateColumn)
                {
                    return result;
                }
                column = AddColumn(columnPosition);
            }

            int sectionIndex = position.y >> 4;
            ref SectionBlocks section = ref column.Sections[sectionIndex];
            int blockIndex = SectionGrid.Index(position & 15);
            if (section[blockIndex] == blockId)
            {
                return result;
            }
            if (section.IsUniform)
            {
                MakeMixed(ref section);
            }
            section.Blocks[blockIndex] = blockId;
            if (section.Blocks[0] == blockId)
            {
                TryCompact(column, sectionIndex);
            }

            int localX = position.x & 15;
            int localZ = position.z & 15;
            int skyIndex = localX | (localZ << 4);
            int previousSkyStartY = column.SkyStartY[skyIndex];
            int currentSkyStartY = previousSkyStartY;
            if (!AllowsLight(blockId))
            {
                if (position.y >= previousSkyStartY)
                {
                    currentSkyStartY = position.y + 1;
                }
            }
            else if (position.y == previousSkyStartY - 1)
            {
                currentSkyStartY = FindSkyStartY(column, localX, localZ, position.y - 1);
            }
            column.SkyStartY[skyIndex] = (ushort)currentSkyStartY;

            result.IsChanged = true;
            result.PreviousSkyStartY = previousSkyStartY;
            result.CurrentSkyStartY = currentSkyStartY;
            return result;
        }

        /// <summary>Fills every block in the half-open box [min, max). Fully covered sections stay uniform.</summary>
        public void Fill(int3 min, int3 max, ushort blockId, bool shouldCreateColumns)
        {
            min.y = math.max(min.y, 0);
            max.y = math.min(max.y, HeightBlocks);
            if (math.any(min >= max))
            {
                return;
            }

            int2 firstColumn = SectionGrid.ColumnOf(min);
            int2 lastColumn = SectionGrid.ColumnOf(max - 1);
            for (int columnZ = firstColumn.y; columnZ <= lastColumn.y; columnZ++)
            {
                for (int columnX = firstColumn.x; columnX <= lastColumn.x; columnX++)
                {
                    var columnPosition = new int2(columnX, columnZ);
                    if (!_columns.TryGetValue(columnPosition, out BlockColumn column))
                    {
                        if (!shouldCreateColumns)
                        {
                            continue;
                        }
                        column = AddColumn(columnPosition);
                    }

                    int firstSectionY = min.y >> 4;
                    int lastSectionY = (max.y - 1) >> 4;
                    for (int sectionIndex = firstSectionY; sectionIndex <= lastSectionY; sectionIndex++)
                    {
                        int3 sectionOrigin = new int3(columnX, sectionIndex, columnZ) * SectionGrid.Size;
                        int3 localMin = math.max(min - sectionOrigin, 0);
                        int3 localMax = math.min(max - sectionOrigin, SectionGrid.Size);
                        ref SectionBlocks section = ref column.Sections[sectionIndex];

                        if (math.all(localMin == 0) && math.all(localMax == SectionGrid.Size))
                        {
                            MakeUniform(ref section, blockId);
                            continue;
                        }
                        if (section.IsUniform)
                        {
                            if (section.UniformId == blockId)
                            {
                                continue;
                            }
                            MakeMixed(ref section);
                        }

                        Span<ushort> blocksSpan = section.Blocks.AsSpan();
                        int rowLength = localMax.x - localMin.x;
                        for (int y = localMin.y; y < localMax.y; y++)
                        {
                            for (int z = localMin.z; z < localMax.z; z++)
                            {
                                blocksSpan.Slice(SectionGrid.Index(localMin.x, y, z), rowLength).Fill(blockId);
                            }
                        }
                        if (section.Blocks[0] == blockId)
                        {
                            TryCompact(column, sectionIndex);
                        }
                    }

                    int2 columnOrigin = new int2(columnX, columnZ) * SectionGrid.Size;
                    int2 skyMin = math.max(min.xz - columnOrigin, 0);
                    int2 skyMax = math.min(max.xz - columnOrigin, SectionGrid.Size);
                    for (int z = skyMin.y; z < skyMax.y; z++)
                    {
                        for (int x = skyMin.x; x < skyMax.x; x++)
                        {
                            column.SkyStartY[x | (z << 4)] = (ushort)FindSkyStartY(column, x, z, HeightBlocks - 1);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Stamps a BlockPattern into storage column-by-column using a reusable scratch buffer and
        /// recomputes SkyStartY once per affected column instead of per block.
        /// </summary>
        public void PlaceBlocks(BlockPattern pattern, int3 origin, bool shouldIncludeAir, bool shouldCreateColumns)
        {
            if (pattern == null)
            {
                return;
            }
            Vector3Int size = pattern.Size;
            int volume = pattern.Volume;
            if (volume <= 0 || size.x <= 0 || size.y <= 0 || size.z <= 0)
            {
                return;
            }

            int clampedYStart = math.max(0, -origin.y);
            int clampedYEnd = math.min(size.y, HeightBlocks - origin.y);
            if (clampedYStart >= clampedYEnd)
            {
                return;
            }

            if (_patternScratch.Length < volume)
            {
                _patternScratch = new ushort[volume];
            }
            Span<ushort> patternBlocks = _patternScratch.AsSpan(0, volume);
            pattern.CopyTo(patternBlocks);

            int3 min = new int3(origin.x, origin.y + clampedYStart, origin.z);
            int3 max = new int3(origin.x + size.x, origin.y + clampedYEnd, origin.z + size.z);
            int2 firstColumn = SectionGrid.ColumnOf(min);
            int2 lastColumn = SectionGrid.ColumnOf(max - 1);
            int firstSectionY = min.y >> 4;
            int lastSectionY = (max.y - 1) >> 4;

            for (int columnZ = firstColumn.y; columnZ <= lastColumn.y; columnZ++)
            {
                int worldZStart = math.max(min.z, columnZ * SectionGrid.Size);
                int worldZEnd = math.min(max.z, (columnZ + 1) * SectionGrid.Size);
                int localZStart = worldZStart - columnZ * SectionGrid.Size;
                int localZEnd = worldZEnd - columnZ * SectionGrid.Size;

                for (int columnX = firstColumn.x; columnX <= lastColumn.x; columnX++)
                {
                    var columnPosition = new int2(columnX, columnZ);
                    bool hasColumn = _columns.TryGetValue(columnPosition, out BlockColumn column);
                    if (!hasColumn && !shouldCreateColumns)
                    {
                        continue;
                    }

                    int worldXStart = math.max(min.x, columnX * SectionGrid.Size);
                    int worldXEnd = math.min(max.x, (columnX + 1) * SectionGrid.Size);
                    int localXStart = worldXStart - columnX * SectionGrid.Size;
                    int localXEnd = worldXEnd - columnX * SectionGrid.Size;
                    int runLengthX = localXEnd - localXStart;
                    int patternXStart = worldXStart - origin.x;

                    bool columnModified = false;
                    for (int sectionY = firstSectionY; sectionY <= lastSectionY; sectionY++)
                    {
                        bool sectionModified = false;
                        int worldYStart = math.max(min.y, sectionY * SectionGrid.Size);
                        int worldYEnd = math.min(max.y, (sectionY + 1) * SectionGrid.Size);

                        for (int worldY = worldYStart; worldY < worldYEnd; worldY++)
                        {
                            int localY = worldY - sectionY * SectionGrid.Size;
                            int patternYOffset = (worldY - origin.y) * size.z;

                            for (int worldZ = worldZStart; worldZ < worldZEnd; worldZ++)
                            {
                                int localZ = worldZ - columnZ * SectionGrid.Size;
                                int patternRowOffset = (patternYOffset + (worldZ - origin.z)) * size.x + patternXStart;
                                int sectionRowOffset = SectionGrid.Index(localXStart, localY, localZ);

                                for (int offsetX = 0; offsetX < runLengthX; offsetX++)
                                {
                                    ushort blockId = patternBlocks[patternRowOffset + offsetX];
                                    if (blockId == 0 && !shouldIncludeAir)
                                    {
                                        continue;
                                    }
                                    if (!hasColumn)
                                    {
                                        column = AddColumn(columnPosition);
                                        hasColumn = true;
                                    }
                                    ref SectionBlocks section = ref column.Sections[sectionY];
                                    int blockIndex = sectionRowOffset + offsetX;
                                    if (section[blockIndex] == blockId)
                                    {
                                        continue;
                                    }
                                    if (section.IsUniform)
                                    {
                                        MakeMixed(ref section);
                                    }
                                    section.Blocks[blockIndex] = blockId;
                                    sectionModified = true;
                                    columnModified = true;
                                }
                            }
                        }

                        if (sectionModified && hasColumn)
                        {
                            TryCompact(column, sectionY);
                        }
                    }

                    if (columnModified)
                    {
                        for (int localZ = localZStart; localZ < localZEnd; localZ++)
                        {
                            for (int localX = localXStart; localX < localXEnd; localX++)
                            {
                                column.SkyStartY[localX | (localZ << 4)] = (ushort)FindSkyStartY(column, localX, localZ, HeightBlocks - 1);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Exports blocks in [min, min + size) into destination (X fastest, then Z, then Y) while
        /// caching each BlockColumn across its full X/Z span.
        /// </summary>
        public void ExportBlocks(int3 min, int3 size, Span<ushort> destination)
        {
            if (size.x < 0 || size.y < 0 || size.z < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(size), size, "Export size components must be non-negative.");
            }
            long volumeLong = (long)size.x * size.y * size.z;
            if (destination.Length < volumeLong)
            {
                throw new ArgumentException($"Destination requires at least {volumeLong} entries, got {destination.Length}.", nameof(destination));
            }
            if (volumeLong == 0)
            {
                return;
            }

            int volume = (int)volumeLong;
            int clampedYStart = math.max(0, -min.y);
            int clampedYEnd = math.min(size.y, HeightBlocks - min.y);
            if (clampedYStart >= clampedYEnd)
            {
                destination.Slice(0, volume).Clear();
                return;
            }

            int sliceArea = size.x * size.z;
            if (clampedYStart > 0)
            {
                destination.Slice(0, clampedYStart * sliceArea).Clear();
            }
            if (clampedYEnd < size.y)
            {
                destination.Slice(clampedYEnd * sliceArea, (size.y - clampedYEnd) * sliceArea).Clear();
            }

            int3 clampedMin = new int3(min.x, min.y + clampedYStart, min.z);
            int3 clampedMax = new int3(min.x + size.x, min.y + clampedYEnd, min.z + size.z);
            int2 firstColumn = SectionGrid.ColumnOf(clampedMin);
            int2 lastColumn = SectionGrid.ColumnOf(clampedMax - 1);
            int firstSectionY = clampedMin.y >> 4;
            int lastSectionY = (clampedMax.y - 1) >> 4;

            for (int columnZ = firstColumn.y; columnZ <= lastColumn.y; columnZ++)
            {
                int worldZStart = math.max(clampedMin.z, columnZ * SectionGrid.Size);
                int worldZEnd = math.min(clampedMax.z, (columnZ + 1) * SectionGrid.Size);

                for (int columnX = firstColumn.x; columnX <= lastColumn.x; columnX++)
                {
                    int worldXStart = math.max(clampedMin.x, columnX * SectionGrid.Size);
                    int worldXEnd = math.min(clampedMax.x, (columnX + 1) * SectionGrid.Size);
                    int runLengthX = worldXEnd - worldXStart;
                    int destinationX = worldXStart - min.x;
                    int sourceX = worldXStart - columnX * SectionGrid.Size;

                    bool hasColumn = _columns.TryGetValue(new int2(columnX, columnZ), out BlockColumn column);

                    for (int sectionY = firstSectionY; sectionY <= lastSectionY; sectionY++)
                    {
                        int worldYStart = math.max(clampedMin.y, sectionY * SectionGrid.Size);
                        int worldYEnd = math.min(clampedMax.y, (sectionY + 1) * SectionGrid.Size);

                        if (!hasColumn)
                        {
                            FillExportSlice(destination, min, size, worldYStart, worldYEnd, worldZStart, worldZEnd, destinationX, runLengthX, 0);
                            continue;
                        }

                        SectionBlocks section = column.Sections[sectionY];
                        if (section.IsUniform)
                        {
                            FillExportSlice(destination, min, size, worldYStart, worldYEnd, worldZStart, worldZEnd, destinationX, runLengthX, section.UniformId);
                        }
                        else
                        {
                            ReadOnlySpan<ushort> sectionSpan = section.Blocks.AsReadOnlySpan();
                            for (int worldY = worldYStart; worldY < worldYEnd; worldY++)
                            {
                                int sourceY = worldY - sectionY * SectionGrid.Size;
                                int destinationYOffset = (worldY - min.y) * sliceArea + destinationX;
                                for (int worldZ = worldZStart; worldZ < worldZEnd; worldZ++)
                                {
                                    int sourceOffset = SectionGrid.Index(sourceX, sourceY, worldZ - columnZ * SectionGrid.Size);
                                    int destinationOffset = destinationYOffset + (worldZ - min.z) * size.x;
                                    sectionSpan.Slice(sourceOffset, runLengthX).CopyTo(destination.Slice(destinationOffset, runLengthX));
                                }
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Directly copies the exact 32x32x32 neighborhood sub-slices (64 KB) and 32x32 box skylight
        /// start map for one section from its 3x3x3 neighboring sections into job input buffers.
        /// </summary>
        public void CopyNeighborhood(
            int2 columnPosition,
            int sectionY,
            bool isSolidBelowWorld,
            NativeArray<ushort> destinationBlocks,
            NativeArray<byte> destinationBoxSkyStart)
        {
            CopyNeighborhood(
                columnPosition,
                sectionY,
                isSolidBelowWorld,
                NeighborhoodLayout.Default,
                destinationBlocks,
                destinationBoxSkyStart);
        }

        public void CopyNeighborhood(
            int2 columnPosition,
            int sectionY,
            bool isSolidBelowWorld,
            NeighborhoodLayout layout,
            NativeArray<ushort> destinationBlocks,
            NativeArray<byte> destinationBoxSkyStart)
        {
            if (destinationBlocks.Length < layout.Volume)
            {
                throw new ArgumentException($"Destination blocks require at least {layout.Volume} entries, got {destinationBlocks.Length}.", nameof(destinationBlocks));
            }
            if (destinationBoxSkyStart.Length < layout.Area)
            {
                throw new ArgumentException($"Destination box sky start requires at least {layout.Area} entries, got {destinationBoxSkyStart.Length}.", nameof(destinationBoxSkyStart));
            }

            Span<ushort> destinationBlockSpan = destinationBlocks.AsSpan();
            Span<byte> destinationSkySpan = destinationBoxSkyStart.AsSpan();
            int border = layout.BorderBlocks;
            int boxSize = layout.Size;
            int boxBottomY = sectionY * SectionGrid.Size - border;
            byte missingSkyStart = (byte)math.clamp(!isSolidBelowWorld ? 0 : -boxBottomY, 0, boxSize);

            for (int dz = -1; dz <= 1; dz++)
            {
                int destinationStartZ = dz == -1 ? 0 : (dz == 0 ? border : border + SectionGrid.Size);
                int sourceStartZ = dz == -1 ? SectionGrid.Size - border : 0;
                int lengthZ = dz == 0 ? SectionGrid.Size : border;

                for (int dx = -1; dx <= 1; dx++)
                {
                    int destinationStartX = dx == -1 ? 0 : (dx == 0 ? border : border + SectionGrid.Size);
                    int sourceStartX = dx == -1 ? SectionGrid.Size - border : 0;
                    int lengthX = dx == 0 ? SectionGrid.Size : border;

                    bool hasColumn = _columns.TryGetValue(columnPosition + new int2(dx, dz), out BlockColumn column);

                    if (hasColumn)
                    {
                        ReadOnlySpan<ushort> columnSkySpan = column.SkyStartY.AsReadOnlySpan();
                        for (int offsetZ = 0; offsetZ < lengthZ; offsetZ++)
                        {
                            int sourceSkyRow = (sourceStartZ + offsetZ) << 4;
                            int destinationSkyRow = (destinationStartZ + offsetZ) * boxSize;
                            for (int offsetX = 0; offsetX < lengthX; offsetX++)
                            {
                                int skyStart = columnSkySpan[(sourceStartX + offsetX) | sourceSkyRow];
                                int boxSkyStart = (skyStart == 0 && !isSolidBelowWorld) ? 0 : (skyStart - boxBottomY);
                                destinationSkySpan[destinationStartX + offsetX + destinationSkyRow] = (byte)math.clamp(boxSkyStart, 0, boxSize);
                            }
                        }
                    }
                    else
                    {
                        for (int offsetZ = 0; offsetZ < lengthZ; offsetZ++)
                        {
                            int destinationSkyOffset = destinationStartX + (destinationStartZ + offsetZ) * boxSize;
                            destinationSkySpan.Slice(destinationSkyOffset, lengthX).Fill(missingSkyStart);
                        }
                    }

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int destinationStartY = dy == -1 ? 0 : (dy == 0 ? border : border + SectionGrid.Size);
                        int sourceStartY = dy == -1 ? SectionGrid.Size - border : 0;
                        int lengthY = dy == 0 ? SectionGrid.Size : border;

                        int targetSectionY = sectionY + dy;
                        if (!hasColumn || targetSectionY < 0 || targetSectionY >= SectionsPerColumn)
                        {
                            FillNeighborhoodSlice(destinationBlockSpan, layout, destinationStartX, destinationStartY, destinationStartZ, lengthX, lengthY, lengthZ, 0);
                            continue;
                        }

                        SectionBlocks section = column.Sections[targetSectionY];
                        if (section.IsUniform)
                        {
                            FillNeighborhoodSlice(destinationBlockSpan, layout, destinationStartX, destinationStartY, destinationStartZ, lengthX, lengthY, lengthZ, section.UniformId);
                        }
                        else
                        {
                            ReadOnlySpan<ushort> sourceBlockSpan = section.Blocks.AsReadOnlySpan();
                            for (int offsetY = 0; offsetY < lengthY; offsetY++)
                            {
                                int sourceY = sourceStartY + offsetY;
                                int destinationY = destinationStartY + offsetY;
                                for (int offsetZ = 0; offsetZ < lengthZ; offsetZ++)
                                {
                                    int sourceOffset = SectionGrid.Index(sourceStartX, sourceY, sourceStartZ + offsetZ);
                                    int destinationOffset = layout.Index(destinationStartX, destinationY, destinationStartZ + offsetZ);
                                    sourceBlockSpan.Slice(sourceOffset, lengthX).CopyTo(destinationBlockSpan.Slice(destinationOffset, lengthX));
                                }
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Converts a mixed section back to uniform when every block inside it has the same ID.</summary>
        public bool TryCompact(BlockColumn column, int sectionIndex)
        {
            ref SectionBlocks section = ref column.Sections[sectionIndex];
            if (section.IsUniform)
            {
                return true;
            }
            ReadOnlySpan<ushort> blocks = section.Blocks.AsReadOnlySpan();
            ushort firstBlockId = blocks[0];
            for (int blockIndex = 1; blockIndex < blocks.Length; blockIndex++)
            {
                if (blocks[blockIndex] != firstBlockId)
                {
                    return false;
                }
            }
            MakeUniform(ref section, firstBlockId);
            return true;
        }

        /// <summary>Loads a generated column using outputs produced by ColumnSummaryJob.</summary>
        public BlockColumn LoadColumn(
            int2 position,
            NativeArray<ushort> blocks,
            NativeArray<int> uniformIds,
            NativeArray<ushort> skyStartY)
        {
            BlockColumn column = AddColumn(position);
            for (int sectionIndex = 0; sectionIndex < SectionsPerColumn; sectionIndex++)
            {
                ref SectionBlocks section = ref column.Sections[sectionIndex];
                if (uniformIds[sectionIndex] >= 0)
                {
                    MakeUniform(ref section, (ushort)uniformIds[sectionIndex]);
                    continue;
                }
                if (section.IsUniform)
                {
                    MakeMixed(ref section, false);
                }
                NativeArray<ushort>.Copy(blocks, sectionIndex * SectionGrid.Volume, section.Blocks, 0, SectionGrid.Volume);
            }
            NativeArray<ushort>.Copy(skyStartY, column.SkyStartY);
            return column;
        }

        /// <summary>Overwrites an entire section. Caller must invoke RecomputeSkyStart afterwards.</summary>
        public void ReplaceSection(BlockColumn column, int sectionIndex, ReadOnlySpan<ushort> blocks)
        {
            if (blocks.Length != SectionGrid.Volume)
            {
                throw new ArgumentException($"Section data requires {SectionGrid.Volume} blocks, got {blocks.Length}.", nameof(blocks));
            }
            ref SectionBlocks section = ref column.Sections[sectionIndex];
            ushort firstBlockId = blocks[0];
            bool isUniform = true;
            for (int blockIndex = 1; blockIndex < blocks.Length; blockIndex++)
            {
                if (blocks[blockIndex] != firstBlockId)
                {
                    isUniform = false;
                    break;
                }
            }
            if (isUniform)
            {
                MakeUniform(ref section, firstBlockId);
                return;
            }
            if (section.IsUniform)
            {
                MakeMixed(ref section, false);
            }
            blocks.CopyTo(section.Blocks.AsSpan());
        }

        /// <summary>Sets a single block inside a section without updating SkyStartY.</summary>
        public void SetInSection(BlockColumn column, int sectionIndex, int blockIndex, ushort blockId)
        {
            ref SectionBlocks section = ref column.Sections[sectionIndex];
            if (section[blockIndex] == blockId)
            {
                return;
            }
            if (section.IsUniform)
            {
                MakeMixed(ref section);
            }
            section.Blocks[blockIndex] = blockId;
        }

        public void CopySection(BlockColumn column, int sectionIndex, Span<ushort> destination)
        {
            if (destination.Length < SectionGrid.Volume)
            {
                throw new ArgumentException($"Destination requires at least {SectionGrid.Volume} entries, got {destination.Length}.", nameof(destination));
            }
            SectionBlocks section = column.Sections[sectionIndex];
            Span<ushort> slice = destination.Slice(0, SectionGrid.Volume);
            if (section.IsUniform)
            {
                slice.Fill(section.UniformId);
            }
            else
            {
                section.Blocks.AsReadOnlySpan().CopyTo(slice);
            }
        }

        public void RecomputeSkyStart(BlockColumn column)
        {
            for (int z = 0; z < SectionGrid.Size; z++)
            {
                for (int x = 0; x < SectionGrid.Size; x++)
                {
                    column.SkyStartY[x | (z << 4)] = (ushort)FindSkyStartY(column, x, z, HeightBlocks - 1);
                }
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            foreach (BlockColumn column in _columns.Values)
            {
                for (int sectionIndex = 0; sectionIndex < column.Sections.Length; sectionIndex++)
                {
                    if (column.Sections[sectionIndex].Blocks.IsCreated)
                    {
                        column.Sections[sectionIndex].Blocks.Dispose();
                        column.Sections[sectionIndex].Blocks = default;
                    }
                    column.Sections[sectionIndex].UniformId = 0;
                }
                column.Dispose();
            }
            _columns.Clear();
            MixedSectionCount = 0;
            while (_freeColumns.Count > 0)
            {
                _freeColumns.Pop().Dispose();
            }
            while (_freeArrays.Count > 0)
            {
                _freeArrays.Pop().Dispose();
            }
            _clearBuffer.Clear();
            _patternScratch = Array.Empty<ushort>();
        }

        private bool AllowsLight(ushort blockId)
        {
            if (!_blockDescriptors.IsCreated || _blockDescriptors.Length == 0)
            {
                return blockId == 0;
            }
            BlockDescriptor descriptor = blockId < _blockDescriptors.Length
                ? _blockDescriptors[blockId]
                : _blockDescriptors[0];
            return descriptor.HasFlag(BlockFlags.AllowsLight);
        }

        private int FindSkyStartY(BlockColumn column, int x, int z, int fromY)
        {
            int y = fromY;
            while (y >= 0)
            {
                ref SectionBlocks section = ref column.Sections[y >> 4];
                if (section.IsUniform)
                {
                    if (!AllowsLight(section.UniformId))
                    {
                        return y + 1;
                    }
                    y = (y & ~15) - 1;
                    continue;
                }
                if (!AllowsLight(section.Blocks[SectionGrid.Index(x, y & 15, z)]))
                {
                    return y + 1;
                }
                y--;
            }
            return 0;
        }

        private void MakeMixed(ref SectionBlocks section, bool shouldFill = true)
        {
            NativeArray<ushort> blocks = _freeArrays.Count > 0
                ? _freeArrays.Pop()
                : new NativeArray<ushort>(SectionGrid.Volume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (shouldFill)
            {
                blocks.AsSpan().Fill(section.UniformId);
            }
            section.Blocks = blocks;
            MixedSectionCount++;
        }

        private void MakeUniform(ref SectionBlocks section, ushort blockId)
        {
            if (section.Blocks.IsCreated)
            {
                if (_freeArrays.Count < _maxPooledSectionArrayCount)
                {
                    _freeArrays.Push(section.Blocks);
                }
                else
                {
                    section.Blocks.Dispose();
                }
                section.Blocks = default;
                MixedSectionCount--;
            }
            section.UniformId = blockId;
        }

        private static void FillNeighborhoodSlice(
            Span<ushort> destination,
            NeighborhoodLayout layout,
            int destinationStartX,
            int destinationStartY,
            int destinationStartZ,
            int lengthX,
            int lengthY,
            int lengthZ,
            ushort blockId)
        {
            for (int offsetY = 0; offsetY < lengthY; offsetY++)
            {
                int destinationY = destinationStartY + offsetY;
                for (int offsetZ = 0; offsetZ < lengthZ; offsetZ++)
                {
                    int destinationOffset = layout.Index(destinationStartX, destinationY, destinationStartZ + offsetZ);
                    destination.Slice(destinationOffset, lengthX).Fill(blockId);
                }
            }
        }

        private static void FillExportSlice(
            Span<ushort> destination,
            int3 min,
            int3 size,
            int worldYStart,
            int worldYEnd,
            int worldZStart,
            int worldZEnd,
            int destinationX,
            int runLengthX,
            ushort blockId)
        {
            int sliceArea = size.x * size.z;
            for (int worldY = worldYStart; worldY < worldYEnd; worldY++)
            {
                int destinationYOffset = (worldY - min.y) * sliceArea + destinationX;
                for (int worldZ = worldZStart; worldZ < worldZEnd; worldZ++)
                {
                    int destinationOffset = destinationYOffset + (worldZ - min.z) * size.x;
                    destination.Slice(destinationOffset, runLengthX).Fill(blockId);
                }
            }
        }
    }
}
