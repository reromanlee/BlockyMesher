using System;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Configuration controlling Minecraft-style 3D pixel extrusion of 2D item textures.</summary>
    [Serializable]
    public struct ItemBuildSettings
    {
        public static ItemBuildSettings Default => new ItemBuildSettings
        {
            AlphaThreshold = 128,
            Pivot = new Vector3(0.5f, 0.5f, 0.5f),
            PreserveAspectRatio = true,
            ShouldMarkNoLongerReadable = true,
        };

        /// <summary>Minimum alpha channel byte (1..255) considered solid during extrusion.</summary>
        [Range(1, 255)] public byte AlphaThreshold;

        /// <summary>Normalized pivot inside the generated item bounds (0.5, 0.5, 0.5 centers the mesh).</summary>
        public Vector3 Pivot;

        /// <summary>When true, non-square textures keep square voxel pixels scaled inside 1x1 units; when false, stretches to 1x1.</summary>
        public bool PreserveAspectRatio;

        /// <summary>Releases CPU mesh copy after GPU upload (true at runtime; false for Editor asset baking).</summary>
        public bool ShouldMarkNoLongerReadable;

        public ItemBuildSettings Sanitized()
        {
            return new ItemBuildSettings
            {
                AlphaThreshold = AlphaThreshold < 1 ? (byte)1 : AlphaThreshold,
                Pivot = Pivot,
                PreserveAspectRatio = PreserveAspectRatio,
                ShouldMarkNoLongerReadable = ShouldMarkNoLongerReadable,
            };
        }
    }
}
