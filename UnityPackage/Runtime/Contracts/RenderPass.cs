namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Render pass bucket per block; each section mesh emits one submesh per active pass.</summary>
    public enum RenderPass : byte
    {
        /// <summary>Solid geometry: occludes touching faces, casts ambient occlusion, and blocks light.</summary>
        Opaque = 0,

        /// <summary>Alpha-tested geometry clipped per fragment, such as leaves or glass frames.</summary>
        Cutout = 1,

        /// <summary>Alpha-blended geometry rendered last without depth write, such as water or stained glass.</summary>
        Transparent = 2,

        /// <summary>Meshless grid occupancy: emits zero section faces while preserving lighting, collision, raycast, and storage.</summary>
        None = 3,
    }
}
