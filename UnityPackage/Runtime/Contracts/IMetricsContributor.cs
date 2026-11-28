namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Extension hook allowing downward-registered collaborators to append runtime metrics without upward coupling.</summary>
    internal interface IMetricsContributor
    {
        void ContributeMetrics(ref LandscapeMetrics metrics);
    }
}
