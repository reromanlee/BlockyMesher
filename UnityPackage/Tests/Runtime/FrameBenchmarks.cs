using System.Collections;
using System.Text;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.TestTools;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Opt-in Play Mode frame-budget benchmark comparing multi-worker vs single-threaded WebGL streaming.</summary>
    [Explicit, Category("Benchmark")]
    public class FrameBenchmarks
    {
        private const float BudgetMilliseconds = 4f;

        [UnityTest]
        public IEnumerator StreamingFrameCost()
        {
            yield return Stream(new BenchmarkResult(), 1);

            var report = new StringBuilder($"Streaming in Play Mode: view radius 6, 256 blocks tall, {BudgetMilliseconds} ms budget, flying at 20 blocks/s\n");
            int workerCount = JobsUtility.JobWorkerCount;
            try
            {
                int[] configurations = { workerCount, 0 };
                for (int index = 0; index < configurations.Length; index++)
                {
                    int threads = configurations[index];
                    JobsUtility.JobWorkerCount = threads;
                    var result = new BenchmarkResult();
                    yield return Stream(result, 6);
                    report.AppendLine($"- {(threads == 0 ? "No worker threads (WebGL single-threaded)" : $"{threads} worker threads")}:");
                    report.AppendLine($"  first view in {result.LoadFrames} frames ({result.LoadSeconds:0.00} s), peak {result.LoadPeakMilliseconds:0.00} ms");
                    report.AppendLine($"  flying: {result.FlightAverageMilliseconds:0.00} ms/frame average, peak {result.FlightPeakMilliseconds:0.00} ms");
                }
            }
            finally
            {
                JobsUtility.JobWorkerCount = workerCount;
            }
            Debug.Log(report.ToString());
        }

        private sealed class BenchmarkResult
        {
            public int LoadFrames;
            public float LoadSeconds;
            public float LoadPeakMilliseconds;
            public float FlightAverageMilliseconds;
            public float FlightPeakMilliseconds;
        }

        private static IEnumerator Stream(BenchmarkResult result, int viewRadius)
        {
            BlockDefinition dirt = CreateBlock("Dirt", 1);
            BlockDefinition stone = CreateBlock("Stone", 2);
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.blocks = new[] { dirt, stone };

            NoiseTerrainStep terrain = ScriptableObject.CreateInstance<NoiseTerrainStep>();
            terrain.surfaceBlock = dirt;
            terrain.subsurfaceBlock = dirt;
            terrain.stoneBlock = stone;
            terrain.baseHeightBlocks = 64;
            terrain.amplitudeBlocks = 24f;

            TerrainGenerator generator = ScriptableObject.CreateInstance<TerrainGenerator>();
            generator.steps = new GenerationStep[] { terrain };

            var player = new GameObject("Player");
            player.transform.position = new Vector3(8f, 110f, 8f);
            var world = new GameObject("World");
            world.SetActive(false);

            Landscape landscape = world.AddComponent<Landscape>();
            landscape.Registry = registry;
            landscape.IsSolidBelowWorld = true;
            landscape.FrameBudgetMilliseconds = BudgetMilliseconds;

            LandscapeStreamer streamer = world.AddComponent<LandscapeStreamer>();
            streamer.Generator = generator;
            streamer.ViewRadiusColumns = viewRadius;
            streamer.FocusPoints.Add(player.transform);
            world.SetActive(true);

            float startSeconds = Time.realtimeSinceStartup;
            while (!IsAllLoaded(landscape, viewRadius) && result.LoadFrames < 5000)
            {
                yield return null;
                result.LoadFrames++;
                result.LoadPeakMilliseconds = Mathf.Max(result.LoadPeakMilliseconds, landscape.Clock.LastFrameMilliseconds);
            }
            result.LoadSeconds = Time.realtimeSinceStartup - startSeconds;

            float sumMilliseconds = 0f;
            int frames = 0;
            float flightStartSeconds = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - flightStartSeconds < 4f)
            {
                player.transform.position += new Vector3(20f * Time.unscaledDeltaTime, 0f, 0f);
                yield return null;
                float frameMilliseconds = landscape.Clock.LastFrameMilliseconds;
                result.FlightPeakMilliseconds = Mathf.Max(result.FlightPeakMilliseconds, frameMilliseconds);
                sumMilliseconds += frameMilliseconds;
                frames++;
            }
            result.FlightAverageMilliseconds = frames > 0 ? sumMilliseconds / frames : 0f;

            Object.Destroy(world);
            Object.Destroy(player);
            Object[] assets = { dirt, stone, registry, terrain, generator };
            for (int index = 0; index < assets.Length; index++)
            {
                Object.Destroy(assets[index]);
            }
            yield return null;
        }

        private static bool IsAllLoaded(Landscape landscape, int viewRadius)
        {
            LandscapeMetrics metrics = landscape.GetMetrics();
            return metrics.ColumnCount >= 3.14f * viewRadius * viewRadius
                && metrics.QueuedSectionCount == 0
                && metrics.BuildingSectionCount == 0
                && metrics.GeneratingColumnCount == 0;
        }

        private static BlockDefinition CreateBlock(string name, int id)
        {
            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.name = name;
            block.id = id;
            return block;
        }
    }
}
