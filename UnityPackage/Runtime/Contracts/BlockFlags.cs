using System;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Packed per-block capability flags read by storage, lighting, meshing, and collision jobs.</summary>
    [Flags]
    internal enum BlockFlags : byte
    {
        None = 0,
        IsVisible = 1 << 0,
        IsOpaque = 1 << 1,
        AllowsLight = 1 << 2,
        IsCollidable = 1 << 3,
        HidesSameNeighbor = 1 << 4,
    }
}
