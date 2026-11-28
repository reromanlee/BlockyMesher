namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Immutable per-build meshing and lighting configuration snapshot.</summary>
    internal struct BuildSettings
    {
        public bool HasSmoothLighting;
        public bool IsSolidBelowWorld;
        public bool IsGreedyMeshingEnabled;
    }
}
