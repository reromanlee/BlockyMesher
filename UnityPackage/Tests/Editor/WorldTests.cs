using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Storage;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    public class WorldTests
    {
        private const int WorldHeightBlocks = 64;

        private TestBlocks _blocks;
        private NoiseTerrainStep _terrain;
        private TerrainGenerator _generator;
        private GameObject _world;
        private GameObject _player;
        private Landscape _landscape;
        private LandscapeStreamer _streamer;

        [SetUp]
        public void SetUp()
        {
            _blocks = new TestBlocks();
            _terrain = _blocks.Create<NoiseTerrainStep>();
            _terrain.surfaceBlock = _blocks.Registry.blocks.First(block => block.id == Dirt);
            _terrain.subsurfaceBlock = _terrain.surfaceBlock;
            _terrain.stoneBlock = _blocks.Registry.blocks.First(block => block.id == Stone);
            _terrain.baseHeightBlocks = 24;
            _terrain.amplitudeBlocks = 6f;

            _generator = _blocks.Create<TerrainGenerator>();
            _generator.steps = new GenerationStep[] { _terrain };
            _generator.seed = 7;

            _world = new GameObject("World");
            _landscape = _world.AddComponent<Landscape>();
            _landscape.Registry = _blocks.Registry;
            _landscape.SectionsPerColumn = WorldHeightBlocks / SectionGrid.Size;
            _landscape.IsSolidBelowWorld = true;

            _streamer = _world.AddComponent<LandscapeStreamer>();
            _streamer.Generator = _generator;
            _streamer.ViewRadiusColumns = 2;

            _player = new GameObject("Player");
            _player.transform.position = new Vector3(8f, 40f, 8f);
            _streamer.FocusPoints.Add(_player.transform);
            _streamer.Attach();
        }

        [TearDown]
        public void TearDown()
        {
            _streamer.Detach();
            UnityEngine.Object.DestroyImmediate(_world);
            UnityEngine.Object.DestroyImmediate(_player);
            _blocks.Dispose();
        }

        private ushort[] Generate(int2 column, uint seed)
        {
            _generator.seed = seed;
            using (var buffer = new NativeArray<ushort>(WorldHeightBlocks * SectionGrid.Area, Allocator.TempJob))
            {
                JobHandle cleared = new ClearBlocksJob { Blocks = buffer }.Schedule();
                _generator.Schedule(new ColumnContext { Position = column, HeightBlocks = WorldHeightBlocks }, buffer, cleared).Complete();
                return buffer.ToArray();
            }
        }

        [Test]
        public void GenerationIsDeterministic()
        {
            CollectionAssert.AreEqual(Generate(new int2(3, -5), 7), Generate(new int2(3, -5), 7));
            CollectionAssert.AreNotEqual(Generate(new int2(3, -5), 7), Generate(new int2(3, -5), 8));
            CollectionAssert.AreNotEqual(Generate(new int2(3, -5), 7), Generate(new int2(4, -5), 7));
        }

        [Test]
        public void TerrainIsLayeredUnderOpenSky()
        {
            _terrain.subsurfaceBlock = _blocks.Registry.blocks.First(block => block.id == Leaves);
            ushort[] column = Generate(new int2(0, 0), 7);
            for (int z = 0; z < 16; z += 5)
            {
                for (int x = 0; x < 16; x += 5)
                {
                    int top = WorldHeightBlocks - 1;
                    while (column[ColumnContext.Index(x, top, z)] == Air)
                    {
                        top--;
                    }
                    Assert.That(top, Is.InRange(24 - 6, 24 + 6));
                    Assert.AreEqual(Dirt, column[ColumnContext.Index(x, top, z)]);
                    Assert.AreEqual(Leaves, column[ColumnContext.Index(x, top - 1, z)]);
                    Assert.AreEqual(Stone, column[ColumnContext.Index(x, top - 5, z)]);
                }
            }
        }

        [Test]
        public void ColumnSummaryFindsUniformSectionsAndTheSky()
        {
            ushort[] generated = Generate(new int2(1, 1), 7);
            using (var blocksArray = new NativeArray<ushort>(generated, Allocator.TempJob))
            using (var uniformIds = new NativeArray<int>(WorldHeightBlocks / SectionGrid.Size, Allocator.TempJob))
            using (var skyStart = new NativeArray<ushort>(SectionGrid.Area, Allocator.TempJob))
            {
                new ColumnSummaryJob
                {
                    Blocks = blocksArray,
                    BlockDescriptors = _blocks.Table.Blocks,
                    SectionCount = WorldHeightBlocks / SectionGrid.Size,
                    UniformIds = uniformIds,
                    SkyStartY = skyStart,
                }.Schedule().Complete();

                Assert.AreEqual(Air, uniformIds[3]);
                Assert.AreEqual(-1, uniformIds[1]);
                int top = WorldHeightBlocks - 1;
                while (generated[ColumnContext.Index(0, top, 0)] == Air)
                {
                    top--;
                }
                Assert.AreEqual(top + 1, skyStart[0]);
            }
        }

        [Test]
        public void StreamingLoadsTheColumnsAroundThePlayer()
        {
            _streamer.LoadEverything();
            int expected = 0;
            for (int z = -6; z <= 6; z++)
            {
                for (int x = -6; x <= 6; x++)
                {
                    if (math.distance(new float2(x + 0.5f, z + 0.5f), new float2(0.5f, 0.5f)) <= 2f + 1.5f)
                    {
                        expected++;
                    }
                }
            }
            Assert.AreEqual(expected, _streamer.LoadedColumnCount);

            foreach (SectionPresenter section in _landscape.Scheduler.Objects)
            {
                Assert.LessOrEqual(math.distance((float2)section.Position.xz + 0.5f, new float2(0.5f, 0.5f)), 2f);
            }
            Assert.Greater(_landscape.Scheduler.Objects.Count, 0);
        }

        [Test]
        public void SteadyStateStreamingTickAllocatesZeroManagedBytes()
        {
            _streamer.LoadEverything();
            // Warm up tick state once everything is loaded.
            _streamer.Tick();
            _landscape.Scheduler.Update();
            _landscape.Scheduler.LateUpdate();

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < 10; frame++)
            {
                _streamer.Tick();
                _landscape.Scheduler.Update();
                _landscape.Scheduler.LateUpdate();
            }
            long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Assert.AreEqual(0L, allocatedBytes, "steady-state tick and scheduler update must allocate 0 B on the managed heap");
        }

        [Test]
        public void TerrainKeepsUpWithAMovingPlayer()
        {
            _streamer.LoadEverything();
            for (int step = 1; step <= 8; step++)
            {
                _player.transform.position = new Vector3(8f + step * 8f, 40f, 8f);
                _streamer.LoadEverything();
            }

            var shown = new HashSet<int2>(_landscape.Scheduler.Objects.Select(section => section.Position.xz));
            var columns = new List<int2>();
            for (int z = -6; z <= 6; z++)
            {
                for (int x = -2; x <= 10; x++)
                {
                    columns.Add(new int2(x, z));
                }
            }
            float Distance(int2 column) => math.distance(((float2)column + 0.5f) * SectionGrid.Size, new float2(72f, 8f)) / SectionGrid.Size;

            foreach (int2 column in columns.Where(column => Distance(column) <= 2f))
            {
                Assert.IsTrue(shown.Contains(column), $"column {column} is in view but shows nothing");
            }
            foreach (int2 column in columns.Where(column => Distance(column) > 2.5f))
            {
                Assert.IsFalse(shown.Contains(column), $"column {column} is out of view but still shows");
            }
        }

        [Test]
        public void TheLandscapeCanShutDownWhileColumnsAreGenerating()
        {
            _streamer.Tick();
            Assume.That(_streamer.GeneratingCount, Is.GreaterThan(0), "needs worker threads to have jobs in flight");
            _landscape.enabled = false;
            Assert.AreEqual(0, _streamer.GeneratingCount);

            _landscape.enabled = true;
            _streamer.LoadEverything();
            Assert.Greater(_streamer.LoadedColumnCount, 0);
        }

        [Test]
        public void EditsSurviveLeavingAndComingBack()
        {
            _streamer.LoadEverything();
            var edited = new Vector3Int(3, 50, 3);
            Assert.IsTrue(_landscape.SetBlock(edited, Glass));

            _player.transform.position = new Vector3(2000f, 40f, 8f);
            _streamer.LoadEverything();
            Assert.IsFalse(_streamer.IsLoaded(new Vector3(3f, 0f, 3f)));
            Assert.AreEqual(Air, _landscape.GetBlock(edited));

            _player.transform.position = new Vector3(8f, 40f, 8f);
            _streamer.LoadEverything();
            Assert.AreEqual(Glass, _landscape.GetBlock(edited));
        }

        [Test]
        public void EditsOutsideLoadedColumnsAreIgnored()
        {
            _streamer.LoadEverything();
            Assert.IsFalse(_landscape.SetBlock(new Vector3Int(5000, 30, 0), Stone));
        }

        [Test]
        public void ReshapedSectionsAreKeptAsCompressedCopies()
        {
            _streamer.LoadEverything();
            _landscape.Fill(new BoundsInt(0, 16, 0, 16, 16, 16), Glass);
            _landscape.SetBlock(new Vector3Int(20, 40, 3), Stone);

            _player.transform.position = new Vector3(2000f, 40f, 8f);
            _streamer.LoadEverything();
            Assert.IsTrue(_streamer.EditJournal.IsKeptAsCopy(new int3(0, 1, 0)));
            Assert.IsFalse(_streamer.EditJournal.IsKeptAsCopy(new int3(1, 2, 0)));
            Assert.Less(_streamer.EditBytes, 1024);
        }

        [Test]
        public void SavedEditsLoadBackAndCorruptLoadPreservesExistingEdits()
        {
            _streamer.LoadEverything();
            var edited = new Vector3Int(4, 45, 4);
            _landscape.SetBlock(edited, RedLamp);
            _landscape.Fill(new BoundsInt(-8, 40, -8, 3, 3, 3), Glass);
            byte[] saved = _streamer.SaveEdits();

            _streamer.ClearEdits();
            _streamer.LoadEverything();
            Assert.AreEqual(Air, _landscape.GetBlock(edited));

            _streamer.LoadEdits(saved);
            _streamer.LoadEverything();
            Assert.AreEqual(RedLamp, _landscape.GetBlock(edited));
            Assert.AreEqual(Glass, _landscape.GetBlock(new Vector3Int(-7, 41, -7)));

            byte[] corrupt = (byte[])saved.Clone();
            corrupt[corrupt.Length - 1] ^= 0x55;
            Assert.Throws<InvalidDataException>(() => _streamer.LoadEdits(corrupt));
            Assert.AreEqual(RedLamp, _landscape.GetBlock(edited));
        }

        [Test]
        public void CollidersOnlyNearThePlayer()
        {
            _landscape.ColliderMode = ColliderMode.Boxes;
            _streamer.PhysicsRadiusColumns = 0;
            _streamer.LoadEverything();
            foreach (SectionPresenter section in _landscape.Scheduler.Objects)
            {
                bool hasColliders = section.GameObject.GetComponents<BoxCollider>().Any(box => box.enabled);
                Assert.AreEqual(section.Position.x == 0 && section.Position.z == 0, hasColliders, $"section {section.Position}");
            }
        }

        [Test]
        public void ColumnLoadedAndColumnUnloadingEventsFireAroundStreaming()
        {
            var loaded = new HashSet<Vector2Int>();
            var unloaded = new HashSet<Vector2Int>();
            _streamer.ColumnLoaded += column => loaded.Add(column);
            _streamer.ColumnUnloading += column =>
            {
                Assert.IsTrue(_landscape.Storage.TryGetColumn(new int2(column.x, column.y), out _), "column must remain readable during ColumnUnloading");
                unloaded.Add(column);
            };

            _streamer.LoadEverything();
            Assert.Greater(loaded.Count, 0);
            Assert.IsTrue(loaded.Contains(Vector2Int.zero));

            _player.transform.position = new Vector3(2000f, 40f, 8f);
            _streamer.LoadEverything();
            Assert.IsTrue(unloaded.Contains(Vector2Int.zero));
        }
    }
}
