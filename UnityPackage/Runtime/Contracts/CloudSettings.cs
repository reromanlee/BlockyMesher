using System;
using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Geometry detail mode for the animated sky cloud layer.</summary>
    public enum CloudRenderMode
    {
        /// <summary>Full 3D extruded cloud volume with greedy top/bottom planes and culled exposed side walls.</summary>
        Volumetric = 0,

        /// <summary>Lightweight single greedy-merged horizontal plane for ultra-low-end WebGL and mobile devices.</summary>
        Flat = 1,
    }

    /// <summary>Immutable-style configuration controlling cell-snapped Burst cloud meshing.</summary>
    [Serializable]
    public struct CloudSettings : IEquatable<CloudSettings>
    {
        /// <summary>Minimum allowed cloud cell width in meters.</summary>
        public const float MinimumCellSizeMeters = 0.5f;

        /// <summary>Minimum allowed volumetric cloud thickness in meters.</summary>
        public const float MinimumThicknessMeters = 0.25f;

        /// <summary>Maximum allowed circular view radius in cloud cells to bound vertex counts on WebGL/mobile.</summary>
        public const int MaximumViewRadiusCells = 96;

        /// <summary>Volumetric 3D slab or single-plane flat geometry mode.</summary>
        public CloudRenderMode RenderMode;

        /// <summary>World-space width and depth of one cloud pattern texel in meters.</summary>
        public float CellSizeMeters;

        /// <summary>World-space vertical thickness of volumetric clouds in meters.</summary>
        public float ThicknessMeters;

        /// <summary>Circular view radius around the focus point in cloud cells.</summary>
        public int ViewRadiusCells;

        /// <summary>Alpha or luminance threshold (1..255) classifying a pattern texel as solid cloud.</summary>
        public byte AlphaThreshold;

        public static CloudSettings Default => new CloudSettings
        {
            RenderMode = CloudRenderMode.Volumetric,
            CellSizeMeters = 12f,
            ThicknessMeters = 4f,
            ViewRadiusCells = 24,
            AlphaThreshold = 128,
        };

        public CloudSettings Sanitized()
        {
            return new CloudSettings
            {
                RenderMode = RenderMode,
                CellSizeMeters = math.max(MinimumCellSizeMeters, CellSizeMeters),
                ThicknessMeters = math.max(MinimumThicknessMeters, ThicknessMeters),
                ViewRadiusCells = math.clamp(ViewRadiusCells, 1, MaximumViewRadiusCells),
                AlphaThreshold = AlphaThreshold < 1 ? (byte)1 : AlphaThreshold,
            };
        }

        public bool Equals(CloudSettings other)
        {
            return RenderMode == other.RenderMode
                && CellSizeMeters.Equals(other.CellSizeMeters)
                && ThicknessMeters.Equals(other.ThicknessMeters)
                && ViewRadiusCells == other.ViewRadiusCells
                && AlphaThreshold == other.AlphaThreshold;
        }

        public override bool Equals(object other)
        {
            return other is CloudSettings settings && Equals(settings);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)RenderMode;
                hash = (hash * 397) ^ CellSizeMeters.GetHashCode();
                hash = (hash * 397) ^ ThicknessMeters.GetHashCode();
                hash = (hash * 397) ^ ViewRadiusCells;
                hash = (hash * 397) ^ AlphaThreshold;
                return hash;
            }
        }
    }
}
