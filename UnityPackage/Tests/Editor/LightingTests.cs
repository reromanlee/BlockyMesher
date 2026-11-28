using System.Collections.Generic;
using NUnit.Framework;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Rendering;
using Unity.Mathematics;
using UnityEngine;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    public class LightingTests
    {
        private BuildHarness _world;

        [SetUp]
        public void SetUp()
        {
            _world = new BuildHarness();
        }

        [TearDown]
        public void TearDown()
        {
            _world.Dispose();
        }

        [Test]
        public void OpenSkyIsFullyLit()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
            _world.Run();
            Assert.AreEqual(LightJob.MaxLevel, _world.SkyAt(5, 1, 5));
            Assert.AreEqual(LightJob.MaxLevel, _world.SkyAt(5, 15, 5));
        }

        [Test]
        public void ASealedRoomStaysDark()
        {
            _world.Fill(new int3(2, 2, 2), new int3(9, 9, 9), Stone);
            _world.Fill(new int3(3, 3, 3), new int3(8, 8, 8), Air);
            _world.Run();
            Assert.AreEqual(0, _world.SkyAt(5, 5, 5));
        }

        [Test]
        public void LightFadesOneLevelPerBlockDownATunnel()
        {
            _world.Fill(new int3(0, 4, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(0, 5, 5), new int3(12, 6, 6), Air);
            _world.Run();
            Assert.AreEqual(7, _world.SkyAt(-1, 5, 5));
            for (int x = 0; x < 7; x++)
            {
                Assert.AreEqual(6 - x, _world.SkyAt(x, 5, 5), $"x = {x}");
            }
            Assert.AreEqual(0, _world.SkyAt(8, 5, 5));
        }

        [Test]
        public void SolidBlocksReceiveLightButDoNotPassItOn()
        {
            _world.Fill(new int3(0, 4, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(0, 5, 5), new int3(12, 6, 6), Air);
            _world.Run();
            Assert.AreEqual(4, _world.SkyAt(1, 6, 5));
            Assert.AreEqual(0, _world.SkyAt(1, 7, 5));
        }

        [Test]
        public void CappingAShaftDarkensIt()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(5, 1, 5), new int3(6, 10, 6), Air);
            _world.Run();
            Assert.AreEqual(7, _world.SkyAt(5, 1, 5));

            _world.Set(5, 9, 5, Stone);
            _world.Run();
            Assert.AreEqual(0, _world.SkyAt(5, 1, 5));
        }

        [Test]
        public void GlassLetsSkylightThroughButLeavesDoNot()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(5, 1, 5), new int3(6, 10, 6), Air);
            _world.Fill(new int3(9, 1, 9), new int3(10, 10, 10), Air);
            _world.Set(5, 9, 5, Glass);
            _world.Set(9, 9, 9, Leaves);
            _world.Run();
            Assert.AreEqual(7, _world.SkyAt(5, 1, 5));
            Assert.AreEqual(0, _world.SkyAt(9, 1, 9));
        }

        [Test]
        public void BlockLightCarriesItsColorAndTheBrightestWins()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 8, 16), Stone);
            _world.Fill(new int3(1, 1, 1), new int3(15, 7, 15), Air);
            _world.Set(1, 3, 3, RedLamp);
            _world.Set(14, 3, 3, BlueLamp);
            _world.Run();

            int red = _world.Blocks.Table[RedLamp].LightColorIndex;
            int blue = _world.Blocks.Table[BlueLamp].LightColorIndex;
            Assert.AreEqual(6, _world.BlockLightAt(2, 3, 3));
            Assert.AreEqual(red, _world.LightColorAt(2, 3, 3));
            Assert.AreEqual(4, _world.BlockLightAt(13, 3, 3));
            Assert.AreEqual(blue, _world.LightColorAt(13, 3, 3));
            Assert.AreEqual(2, _world.BlockLightAt(6, 3, 3));
            Assert.AreEqual(red, _world.LightColorAt(6, 3, 3));
            Assert.AreEqual(0, _world.SkyAt(7, 3, 3));
        }

        [Test]
        public void FacesSharingACornerLightItAlikeWhereColorsMeet()
        {
            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
            _world.Set(3, 1, 8, RedLamp);
            _world.Set(10, 1, 8, BlueLamp);
            _world.Run();
            Assert.AreEqual(3, _world.BlockLightAt(7, 1, 8));
            Assert.AreEqual(3, _world.BlockLightAt(8, 1, 8));

            var corners = new Dictionary<int3, Color32>();
            foreach (SectionVertex[] face in _world.FacesAt(vertex => vertex.Y == 1))
            {
                for (int index = 0; index < face.Length; index++)
                {
                    SectionVertex corner = face[index];
                    var position = new int3(corner.X, corner.Y, corner.Z);
                    if (corners.TryGetValue(position, out Color32 other))
                    {
                        Assert.AreEqual(other, corner.BlockLight, $"floor faces disagree at ({position.x}, {position.z})");
                    }
                    else
                    {
                        corners.Add(position, corner.BlockLight);
                    }
                }
            }
            Color32 meeting = corners[new int3(8, 1, 8)];
            Assert.That(meeting.r > 0 && meeting.b > 0, $"red and blue mix where they meet, got {meeting}");
        }

        [Test]
        public void SmoothLightingBrightensCornersTowardTheLight()
        {
            _world.Fill(new int3(0, 4, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(0, 5, 5), new int3(12, 6, 6), Air);
            _world.Run();

            SectionVertex[] floor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 1 && vertex.X <= 2 && vertex.Z >= 5 && vertex.Z <= 6)[0];
            for (int index = 0; index < floor.Length; index++)
            {
                SectionVertex corner = floor[index];
                Assert.AreEqual(corner.X == 1 ? 6 : 5, corner.Sky, $"corner at x = {corner.X}");
            }

            _world.Settings.HasSmoothLighting = false;
            _world.Run();
            floor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 1 && vertex.X <= 2 && vertex.Z >= 5 && vertex.Z <= 6)[0];
            for (int index = 0; index < floor.Length; index++)
            {
                Assert.AreEqual(5, floor[index].Sky);
            }
        }

        [Test]
        public void LightDoesNotLeakThroughTheCornerOfTwoWalls()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
            _world.Set(4, 1, 5, Stone);
            _world.Set(6, 1, 5, Stone);
            _world.Set(5, 1, 4, Stone);
            _world.Set(5, 1, 6, Stone);
            _world.Set(5, 2, 5, Stone);
            _world.Run();
            Assert.AreEqual(0, _world.SkyAt(5, 1, 5));
            Assert.AreEqual(7, _world.SkyAt(6, 1, 6));

            SectionVertex[] floor = _world.FacesAt(vertex => vertex.Y == 1 && vertex.X >= 5 && vertex.X <= 6 && vertex.Z >= 5 && vertex.Z <= 6)[0];
            for (int index = 0; index < floor.Length; index++)
            {
                Assert.AreEqual(0, floor[index].Sky);
            }
        }

        [Test]
        public void ConnectionTableIsAFloodFillFromTheFrontBlock()
        {
            LightConnectionTable table = LightConnectionTable.Create();
            int[][] touching =
            {
                new[] { 1, 2 },
                new[] { 0, 3, 5 },
                new[] { 0, 4, 5 },
                new[] { 1, 6 },
                new[] { 2, 6 },
                new[] { 1, 2, 6 },
                new[] { 3, 4, 5 },
            };
            for (int passable = 0; passable < 64; passable++)
            {
                var reached = new HashSet<int> { 0 };
                var queue = new Queue<int>(reached);
                while (queue.Count > 0)
                {
                    foreach (int next in touching[queue.Dequeue()])
                    {
                        if (next != 0 && ((passable >> (next - 1)) & 1) != 0 && reached.Add(next))
                        {
                            queue.Enqueue(next);
                        }
                    }
                }

                int expected = 0;
                for (int block = 1; block <= 6; block++)
                {
                    if (reached.Contains(block))
                    {
                        expected |= 1 << (block - 1);
                    }
                }
                Assert.AreEqual(expected, table[passable], $"passable = {passable}");
            }
        }

        [Test]
        public void BlockLightingResetsToWhiteOnSubsystemReset()
        {
            BlockLighting.SkyColor = new Color(0.2f, 0.3f, 0.4f, 1f);
            BlockLighting.Reset();
            Assert.AreEqual(Color.white, BlockLighting.SkyColor);
        }
    }
}
