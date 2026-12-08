using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Immutable per-build meshing and lighting configuration snapshot.</summary>
    internal struct BuildSettings
    {
        public bool HasSmoothLighting;
        public bool IsSolidBelowWorld;
        public bool IsGreedyMeshingEnabled;
        public int LightLevels;

        public int EffectiveLightLevels => LightLevels > 0 ? math.clamp(LightLevels, 1, 15) : 7;
    }
}
