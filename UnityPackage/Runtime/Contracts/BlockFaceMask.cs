using System;
using reromanlee.BlockyMesher.Common.Coordinates;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Bitmask selecting which faces of a block receive a texture variation or sub-biome tint rule.</summary>
    [Flags]
    public enum BlockFaceMask : byte
    {
        None = 0,
        Right = 1 << (int)FaceDirection.Right,
        Left = 1 << (int)FaceDirection.Left,
        Up = 1 << (int)FaceDirection.Up,
        Down = 1 << (int)FaceDirection.Down,
        Forward = 1 << (int)FaceDirection.Forward,
        Back = 1 << (int)FaceDirection.Back,
        Sides = Right | Left | Forward | Back,
        TopBottom = Up | Down,
        All = Sides | TopBottom,
    }
}
