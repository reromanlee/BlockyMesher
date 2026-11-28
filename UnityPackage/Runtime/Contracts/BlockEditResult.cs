namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Delta reported by single-block storage mutations so callers dirty only affected regions.</summary>
    internal struct BlockEditResult
    {
        public bool IsChanged;
        public int PreviousSkyStartY;
        public int CurrentSkyStartY;
    }
}
