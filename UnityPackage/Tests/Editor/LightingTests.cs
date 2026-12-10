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
            Assert.AreEqual(LightJob.DefaultMaxLevel, _world.SkyAt(5, 1, 5));
            Assert.AreEqual(LightJob.DefaultMaxLevel, _world.SkyAt(5, 15, 5));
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

            // Floor at x = 1 has front sky 5, averaging (5 + 6) / 2 = 5.5 on the lit edge and (5 + 4) / 2 = 4.5 on the dim edge.
            byte expectedBright = (byte)((11 * 255 + 7) / 14);
            byte expectedDim = (byte)((9 * 255 + 7) / 14);
            byte expectedFlat = (byte)((5 * 255 + 3) / 7);
            Assert.Greater(expectedBright, expectedFlat);
            Assert.Greater(expectedFlat, expectedDim);

            SectionVertex[] floor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 1 && vertex.X <= 2 && vertex.Z >= 5 && vertex.Z <= 6)[0];
            for (int index = 0; index < floor.Length; index++)
            {
                SectionVertex corner = floor[index];
                Assert.AreEqual(corner.X == 1 ? expectedBright : expectedDim, corner.Sky, $"corner at x = {corner.X}");
            }

            _world.Settings.HasSmoothLighting = false;
            _world.Run();
            floor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 1 && vertex.X <= 2 && vertex.Z >= 5 && vertex.Z <= 6)[0];
            for (int index = 0; index < floor.Length; index++)
            {
                Assert.AreEqual(expectedFlat, floor[index].Sky);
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
        public void SmoothCornerAveragingTapersFractionalStepsIntoDarkness()
        {
            _world.Settings.LightLevels = 11;
            _world.Settings.IsGreedyMeshingEnabled = false;
            // Solid roof across x = 0..15 with an open cave floor at y = 4 and daylight entering from x = -1.
            _world.Fill(new int3(0, 4, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(0, 5, 2), new int3(15, 7, 14), Air);
            _world.Run();

            // At x = 9 air sky is 1; at x = 10 and x = 11 air sky is 0.
            Assert.AreEqual(1, _world.SkyAt(9, 5, 8));
            Assert.AreEqual(0, _world.SkyAt(10, 5, 8));
            Assert.AreEqual(0, _world.SkyAt(11, 5, 8));

            byte expectedHalfLevel = (byte)((2 * 255 + 22) / 44); // average of {1, 1, 0, 0} / 11 = 0.5 / 11
            byte fullLevelOne = (byte)((1 * 255 + 5) / 11);
            Assert.Less(expectedHalfLevel, fullLevelOne, "half-level average must be strictly dimmer than integer level 1");
            Assert.Greater(expectedHalfLevel, 0, "half-level average must remain smoothly above total darkness");

            SectionVertex[] dimFloor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 9 && vertex.X <= 10 && vertex.Z >= 8 && vertex.Z <= 9)[0];
            SectionVertex[] darkFloor = _world.FacesAt(vertex => vertex.Y == 5 && vertex.X >= 10 && vertex.X <= 11 && vertex.Z >= 8 && vertex.Z <= 9)[0];
            for (int index = 0; index < dimFloor.Length; index++)
            {
                if (dimFloor[index].X == 10)
                {
                    Assert.AreEqual(expectedHalfLevel, dimFloor[index].Sky, "boundary edge between level 1 and level 0 must average to 0.5");
                }
            }
            for (int index = 0; index < darkFloor.Length; index++)
            {
                byte expected = darkFloor[index].X == 10 ? expectedHalfLevel : (byte)0;
                Assert.AreEqual(expected, darkFloor[index].Sky, $"dark boundary floor vertex at x = {darkFloor[index].X}");
            }
        }

        [Test]
        public void EmittingBlocksPreserveSelfIlluminationUnderSmoothAveraging()
        {
            _world.Settings.LightLevels = 11;
            _world.Fill(new int3(0, 0, 0), new int3(16, 10, 16), Stone);
            _world.Fill(new int3(1, 1, 1), new int3(15, 9, 15), Air);
            _world.Set(8, 3, 8, RedLamp);
            _world.Run();

            int emission = _world.Blocks.Table[RedLamp].EmissionLevel;
            byte expectedRed = (byte)((255 * emission + 5) / 11);
            var lampTopFaces = _world.FacesAt(vertex => vertex.Y == 4 && vertex.X >= 8 && vertex.X <= 9 && vertex.Z >= 8 && vertex.Z <= 9);
            Assert.AreEqual(1, lampTopFaces.Count);
            for (int index = 0; index < lampTopFaces[0].Length; index++)
            {
                Assert.GreaterOrEqual(lampTopFaces[0][index].BlockLight.r, expectedRed, "emitting block face must stay illuminated at its emission level");
            }
        }

        [Test]
        public void SunlitOverhangSidesDoNotPullShadowFromUnderneath()
        {
            _world.Fill(new int3(4, 4, 4), new int3(8, 7, 9), Stone);
            _world.Run();

            var eastSideFaces = _world.FacesAt(vertex => vertex.X == 8 && vertex.Y >= 4 && vertex.Y <= 7 && vertex.Z >= 4 && vertex.Z <= 9);
            Assert.AreEqual(1, eastSideFaces.Count, "unoccluded sunlit overhang side must stay uniform and merge into 1 greedy quad");
            for (int index = 0; index < eastSideFaces[0].Length; index++)
            {
                Assert.AreEqual(255, eastSideFaces[0][index].Sky);
            }
        }

        [Test]
        public void BlockLightingResetsToWhiteOnSubsystemReset()
        {
            BlockLighting.SkyColor = new Color(0.2f, 0.3f, 0.4f, 1f);
            BlockLighting.DarkestLightColor = new Color(0.05f, 0.06f, 0.09f, 1f);
            BlockLighting.Reset();
            Assert.AreEqual(Color.white, BlockLighting.SkyColor);
            Assert.AreEqual(Color.clear, BlockLighting.DarkestLightColor);
        }

        [Test]
        public void ConfigurableLightLevelsExtendCaveSkyAndEmitterReachUpToFifteen()
        {
            _world.Settings.LightLevels = 15;
            // Solid stone enclosure across x = 0..20 with right end sealed at x = 16..19 so daylight enters only at x = -1.
            _world.Fill(new int3(0, 4, 0), new int3(20, 10, 16), Stone);
            _world.Fill(new int3(0, 5, 5), new int3(16, 6, 6), Air);
            _world.Run();

            Assert.AreEqual(15, _world.SkyAt(-1, 5, 5));
            for (int x = 0; x < 14; x++)
            {
                Assert.AreEqual(14 - x, _world.SkyAt(x, 5, 5), $"sky at x = {x} with 15 light levels");
            }
            Assert.AreEqual(0, _world.SkyAt(14, 5, 5));
            Assert.AreEqual(0, _world.SkyAt(15, 5, 5));

            // Confirm normalized UNorm8 Sky vertex byte spans 0..255 cleanly (15 -> 255).
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
            _world.Fill(new int3(0, 1, 0), new int3(16, 16, 16), Air);
            _world.Run();
            var topFaces = _world.FacesAt(vertex => vertex.Y == 1);
            Assert.That(topFaces.Count, Is.GreaterThan(0));
            Assert.AreEqual(255, topFaces[0][0].Sky);
        }

        [Test]
        public void FifteenLevelEmitterPropagatesAcrossSectionBorderWithoutSeam()
        {
            using (var blocks = new TestBlocks())
            {
                blocks.Registry.blocks[RedLamp - 1].emissionLevel = 15;
                using (var table = blocks.Registry.Bake(Unity.Collections.Allocator.Persistent))
                using (var storage = new reromanlee.BlockyMesher.Storage.BlockStorage(4, table.Blocks))
                using (var build = new SectionBuild())
                {
                    // Place solid ceiling above both columns so skylight is 0 inside y = 5.
                    storage.Fill(new int3(-16, 4, 0), new int3(16, 10, 16), Stone, true);
                    storage.Fill(new int3(-15, 5, 5), new int3(15, 6, 6), Air, true);
                    // Put a 15-level lamp inside neighbor column (-1, 0) at x = -10.
                    storage.SetBlock(new int3(-10, 5, 5), RedLamp, true);

                    var settings = new reromanlee.BlockyMesher.Contracts.BuildSettings
                    {
                        HasSmoothLighting = true,
                        IsGreedyMeshingEnabled = true,
                        LightLevels = 15,
                    };
                    reromanlee.BlockyMesher.Common.Coordinates.NeighborhoodLayout layout =
                        reromanlee.BlockyMesher.Common.Coordinates.NeighborhoodLayout.ForLightLevels(15);
                    build.EnsureLayout(layout);
                    storage.CopyNeighborhood(int2.zero, 0, false, layout, build.NeighborhoodBlocks, build.NeighborhoodBoxSkyStart);
                    build.Schedule(int2.zero, 0, table.Blocks, table.FaceTextureLayers, table.FaceSurfaceStyles, table.LightPalette, settings).Complete();

                    // Distance from x = -10 to x = 0 is 10 blocks -> level 5; x = 4 is 14 blocks -> level 1; x = 5 -> level 0.
                    int idxAt0 = layout.Index(0 + layout.BorderBlocks, 5 + layout.BorderBlocks, 5 + layout.BorderBlocks);
                    int idxAt4 = layout.Index(4 + layout.BorderBlocks, 5 + layout.BorderBlocks, 5 + layout.BorderBlocks);
                    int idxAt5 = layout.Index(5 + layout.BorderBlocks, 5 + layout.BorderBlocks, 5 + layout.BorderBlocks);

                    Assert.AreEqual(5, build.BlockLight[idxAt0] & LightJob.LevelMask);
                    Assert.AreEqual(1, build.BlockLight[idxAt4] & LightJob.LevelMask);
                    Assert.AreEqual(0, build.BlockLight[idxAt5] & LightJob.LevelMask);
                }
            }
        }
    }
}
