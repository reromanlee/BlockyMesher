using System;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Configuration controlling 3D sub-voxel prop mesh generation from a <see cref="VoxelModelAsset"/>.</summary>
    [Serializable]
    public struct VoxelBuildSettings
    {
        public static VoxelBuildSettings Default => new VoxelBuildSettings
        {
            IsGreedyMeshingEnabled = true,
            PixelsPerUnit = 0,
            HasPivotOverride = false,
            Pivot = new Vector3(0.5f, 0f, 0.5f),
            ShouldMarkNoLongerReadable = true,
        };

        /// <summary>Merges coplanar adjacent sub-voxel faces sharing identical Color32 values into greedy quads.</summary>
        public bool IsGreedyMeshingEnabled;

        /// <summary>Optional pixels-per-unit override (1..64); 0 inherits <see cref="VoxelModelAsset.PixelsPerUnit"/>.</summary>
        [Range(0, VoxelModelAsset.MaxPixelsPerUnit)] public int PixelsPerUnit;

        /// <summary>When true, overrides <see cref="VoxelModelAsset.Pivot"/> with <see cref="Pivot"/>.</summary>
        public bool HasPivotOverride;

        /// <summary>Normalized pivot inside the model bounds; (0.5, 0, 0.5) centers X/Z on the floor plane.</summary>
        public Vector3 Pivot;

        /// <summary>Releases CPU mesh copy after GPU upload (true at runtime; false for Editor asset baking).</summary>
        public bool ShouldMarkNoLongerReadable;

        public int ResolvePixelsPerUnit(int modelPixelsPerUnit)
        {
            int raw = PixelsPerUnit > 0 ? PixelsPerUnit : modelPixelsPerUnit;
            return Mathf.Clamp(raw > 0 ? raw : VoxelModelAsset.DefaultPixelsPerUnit, VoxelModelAsset.MinPixelsPerUnit, VoxelModelAsset.MaxPixelsPerUnit);
        }

        public Vector3 ResolvePivot(Vector3 modelPivot)
        {
            return HasPivotOverride ? Pivot : modelPivot;
        }

        public VoxelBuildSettings Sanitized()
        {
            return new VoxelBuildSettings
            {
                IsGreedyMeshingEnabled = IsGreedyMeshingEnabled,
                PixelsPerUnit = PixelsPerUnit <= 0
                    ? 0
                    : Mathf.Clamp(PixelsPerUnit, VoxelModelAsset.MinPixelsPerUnit, VoxelModelAsset.MaxPixelsPerUnit),
                HasPivotOverride = HasPivotOverride,
                Pivot = Pivot,
                ShouldMarkNoLongerReadable = ShouldMarkNoLongerReadable,
            };
        }
    }
}
