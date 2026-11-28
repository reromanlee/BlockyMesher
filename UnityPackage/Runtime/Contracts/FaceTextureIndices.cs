using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Texture2DArray layer indices for the six faces of a block.</summary>
    [Serializable]
    public struct FaceTextureIndices
    {
        [Min(0)] public int right;
        [Min(0)] public int left;
        [Min(0)] public int up;
        [Min(0)] public int down;
        [Min(0)] public int forward;
        [Min(0)] public int back;

        public FaceTextureIndices(int allLayerIndex) : this(allLayerIndex, allLayerIndex, allLayerIndex)
        {
        }

        public FaceTextureIndices(int sideLayerIndex, int topLayerIndex, int bottomLayerIndex)
        {
            right = sideLayerIndex;
            left = sideLayerIndex;
            forward = sideLayerIndex;
            back = sideLayerIndex;
            up = topLayerIndex;
            down = bottomLayerIndex;
        }

        public int this[FaceDirection face] => face switch
        {
            FaceDirection.Right => right,
            FaceDirection.Left => left,
            FaceDirection.Up => up,
            FaceDirection.Down => down,
            FaceDirection.Forward => forward,
            _ => back,
        };
    }
}
