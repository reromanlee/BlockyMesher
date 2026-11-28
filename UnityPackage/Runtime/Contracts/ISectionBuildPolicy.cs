using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Zero-allocation gating policy injected by streaming orchestrators into section scheduling.</summary>
    internal interface ISectionBuildPolicy
    {
        bool CanBuildColumn(int2 columnPosition);
        bool ShouldBuildColliders(int2 columnPosition);
    }
}
