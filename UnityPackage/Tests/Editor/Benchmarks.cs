using System;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Storage;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Opt-in Editor CPU and memory benchmarks reporting section builds, column generation, and streaming footprint.</summary>
    [Explicit, Category("Benchmark")]
    public class Benchmarks
    {
        private const int Runs = 100;

        [Test]
        public void SectionBuilds()
        {
            var report = new StringBuilder("Section build, milliseconds per section (64 KB copy + Burst jobs + mesh upload)\n");
            report.AppendLine("| Section | Greedy verts | Non-greedy verts | Burst 1-thread (ms) | Burst all workers (ms) | Without Burst (ms) |");
            report.AppendLine("| --- | --- | --- | --- | --- | --- |");

            string[] scenarios = { "Hills surface", "Caves", "Colored lamps", "Checkerboard (worst case)" };
            for (int scenarioIndex = 0; scenarioIndex < scenarios.Length; scenarioIndex++)
            {
                string name = scenarios[scenarioIndex];
                using (var world = new BuildHarness(4))
                {
                    int sectionY = PopulateScenario(world, name);
                    world.Settings.IsGreedyMeshingEnabled = false;
                    world.Run(int2.zero, sectionY);
                    int nonGreedyVerts = world.VertexCount;

                    world.Settings.IsGreedyMeshingEnabled = true;
                    world.Run(int2.zero, sectionY);
                    int greedyVerts = world.VertexCount;

                    double single = Measure(world, sectionY, parallel: false);
                    double parallel = Measure(world, sectionY, parallel: true);
                    bool wasBurstEnabled = BurstCompiler.Options.EnableBurstCompilation;
                    BurstCompiler.Options.EnableBurstCompilation = false;
                    double managed;
                    try
                    {
                        managed = Measure(world, sectionY, parallel: false, runs: 10);
                    }
                    finally
                    {
                        BurstCompiler.Options.EnableBurstCompilation = wasBurstEnabled;
                    }
                    report.AppendLine($"| {name} | {greedyVerts} | {nonGreedyVerts} | {single:0.000} | {parallel:0.000} | {managed:0.00} |");
                }
            }
            report.AppendLine($"Worker threads: {JobsUtility.JobWorkerCount}. SectionBuild native buffer: {SectionBuild.MemoryBytes} bytes.");
            Debug.Log(report.ToString());
        }

        [Test]
        public void ColumnGeneration()
        {
            using (var blocks = new TestBlocks())
            {
                NoiseTerrainStep terrain = blocks.Create<NoiseTerrainStep>();
                terrain.surfaceBlock = blocks.Registry.blocks[Dirt - 1];
                terrain.subsurfaceBlock = terrain.surfaceBlock;
                terrain.stoneBlock = blocks.Registry.blocks[Stone - 1];
                TerrainGenerator generator = blocks.Create<TerrainGenerator>();
                generator.steps = new GenerationStep[] { terrain };

                var report = new StringBuilder("Column generation, 16 x 256 x 16 blocks, milliseconds per column (Burst, 1-thread)\n");
                using (var column = new NativeArray<ushort>(256 * SectionGrid.Area, Allocator.Persistent))
                using (var uniformIds = new NativeArray<int>(16, Allocator.Persistent))
                using (var skyStart = new NativeArray<ushort>(SectionGrid.Area, Allocator.Persistent))
                {
                    bool[] caveModes = { false, true };
                    for (int modeIndex = 0; modeIndex < caveModes.Length; modeIndex++)
                    {
                        bool hasCaves = caveModes[modeIndex];
                        terrain.hasCaves = hasCaves;
                        double Run(int index)
                        {
                            long start = Stopwatch.GetTimestamp();
                            var context = new ColumnContext { Position = new int2(index, index * 7), HeightBlocks = 256 };
                            JobHandle cleared = new ClearBlocksJob { Blocks = column }.Schedule();
                            JobHandle generated = generator.Schedule(context, column, cleared);
                            new ColumnSummaryJob
                            {
                                Blocks = column,
                                BlockDescriptors = blocks.Table.Blocks,
                                SectionCount = 16,
                                UniformIds = uniformIds,
                                SkyStartY = skyStart,
                            }.Schedule(generated).Complete();
                            return MillisecondsSince(start);
                        }
                        for (int warmup = 0; warmup < 5; warmup++)
                        {
                            Run(-1 - warmup);
                        }
                        double total = 0.0;
                        for (int runIndex = 0; runIndex < Runs; runIndex++)
                        {
                            total += Run(runIndex);
                        }
                        report.AppendLine($"- {(hasCaves ? "With caves" : "Hills only")}: {total / Runs:0.000} ms");
                    }
                }
                Debug.Log(report.ToString());
            }
        }

        [Test]
        public void MemoryAtViewRadius8()
        {
            using (var blocks = new TestBlocks())
            {
                NoiseTerrainStep terrain = blocks.Create<NoiseTerrainStep>();
                terrain.surfaceBlock = blocks.Registry.blocks[Dirt - 1];
                terrain.subsurfaceBlock = terrain.surfaceBlock;
                terrain.stoneBlock = blocks.Registry.blocks[Stone - 1];
                terrain.baseHeightBlocks = 64;
                terrain.amplitudeBlocks = 24f;
                TerrainGenerator generator = blocks.Create<TerrainGenerator>();
                generator.steps = new GenerationStep[] { terrain };

                var world = new GameObject("World");
                var player = new GameObject("Player");
                try
                {
                    Landscape landscape = world.AddComponent<Landscape>();
                    landscape.Registry = blocks.Registry;
                    landscape.IsSolidBelowWorld = true;
                    LandscapeStreamer streamer = world.AddComponent<LandscapeStreamer>();
                    streamer.Generator = generator;
                    streamer.ViewRadiusColumns = 8;
                    player.transform.position = new Vector3(8f, 100f, 8f);
                    streamer.FocusPoints.Add(player.transform);
                    streamer.Attach();

                    long start = Stopwatch.GetTimestamp();
                    streamer.LoadEverything();
                    double milliseconds = MillisecondsSince(start);
                    LandscapeMetrics metrics = landscape.GetMetrics();
                    streamer.Detach();
                    Debug.Log($"View radius 8, 256 blocks tall, hills without caves: streamed in {milliseconds:0} ms with {JobsUtility.JobWorkerCount} worker threads\n{metrics}");
                }
                finally
                {
                    Object.DestroyImmediate(world);
                    Object.DestroyImmediate(player);
                }
            }
        }

        private static int PopulateScenario(BuildHarness world, string name)
        {
            switch (name)
            {
                case "Hills surface":
                    for (int z = -8; z < 24; z++)
                    {
                        for (int x = -8; x < 24; x++)
                        {
                            int top = 20 + (int)math.round(6f * math.sin(x * 0.4f) * math.cos(z * 0.3f));
                            world.Fill(new int3(x, 0, z), new int3(x + 1, top - 3, z + 1), Stone);
                            world.Fill(new int3(x, top - 3, z), new int3(x + 1, top + 1, z + 1), Dirt);
                        }
                    }
                    return 1;
                case "Caves":
                    world.Fill(new int3(-8, 0, -8), new int3(24, 48, 24), Stone);
                    for (int y = 8; y < 40; y++)
                    {
                        for (int z = -8; z < 24; z++)
                        {
                            for (int x = -8; x < 24; x++)
                            {
                                if (noise.snoise(new float3(x, y * 1.6f, z) / 12f) > 0.3f)
                                {
                                    world.Set(x, y, z, Air);
                                }
                            }
                        }
                    }
                    return 1;
                case "Colored lamps":
                    world.Fill(new int3(-8, 0, -8), new int3(24, 32, 24), Stone);
                    world.Fill(new int3(-4, 4, -4), new int3(20, 28, 20), Air);
                    for (int index = 0; index < 12; index++)
                    {
                        world.Set(index * 5 % 16, 6 + index, index * 3 % 16, (ushort)(index % 2 == 0 ? RedLamp : BlueLamp));
                    }
                    return 1;
                default:
                    for (int y = 16; y < 32; y++)
                    {
                        for (int z = 0; z < 16; z++)
                        {
                            for (int x = 0; x < 16; x++)
                            {
                                if (((x + y + z) & 1) == 0)
                                {
                                    world.Set(x, y, z, Stone);
                                }
                            }
                        }
                    }
                    return 1;
            }
        }

        private static double Measure(BuildHarness world, int sectionY, bool parallel, int runs = Runs)
        {
            int batch = parallel ? Math.Max(1, JobsUtility.JobWorkerCount) : 1;
            var builds = new SectionBuild[batch];
            var meshes = new Mesh[batch];
            for (int index = 0; index < batch; index++)
            {
                builds[index] = new SectionBuild();
                meshes[index] = new Mesh();
            }
            try
            {
                double RunBatch()
                {
                    long start = Stopwatch.GetTimestamp();
                    for (int index = 0; index < batch; index++)
                    {
                        world.Storage.CopyNeighborhood(
                            int2.zero,
                            sectionY,
                            world.Settings.IsSolidBelowWorld,
                            builds[index].NeighborhoodBlocks,
                            builds[index].NeighborhoodBoxSkyStart);
                        builds[index].Schedule(
                            int2.zero,
                            sectionY,
                            world.Blocks.Table.Blocks,
                            world.Blocks.Table.FaceTextureLayers,
                            world.Blocks.Table.LightPalette,
                            world.Settings);
                    }
                    JobHandle.ScheduleBatchedJobs();
                    for (int index = 0; index < batch; index++)
                    {
                        builds[index].Apply(meshes[index]);
                        meshes[index].UploadMeshData(true);
                    }
                    return MillisecondsSince(start);
                }

                for (int warmup = 0; warmup < 3; warmup++)
                {
                    RunBatch();
                }
                double total = 0.0;
                for (int runIndex = 0; runIndex < runs; runIndex++)
                {
                    total += RunBatch();
                }
                return total / (runs * batch);
            }
            finally
            {
                for (int index = 0; index < batch; index++)
                {
                    builds[index].Dispose();
                    Object.DestroyImmediate(meshes[index]);
                }
            }
        }

        private static double MillisecondsSince(long timestamp) => (Stopwatch.GetTimestamp() - timestamp) * 1000.0 / Stopwatch.Frequency;
    }
}
