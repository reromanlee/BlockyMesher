using System;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace reromanlee.BlockyMesher.Generation
{
    /// <summary>Seed and ordered <see cref="GenerationStep"/> pipeline producing column terrain.</summary>
    [CreateAssetMenu(fileName = "TerrainGenerator", menuName = "BlockyMesher/Terrain Generator")]
    public sealed class TerrainGenerator : ScriptableObject
    {
        [Tooltip("Seed controlling deterministic terrain output.")]
        public uint seed = 1;

        [Tooltip("Steps executed in order per column; later steps observe earlier writes.")]
        public GenerationStep[] steps = Array.Empty<GenerationStep>();

        /// <summary>Schedules every non-null step sequentially for one column.</summary>
        public JobHandle Schedule(ColumnContext column, NativeArray<ushort> blocks, JobHandle dependsOn = default)
        {
            column.Seed = seed;
            JobHandle handle = dependsOn;
            if (steps == null)
            {
                return handle;
            }

            for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
            {
                GenerationStep step = steps[stepIndex];
                if (step != null)
                {
                    handle = step.Schedule(column, blocks, handle);
                }
            }

            return handle;
        }
    }
}
