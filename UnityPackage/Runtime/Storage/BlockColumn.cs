using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using Unity.Collections;
using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>
    /// Vertical stack of 16x16x16 sections at one column coordinate, paired with a 16x16 skylight
    /// heightmap tracking the lowest Y where every block above allows light through.
    /// </summary>
    internal sealed class BlockColumn : IDisposable
    {
        public readonly SectionBlocks[] Sections;

        /// <summary>
        /// Per-(x, z) skylight start Y indexed by <c>x | (z &lt;&lt; 4)</c>. Direct skylight reaches
        /// every block at or above this Y coordinate.
        /// </summary>
        public NativeArray<ushort> SkyStartY;

        public int2 Position { get; private set; }

        public BlockColumn(int sectionCount)
        {
            if (sectionCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sectionCount), sectionCount, "Section count must be positive.");
            }
            Sections = new SectionBlocks[sectionCount];
            SkyStartY = new NativeArray<ushort>(SectionGrid.Area, Allocator.Persistent);
        }

        /// <summary>Rebinds this pooled column to a new coordinate. All sections must already be uniform air.</summary>
        public void Reset(int2 position)
        {
            Position = position;
            if (SkyStartY.IsCreated)
            {
                SkyStartY.AsSpan().Clear();
            }
        }

        public void Dispose()
        {
            if (SkyStartY.IsCreated)
            {
                SkyStartY.Dispose();
                SkyStartY = default;
            }
        }
    }
}
