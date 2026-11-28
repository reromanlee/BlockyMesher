using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Serialization;

namespace reromanlee.BlockyMesher.Generation
{
    /// <summary>
    /// Layered 2D simplex heightmap step with surface, subsurface, stone, optional bedrock floor,
    /// and optional 3D simplex cave carving.
    /// </summary>
    [CreateAssetMenu(fileName = "NoiseTerrain", menuName = "BlockyMesher/Generation/Noise Terrain")]
    public sealed class NoiseTerrainStep : GenerationStep
    {
        [Header("Blocks")]
        [FormerlySerializedAs("surface")]
        public BlockDefinition surfaceBlock;

        [FormerlySerializedAs("subsurface")]
        public BlockDefinition subsurfaceBlock;

        [FormerlySerializedAs("subsurfaceDepth")]
        [Min(0)] public int subsurfaceDepthBlocks = 3;

        [FormerlySerializedAs("stone")]
        public BlockDefinition stoneBlock;

        [Tooltip("Optional floor block placed at y = 0.")]
        [FormerlySerializedAs("bedrock")]
        public BlockDefinition bedrockBlock;

        [Header("Shape")]
        [Tooltip("Average terrain elevation in blocks.")]
        [FormerlySerializedAs("baseHeight")]
        [Min(1)] public int baseHeightBlocks = 48;

        [Tooltip("Maximum hill deviation above and below baseHeightBlocks, in blocks.")]
        [FormerlySerializedAs("amplitude")]
        [Min(0)] public float amplitudeBlocks = 20f;

        [Tooltip("Primary horizontal feature wavelength, in blocks.")]
        [FormerlySerializedAs("scale")]
        [Min(1)] public float horizontalScaleBlocks = 96f;

        [Tooltip("Number of fractal noise octaves summed for terrain height.")]
        [FormerlySerializedAs("octaves")]
        [Range(1, 8)] public int octaveCount = 4;

        [Tooltip("Amplitude multiplier applied per successive octave.")]
        [Range(0, 1)] public float persistence = 0.5f;

        [Header("Caves")]
        [Tooltip("Carve 3D simplex caves underground; increases generation time relative to heightmap-only terrain.")]
        [FormerlySerializedAs("caves")]
        public bool hasCaves;

        [Tooltip("3D cave noise wavelength, in blocks.")]
        [FormerlySerializedAs("caveScale")]
        [Min(1)] public float caveScaleBlocks = 24f;

        [Tooltip("Simplex threshold above which blocks are carved to air; higher yields fewer caves.")]
        [Range(0, 1)] public float caveThreshold = 0.45f;

        [Tooltip("Minimum Y block coordinate at which caves may carve.")]
        [FormerlySerializedAs("caveFloor")]
        [Min(0)] public int caveFloorY = 4;

        public override JobHandle Schedule(ColumnContext column, NativeArray<ushort> blocks, JobHandle dependsOn)
        {
            return new NoiseTerrainJob
            {
                Column = column,
                SurfaceBlockId = ResolveBlockId(surfaceBlock),
                SubsurfaceBlockId = ResolveBlockId(subsurfaceBlock),
                SubsurfaceDepthBlocks = subsurfaceDepthBlocks,
                StoneBlockId = ResolveBlockId(stoneBlock),
                BedrockBlockId = ResolveBlockId(bedrockBlock),
                BaseHeightBlocks = baseHeightBlocks,
                AmplitudeBlocks = amplitudeBlocks,
                HorizontalScaleBlocks = horizontalScaleBlocks,
                OctaveCount = octaveCount,
                Persistence = persistence,
                HasCaves = hasCaves,
                CaveScaleBlocks = caveScaleBlocks,
                CaveThreshold = caveThreshold,
                CaveFloorY = caveFloorY,
                Blocks = blocks,
            }.Schedule(dependsOn);
        }

        private static ushort ResolveBlockId(BlockDefinition block)
        {
            return block != null ? (ushort)block.id : (ushort)0;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    internal struct NoiseTerrainJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.NoiseTerrain");

        public ColumnContext Column;
        public ushort SurfaceBlockId;
        public ushort SubsurfaceBlockId;
        public int SubsurfaceDepthBlocks;
        public ushort StoneBlockId;
        public ushort BedrockBlockId;
        public int BaseHeightBlocks;
        public float AmplitudeBlocks;
        public float HorizontalScaleBlocks;
        public int OctaveCount;
        public float Persistence;
        public bool HasCaves;
        public float CaveScaleBlocks;
        public float CaveThreshold;
        public int CaveFloorY;

        public NativeArray<ushort> Blocks;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();
            if (Column.HeightBlocks <= 0)
            {
                return;
            }

            uint seedHash = math.hash(new uint2(Column.Seed, 0x9E3779B9u));
            float2 hillOffset = new float2(seedHash & 0xFFFFu, seedHash >> 16) * 0.37f;
            float3 caveOffset = new float3(seedHash >> 16, seedHash & 0xFFFFu, (seedHash >> 8) & 0xFFFFu) * 0.29f;

            int3 columnOrigin = Column.Origin;
            int maximumY = Column.HeightBlocks - 1;
            int minimumSurfaceY = math.min(1, maximumY);
            float effectiveHorizontalScale = math.max(1e-4f, HorizontalScaleBlocks);
            float effectiveCaveScale = math.max(1e-4f, CaveScaleBlocks);

            for (int localZ = 0; localZ < SectionGrid.Size; localZ++)
            {
                for (int localX = 0; localX < SectionGrid.Size; localX++)
                {
                    float2 horizontalPosition = new float2(columnOrigin.x + localX, columnOrigin.z + localZ);
                    float hillSample = SampleHillHeight(horizontalPosition / effectiveHorizontalScale + hillOffset);
                    int surfaceY = (int)math.round(BaseHeightBlocks + AmplitudeBlocks * hillSample);
                    surfaceY = math.clamp(surfaceY, minimumSurfaceY, maximumY);

                    for (int localY = 0; localY <= surfaceY; localY++)
                    {
                        ushort blockId;
                        if (localY == surfaceY)
                        {
                            blockId = SurfaceBlockId;
                        }
                        else if (localY > surfaceY - SubsurfaceDepthBlocks)
                        {
                            blockId = SubsurfaceBlockId;
                        }
                        else
                        {
                            blockId = StoneBlockId;
                        }

                        if (HasCaves && localY >= CaveFloorY)
                        {
                            float3 caveSamplePosition = new float3(horizontalPosition.x, localY * 1.6f, horizontalPosition.y) / effectiveCaveScale + caveOffset;
                            if (IsCaveAt(caveSamplePosition))
                            {
                                blockId = 0;
                            }
                        }

                        if (localY == 0 && BedrockBlockId != 0)
                        {
                            blockId = BedrockBlockId;
                        }

                        Blocks[ColumnContext.Index(localX, localY, localZ)] = blockId;
                    }
                }
            }
        }

        /// <summary>Sums fractal simplex octaves normalized to [-1, 1].</summary>
        private float SampleHillHeight(float2 samplePosition)
        {
            float noiseSum = 0f;
            float octaveWeight = 1f;
            float totalWeight = 0f;
            float frequency = 1f;
            int effectiveOctaveCount = math.max(1, OctaveCount);

            for (int octaveIndex = 0; octaveIndex < effectiveOctaveCount; octaveIndex++)
            {
                noiseSum += noise.snoise(samplePosition * frequency) * octaveWeight;
                totalWeight += octaveWeight;
                octaveWeight *= Persistence;
                frequency *= 2f;
            }

            return noiseSum / totalWeight;
        }

        private bool IsCaveAt(float3 samplePosition)
        {
            return noise.snoise(samplePosition) > CaveThreshold;
        }
    }
}
