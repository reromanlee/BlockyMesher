using Unity.Collections;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>
    /// Block storage for a single 16x16x16 section. Uniform sections store only UniformId with no
    /// native allocation; mixed sections allocate a 4096-element NativeArray of block IDs.
    /// </summary>
    internal struct SectionBlocks
    {
        public ushort UniformId;
        public NativeArray<ushort> Blocks;

        public bool IsUniform => !Blocks.IsCreated;

        public ushort this[int blockIndex] => IsUniform ? UniformId : Blocks[blockIndex];
    }
}
