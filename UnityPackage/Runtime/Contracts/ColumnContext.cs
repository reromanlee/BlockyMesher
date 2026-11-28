using reromanlee.BlockyMesher.Common.Coordinates;
using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Coordinate and seed context supplied to deterministic terrain generation steps.</summary>
    public struct ColumnContext
    {
        /// <summary>Column grid coordinate (world block X = Position.x * 16 + localX).</summary>
        public int2 Position;

        /// <summary>Total column height in blocks.</summary>
        public int HeightBlocks;

        /// <summary>Deterministic generator seed.</summary>
        public uint Seed;

        /// <summary>Lowest corner of the column in block coordinates.</summary>
        public int3 Origin => new int3(Position.x * SectionGrid.Size, 0, Position.y * SectionGrid.Size);

        /// <summary>Flat array index inside a column buffer (X fastest, then Z, then Y).</summary>
        public static int Index(int x, int y, int z) => x | (z << 4) | (y << 8);
    }
}
