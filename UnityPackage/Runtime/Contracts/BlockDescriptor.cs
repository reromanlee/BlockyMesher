namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Blittable 4-byte block specification consumed by Burst lighting, meshing, and summary jobs.</summary>
    internal struct BlockDescriptor
    {
        public static BlockDescriptor Air => new BlockDescriptor { Flags = BlockFlags.AllowsLight };

        public BlockFlags Flags;
        public RenderPass Pass;
        public byte EmissionLevel;
        public byte LightColorIndex;

        public bool HasFlag(BlockFlags flag) => (Flags & flag) != 0;
    }
}
