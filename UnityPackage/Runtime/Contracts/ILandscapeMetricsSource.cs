namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Read-only metrics provider consumed by diagnostic overlays and Editor tools.</summary>
    public interface ILandscapeMetricsSource
    {
        bool IsReady { get; }
        LandscapeMetrics GetMetrics();
    }
}
