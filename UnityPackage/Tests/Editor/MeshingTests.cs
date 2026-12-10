using System.Collections.Generic;
using NUnit.Framework;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Meshing;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    public class MeshingTests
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
        public void SectionVertexAndBuildMemoryMeetCompactBudgets()
        {
            Assert.AreEqual(12, SectionVertex.Size);
            Assert.Less(SectionBuild.MemoryBytesFor(LightJob.DefaultMaxLevel), 305_000, "direct neighborhood build buffer stays compact at default 7 light levels");
            Assert.Greater(SectionBuild.MemoryBytesFor(LightJob.MaxSupportedLevel), SectionBuild.MemoryBytesFor(LightJob.DefaultMaxLevel));
        }

        [Test]
        public void AnEmptySectionBuildsAnEmptyMesh()
        {
            _world.Run();
            Assert.AreEqual(0, _world.VertexCount);
            Assert.AreEqual(0, _world.IndexCount(RenderPass.Opaque));
        }

        [Test]
        public void ALoneBlockHasSixFaces()
        {
            _world.Set(5, 5, 5, Stone);
            _world.Run();
            Assert.AreEqual(6, _world.FaceCount);
            Assert.AreEqual(36, _world.IndexCount(RenderPass.Opaque));
            Assert.AreEqual(0, _world.IndexCount(RenderPass.Cutout));
            Assert.AreEqual(0, _world.IndexCount(RenderPass.Transparent));
        }

        [Test]
        public void FacesAgainstSolidBlocksAreHidden()
        {
            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Set(5, 5, 5, Stone);
            _world.Set(6, 5, 5, Stone);
            _world.Run();
            Assert.AreEqual(10, _world.FaceCount);
        }

        [Test]
        public void HybridGreedyMeshingMergesUnoccludedFlatFloorToOneQuad()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);

            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Run();
            int nonGreedyTopFaces = _world.FacesAt(vertex => vertex.Y == 1).Count;
            Assert.AreEqual(256, nonGreedyTopFaces);

            _world.Settings.IsGreedyMeshingEnabled = true;
            _world.Run();
            var greedyTopFaces = _world.FacesAt(vertex => vertex.Y == 1);
            Assert.AreEqual(1, greedyTopFaces.Count, "flat uniform-light unoccluded floor merges into 1 quad");
            Assert.IsTrue(greedyTopFaces[0][0].IsGreedy);
            Assert.AreEqual(0, greedyTopFaces[0][0].Occlusion);
            Assert.AreEqual(255, greedyTopFaces[0][0].Sky);

            // Tight bounds wrap only the 1-block-tall slab instead of the full 16^3 section.
            Assert.AreEqual(1f, _world.Build.ComputedBounds.size.y, 1e-4f);
        }

        [Test]
        public void HybridGreedyMeshingPreservesOccludedEdgesAndReducesTerrainVertices()
        {
            // Rolling hills with realistic scale (plateaus + slopes + occluded step edges).
            for (int z = -8; z < 24; z++)
            {
                for (int x = -8; x < 24; x++)
                {
                    int top = 20 + (int)math.round(3f * math.sin(x * 0.08f) * math.cos(z * 0.08f));
                    _world.Fill(new int3(x, 0, z), new int3(x + 1, top, z + 1), Stone);
                }
            }

            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Run(int2.zero, 1);
            int nonGreedyVertices = _world.VertexCount;

            _world.Settings.IsGreedyMeshingEnabled = true;
            _world.Run(int2.zero, 1);
            int greedyVertices = _world.VertexCount;

            Assert.Less(greedyVertices, nonGreedyVertices * 0.6f, "hybrid greedy meshing cuts rolling terrain vertex count by >= 40%");
            foreach (SectionVertex vertex in _world.Vertices)
            {
                if (vertex.IsGreedy)
                {
                    Assert.AreEqual(0, vertex.Occlusion, "greedy quads must never merge occluded AO faces");
                }
            }
        }

        [Test]
        public void NeighborsAreGatheredFromEverySide()
        {
            _world.Set(-1, 5, 3, Stone);
            _world.Set(16, 5, 3, Glass);
            _world.Set(3, 16, 3, Dirt);
            _world.Set(3, 5, -1, Leaves);
            _world.Set(-8, 0, -8, Water);
            _world.Run();
            Assert.AreEqual(Stone, _world.BlockAt(-1, 5, 3));
            Assert.AreEqual(Glass, _world.BlockAt(16, 5, 3));
            Assert.AreEqual(Dirt, _world.BlockAt(3, 16, 3));
            Assert.AreEqual(Leaves, _world.BlockAt(3, 5, -1));
            Assert.AreEqual(Water, _world.BlockAt(-8, 0, -8));
            Assert.AreEqual(Air, _world.BlockAt(-2, 5, 3));
        }

        [TestCase(1, 0, 0)]
        [TestCase(-1, 0, 0)]
        [TestCase(0, 1, 0)]
        [TestCase(0, 0, 1)]
        [TestCase(0, 0, -1)]
        public void FacesAreHiddenByBlocksInTheNextSection(int dx, int dy, int dz)
        {
            var inside = new int3(dx > 0 ? 15 : dx < 0 ? 0 : 5, dy > 0 ? 15 : 5, dz > 0 ? 15 : dz < 0 ? 0 : 5);
            int3 outside = inside + new int3(dx, dy, dz);
            _world.Set(inside.x, inside.y, inside.z, Stone);
            _world.Set(outside.x, outside.y, outside.z, Stone);
            _world.Run();
            Assert.AreEqual(5, _world.FaceCount);
        }

        [Test]
        public void BlocksTwoStepsAcrossABorderDoNotHideFaces()
        {
            _world.Set(0, 5, 5, Stone);
            _world.Set(-2, 5, 5, Stone);
            _world.Run();
            Assert.AreEqual(6, _world.FaceCount);
        }

        [Test]
        public void GlassHidesTheFacesBetweenGlass()
        {
            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Set(5, 5, 5, Glass);
            _world.Set(6, 5, 5, Glass);
            _world.Run();
            Assert.AreEqual(10 * 6, _world.IndexCount(RenderPass.Cutout));
        }

        [Test]
        public void SolidBlocksShowTheirFacesThroughGlass()
        {
            _world.Settings.IsGreedyMeshingEnabled = false;
            _world.Set(5, 5, 5, Glass);
            _world.Set(6, 5, 5, Stone);
            _world.Run();
            Assert.AreEqual(6 * 6, _world.IndexCount(RenderPass.Opaque));
            Assert.AreEqual(5 * 6, _world.IndexCount(RenderPass.Cutout));
        }

        [Test]
        public void EachRenderPassGetsItsOwnSubmesh()
        {
            _world.Set(2, 2, 2, Stone);
            _world.Set(6, 2, 2, Glass);
            _world.Set(10, 2, 2, Water);
            _world.Run();
            Assert.AreEqual(36, _world.IndexCount(RenderPass.Opaque));
            Assert.AreEqual(36, _world.IndexCount(RenderPass.Cutout));
            Assert.AreEqual(36, _world.IndexCount(RenderPass.Transparent));
        }

        [Test]
        public void TheWorldFloorHidesBottomFacesOnlyWhenAsked()
        {
            _world.Set(5, 0, 5, Stone);
            _world.Run();
            Assert.AreEqual(6, _world.FaceCount);

            _world.Settings.IsSolidBelowWorld = true;
            _world.Run();
            Assert.AreEqual(5, _world.FaceCount);
        }

        [Test]
        public void FacesWindClockwiseSeenFromOutsideForSingleAndGreedyQuads()
        {
            _world.Fill(new int3(4, 4, 4), new int3(8, 7, 9), Stone);
            _world.Run();
            SectionVertex[] vertices = _world.Vertices;
            int[] indices = _world.Indices;
            var center = new float3(6f, 5.5f, 6.5f);
            // Non-greedy 4x3x5 prism has 94 faces; top + 4 sides merge to 5 greedy quads while shadowed bottom keeps smooth gradient faces.
            Assert.Less(_world.FaceCount, 40, "unoccluded uniformly lit sides merge into greedy quads");
            for (int index = 0; index < indices.Length; index += 3)
            {
                float3 a = Position(vertices[indices[index]]);
                float3 b = Position(vertices[indices[index + 1]]);
                float3 c = Position(vertices[indices[index + 2]]);
                float3 normal = math.cross(b - a, c - a);
                Assert.Greater(math.dot(normal, (a + b + c) / 3f - center), 0f, $"triangle {index / 3} faces inwards");
            }
        }

        [Test]
        public void VerticesStayInsideTheSection()
        {
            _world.Fill(new int3(-3, 0, -3), new int3(19, 20, 19), Stone);
            _world.Fill(new int3(2, 2, 2), new int3(14, 14, 14), Air);
            _world.Run();
            Assert.Greater(_world.VertexCount, 0);
            foreach (SectionVertex vertex in _world.Vertices)
            {
                Assert.IsTrue(vertex.X <= 16 && vertex.Y <= 16 && vertex.Z <= 16);
            }
        }

        [Test]
        public void TextureLayersComeFromTheFace()
        {
            _world.Set(5, 5, 5, Dirt);
            _world.Run();
            Assert.AreEqual(1, _world.FacesAt(vertex => vertex.Y == 6).Count);
            Assert.AreEqual(2, _world.FacesAt(vertex => vertex.Y == 6)[0][0].Layer, "top");
            Assert.AreEqual(3, _world.FacesAt(vertex => vertex.Y == 5)[0][0].Layer, "bottom");
            Assert.AreEqual(1, _world.FacesAt(vertex => vertex.X == 6)[0][0].Layer, "side");
        }

        [Test]
        public void TheAmbientOcclusionCaseSeesTheBlocksAroundTheFace()
        {
            _world.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
            _world.Set(6, 1, 5, Stone);
            _world.Run();

            var faces = _world.FacesAt(vertex => vertex.Y == 1 && vertex.X >= 5 && vertex.X <= 6 && vertex.Z >= 5 && vertex.Z <= 6);
            Assert.AreEqual(1, faces.Count);
            Assert.AreEqual(1 << 4, faces[0][0].Occlusion);
            Assert.IsFalse(faces[0][0].IsGreedy);
        }

        [Test]
        public void A3DCheckerboardStillFitsSixteenBitIndices()
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        if (((x + y + z) & 1) == 0)
                        {
                            _world.Set(x, y, z, Stone);
                        }
                    }
                }
            }
            _world.Run();
            Assert.AreEqual(2048 * 24, _world.VertexCount);
            Assert.AreEqual(IndexFormat.UInt16, _world.IndexFormat);
        }

        [Test]
        public void MoreThan65535VerticesSwitchToThirtyTwoBitIndices()
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        _world.Set(x, y, z, ((x + y + z) & 1) == 0 ? Glass : Leaves);
                    }
                }
            }
            _world.Run();
            Assert.AreEqual(4096 * 24, _world.VertexCount);
            Assert.AreEqual(IndexFormat.UInt32, _world.IndexFormat);
        }

        [Test]
        public void GreedyMeshHasZeroTJunctionsWithinAndAcrossSections()
        {
            // Two adjacent cave sections with irregular walls, alcoves, pillars, and a stepped ledge crossing x = 16.
            _world.Fill(new int3(0, 0, 0), new int3(32, 10, 16), Stone);
            _world.Fill(new int3(1, 2, 1), new int3(31, 8, 15), Air);
            // Irregular cave walls, pillars, and floor steps that produce mismatched greedy rectangles beside 1x1 AO tiles.
            _world.Fill(new int3(4, 2, 1), new int3(9, 4, 4), Stone);
            _world.Fill(new int3(12, 2, 6), new int3(14, 6, 8), Stone);
            _world.Fill(new int3(15, 2, 1), new int3(20, 3, 5), Stone);
            _world.Fill(new int3(17, 2, 10), new int3(23, 5, 14), Stone);
            _world.Fill(new int3(8, 1, 10), new int3(19, 2, 13), Air);

            var allVertices = new HashSet<int3>();
            var allEdges = new List<(int3 a, int3 b)>();
            int totalGreedyVertices = 0;

            for (int columnX = 0; columnX <= 1; columnX++)
            {
                _world.Settings.IsGreedyMeshingEnabled = true;
                _world.Run(new int2(columnX, 0), 0);

                SectionVertex[] vertices = _world.Vertices;
                int[] indices = _world.Indices;
                int3 offset = new int3(columnX * 16, 0, 0);

                for (int index = 0; index < vertices.Length; index++)
                {
                    if (vertices[index].IsGreedy)
                    {
                        totalGreedyVertices++;
                    }
                    allVertices.Add(new int3(vertices[index].X, vertices[index].Y, vertices[index].Z) + offset);
                }

                for (int index = 0; index < indices.Length; index += 3)
                {
                    int3 a = new int3(vertices[indices[index]].X, vertices[indices[index]].Y, vertices[indices[index]].Z) + offset;
                    int3 b = new int3(vertices[indices[index + 1]].X, vertices[indices[index + 1]].Y, vertices[indices[index + 1]].Z) + offset;
                    int3 c = new int3(vertices[indices[index + 2]].X, vertices[indices[index + 2]].Y, vertices[indices[index + 2]].Z) + offset;
                    int3 cross = IntCross(b - a, c - a);
                    Assert.Greater(math.dot(cross, cross), 0, $"degenerate triangle at column {columnX} tri {index / 3}");
                    allEdges.Add((a, b));
                    allEdges.Add((b, c));
                    allEdges.Add((c, a));
                }
            }

            Assert.Greater(totalGreedyVertices, 0, "cave must actually exercise greedy meshing");

            int tJunctionCount = 0;
            foreach ((int3 a, int3 b) in allEdges)
            {
                int3 ab = b - a;
                int abLenSq = math.dot(ab, ab);
                if (abLenSq <= 2)
                {
                    continue;
                }
                foreach (int3 point in allVertices)
                {
                    if (math.all(point == a) || math.all(point == b))
                    {
                        continue;
                    }
                    int3 ap = point - a;
                    if (math.all(IntCross(ab, ap) == int3.zero))
                    {
                        int dot = math.dot(ap, ab);
                        if (dot > 0 && dot < abLenSq)
                        {
                            tJunctionCount++;
                        }
                    }
                }
            }

            Assert.AreEqual(0, tJunctionCount, "stitched greedy mesh must contain zero T-junctions within or across sections");
        }

        [Test]
        public void GreedyMeshingPreservesSingleQuadForVariedAndTintedFloor()
        {
            using (var styledWorld = new BuildHarness(4, registry =>
            {
                BlockDefinition stone = registry.blocks[0];
                stone.textureVariation = new BlockTextureVariation
                {
                    topBottomMode = BlockVariationMode.RotateAndMirror,
                    sideMode = BlockVariationMode.MirrorHorizontal,
                    hasTexelOffset = true,
                    texelOffsetFaces = BlockFaceMask.All,
                    variantCount = 4,
                    variantFaces = BlockFaceMask.All,
                    brightnessJitter = 0.05f,
                };
                stone.subBiomeTint = BlockSubBiomeTint.CreateDefault();
                stone.subBiomeTint.isEnabled = true;
                stone.subBiomeTint.faces = BlockFaceMask.Up;
                stone.subBiomeTint.strength = 0.9f;
                stone.subBiomeTint.scaleBlocks = 20f;
            }))
            {
                styledWorld.Fill(new int3(0, 0, 0), new int3(16, 1, 16), Stone);
                styledWorld.Settings.IsGreedyMeshingEnabled = true;
                styledWorld.Run();

                Assert.AreEqual(12, SectionVertex.Size);
                var greedyTopFaces = styledWorld.FacesAt(vertex => vertex.Y == 1);
                Assert.AreEqual(1, greedyTopFaces.Count, "varied and tinted uniform floor must still merge into 1 greedy quad");
                Assert.IsTrue(greedyTopFaces[0][0].IsGreedy);
                Assert.Greater(greedyTopFaces[0][0].StyleIndex, 0, "greedy quad vertices must carry the baked surface style index");
            }
        }

        private static int3 IntCross(int3 left, int3 right)
        {
            return new int3(
                left.y * right.z - left.z * right.y,
                left.z * right.x - left.x * right.z,
                left.x * right.y - left.y * right.x);
        }

        private static float3 Position(SectionVertex vertex) => new float3(vertex.X, vertex.Y, vertex.Z);
    }
}
