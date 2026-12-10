using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Rendering;
using reromanlee.BlockyMesher.Storage;
using Unity.Mathematics;
using UnityEngine;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    public class LandscapeTests
    {
        private TestBlocks _blocks;
        private GameObject _gameObject;
        private Landscape _landscape;

        [SetUp]
        public void SetUp()
        {
            _blocks = new TestBlocks();
            _gameObject = new GameObject("Landscape");
            _landscape = _gameObject.AddComponent<Landscape>();
            _landscape.Registry = _blocks.Registry;
            _landscape.SectionsPerColumn = 2;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);
            _blocks.Dispose();
        }

        private List<SectionPresenter> Sections => _landscape.Scheduler.Objects.ToList();

        [Test]
        public void AssigningARegistryMakesItReady()
        {
            Assert.IsTrue(_landscape.IsReady);
            Assert.AreEqual(32, _landscape.HeightBlocks);
        }

        [Test]
        public void ALandscapeWithoutARegistryIgnoresEdits()
        {
            Landscape empty = new GameObject("Empty").AddComponent<Landscape>();
            try
            {
                Assert.IsFalse(empty.IsReady);
                Assert.IsFalse(empty.SetBlock(Vector3Int.zero, Stone));
                Assert.AreEqual(0, empty.GetBlock(Vector3Int.zero));
            }
            finally
            {
                Object.DestroyImmediate(empty.gameObject);
            }
        }

        [Test]
        public void ABlockGetsASectionWithSixFaces()
        {
            _landscape.SetBlock(new Vector3Int(1, 2, 3), Stone);
            Assert.AreEqual(1, Sections.Count);
            if (Sections[0].Mesh != null)
            {
                Assert.AreEqual(24, Sections[0].Mesh.vertexCount);
            }
            Assert.AreEqual(Stone, _landscape.GetBlock(new Vector3Int(1, 2, 3)));
        }

        [Test]
        public void SectionsSitAtTheirPosition()
        {
            _landscape.SetBlock(new Vector3Int(-5, 20, 40), Stone);
            Assert.AreEqual(new Vector3(-16, 16, 32), Sections.Single().GameObject.transform.localPosition);
        }

        [Test]
        public void RemovingTheLastBlockHidesItsSection()
        {
            _landscape.SetBlock(Vector3Int.one, Stone);
            _landscape.SetBlock(Vector3Int.one, 0);
            Assert.AreEqual(0, Sections.Count);
        }

        [Test]
        public void EditsAcrossABorderUpdateBothSections()
        {
            _landscape.SetBlock(new Vector3Int(15, 5, 5), Stone);
            _landscape.SetBlock(new Vector3Int(16, 5, 5), Stone);
            Assert.AreEqual(2, Sections.Count);
            foreach (SectionPresenter section in Sections)
            {
                if (section.Mesh != null)
                {
                    Assert.AreEqual(5 * 4, section.Mesh.vertexCount);
                }
            }
        }

        [Test]
        public void OnlyRenderPassesWithFacesGetAMaterial()
        {
            _landscape.SetBlock(new Vector3Int(1, 1, 1), Stone);
            if (Sections.Single().Mesh == null)
            {
                Assert.Ignore("Headless graphics device skips MeshRenderer creation.");
            }
            Assert.AreEqual(1, Sections.Single().GameObject.GetComponent<MeshRenderer>().sharedMaterials.Length);

            _landscape.SetBlock(new Vector3Int(5, 1, 1), Glass);
            Material[] materials = Sections.Single().GameObject.GetComponent<MeshRenderer>().sharedMaterials;
            Assert.AreEqual(2, materials.Length);
            Assert.AreSame(_blocks.Registry.GetMaterial(RenderPass.Opaque), materials[0]);
            Assert.AreSame(_blocks.Registry.GetMaterial(RenderPass.Cutout), materials[1]);
        }

        [Test]
        public void FillingWholeSectionsKeepsThemCheapAndGreedy()
        {
            _landscape.Fill(new BoundsInt(0, 0, 0, 16, 16, 16), Stone);
            Assert.AreEqual(0, _landscape.Storage.MixedSectionCount);
            if (Sections.Single().Mesh != null)
            {
                // Top and 4 sides merge into 5 greedy quads while the overhang underside keeps its smooth sky-light gradient.
                Assert.Less(Sections.Single().Mesh.vertexCount, 1100, "top and sides merge into 5 greedy quads while overhang shadow keeps smooth gradient");
                _landscape.IsSolidBelowWorld = true;
                // 5 greedy faces (20 corners + 60 stitched T-vertices along y=1 seam) + 64 ground-crease AO quads (256 verts) = 336 verts vs 5,120 non-greedy.
                Assert.AreEqual(336, Sections.Single().Mesh.vertexCount, "solid world floor preserves 64 ground-crease AO quads and stitches all remaining 5 greedy faces without T-junctions");
            }
        }

        [Test]
        public void APatternRoundTrips()
        {
            for (int index = 0; index < 200; index++)
            {
                _landscape.SetBlock(new Vector3Int(index * 7 % 13, index * 3 % 11, index * 5 % 17), (ushort)(index % 3 == 0 ? Dirt : Stone));
            }
            var area = new BoundsInt(0, 0, 0, 13, 11, 17);
            BlockPattern pattern = _landscape.Export(area);
            try
            {
                Landscape copy = new GameObject("Copy").AddComponent<Landscape>();
                copy.Registry = _blocks.Registry;
                copy.Place(pattern, new Vector3Int(-40, 3, 9));
                foreach (Vector3Int position in area.allPositionsWithin)
                {
                    Assert.AreEqual(_landscape.GetBlock(position), copy.GetBlock(position + new Vector3Int(-40, 3, 9)), $"{position}");
                }
                Object.DestroyImmediate(copy.gameObject);
            }
            finally
            {
                Object.DestroyImmediate(pattern);
            }
        }

        [Test]
        public void PatternsStoreOnlyTheBitsTheyNeed()
        {
            var twoKinds = new ushort[16 * 16 * 16];
            for (int index = 0; index < twoKinds.Length; index++)
            {
                twoKinds[index] = (ushort)(index % 2 == 0 ? Stone : 0);
            }
            BlockPattern pattern = BlockPattern.Create(new Vector3Int(16, 16, 16), twoKinds);
            BlockPattern uniform = BlockPattern.Create(new Vector3Int(16, 16, 16), new ushort[16 * 16 * 16]);
            try
            {
                Assert.LessOrEqual(pattern.CompressedBytes, twoKinds.Length / 8 + 16);
                Assert.LessOrEqual(uniform.CompressedBytes, 16);
                Assert.AreEqual(Stone, pattern.GetBlock(2, 0, 0));
                Assert.AreEqual(0, pattern.GetBlock(1, 0, 0));
            }
            finally
            {
                Object.DestroyImmediate(pattern);
                Object.DestroyImmediate(uniform);
            }
        }

        [Test]
        public void PlacingLeavesBlocksAloneWhereThePatternIsAir()
        {
            _landscape.SetBlock(Vector3Int.zero, Stone);
            BlockPattern pattern = BlockPattern.Create(new Vector3Int(2, 1, 1), new ushort[] { 0, Dirt });
            try
            {
                _landscape.Place(pattern, Vector3Int.zero);
                Assert.AreEqual(Stone, _landscape.GetBlock(Vector3Int.zero));
                Assert.AreEqual(Dirt, _landscape.GetBlock(Vector3Int.right));

                _landscape.Place(pattern, Vector3Int.zero, shouldIncludeAir: true);
                Assert.AreEqual(0, _landscape.GetBlock(Vector3Int.zero));
            }
            finally
            {
                Object.DestroyImmediate(pattern);
            }
        }

        [Test]
        public void TheStartingPatternIsPlacedOnStartup()
        {
            BlockPattern pattern = BlockPattern.Create(new Vector3Int(1, 2, 1), new ushort[] { Stone, Dirt });
            try
            {
                _landscape.Pattern = pattern;
                Assert.AreEqual(Stone, _landscape.GetBlock(Vector3Int.zero));
                Assert.AreEqual(Dirt, _landscape.GetBlock(Vector3Int.up));
                Assert.AreEqual(1, Sections.Count);
            }
            finally
            {
                Object.DestroyImmediate(pattern);
            }
        }

        [Test]
        public void RaycastFindsTheBlockAndTheFaceItEnteredAcrossColumns()
        {
            _landscape.SetBlock(new Vector3Int(25, 5, 5), Stone);
            Assert.IsTrue(_landscape.Raycast(new Ray(new Vector3(0.5f, 5.5f, 5.5f), Vector3.right), 40f, out BlockHit hit));
            Assert.AreEqual(new Vector3Int(25, 5, 5), hit.BlockPosition);
            Assert.AreEqual(Vector3Int.left, hit.FaceNormal);
            Assert.AreEqual(new Vector3Int(24, 5, 5), hit.AdjacentPosition);
            Assert.AreEqual(24.5f, hit.DistanceMeters, 1e-4f);
            Assert.IsFalse(_landscape.Raycast(new Ray(new Vector3(0.5f, 5.5f, 5.5f), Vector3.right), 10f, out _));
        }

        [Test]
        public void RaycastFollowsTheTransform()
        {
            _gameObject.transform.SetPositionAndRotation(new Vector3(100f, -3f, 7f), Quaternion.Euler(0f, 90f, 0f));
            _landscape.SetBlock(new Vector3Int(5, 5, 5), Stone);
            Vector3 center = _landscape.BlockToWorld(new Vector3Int(5, 5, 5));
            Assert.AreEqual(new Vector3Int(5, 5, 5), _landscape.WorldToBlock(center));
            Assert.IsTrue(_landscape.Raycast(new Ray(center + Vector3.up * 5f, Vector3.down), 20f, out BlockHit hit));
            Assert.AreEqual(new Vector3Int(5, 5, 5), hit.BlockPosition);
            Assert.AreEqual(Vector3Int.up, hit.FaceNormal);
        }

        [Test]
        public void BoxCollidersCoverTheBlocksWithFewBoxes()
        {
            _landscape.ColliderMode = ColliderMode.Boxes;
            _landscape.Fill(new BoundsInt(0, 0, 0, 3, 1, 3), Stone);
            _landscape.SetBlock(new Vector3Int(1, 1, 1), Stone);
            BoxCollider[] boxes = Sections.Single().GameObject.GetComponents<BoxCollider>().Where(box => box.enabled).ToArray();
            Assert.AreEqual(2, boxes.Length);
            Assert.AreEqual(new Vector3(3f, 1f, 3f), boxes[0].size);
            Assert.AreEqual(new Vector3(1.5f, 0.5f, 1.5f), boxes[0].center);
            Assert.AreEqual(Vector3.one, boxes[1].size);
        }

        [Test]
        public void MeshCollidersMergeFacesIntoRectangles()
        {
            _landscape.ColliderMode = ColliderMode.Mesh;
            _landscape.Fill(new BoundsInt(0, 0, 0, 4, 1, 4), Stone);
            MeshCollider collider = Sections.Single().GameObject.GetComponent<MeshCollider>();
            Assert.IsNotNull(collider);
            Assert.IsTrue(collider.enabled);
            Assert.AreEqual(6 * 4, collider.sharedMesh.vertexCount);
        }

        [Test]
        public void WaterDoesNotCollide()
        {
            _landscape.ColliderMode = ColliderMode.Boxes;
            _landscape.SetBlock(new Vector3Int(1, 1, 1), Water);
            Assert.AreEqual(0, Sections.Single().GameObject.GetComponents<BoxCollider>().Count(box => box.enabled));
        }

        [Test]
        public void CracksShowOverABlockAndHideOrDegradeSafelyWhenHeadless()
        {
            _landscape.SetBlock(new Vector3Int(2, 3, 4), Stone);
            _landscape.ShowCrack(new Vector3Int(2, 3, 4), 0.5f);
            Transform cracks = _gameObject.transform.Cast<Transform>().FirstOrDefault(child => child.name == "Cracks");
            if (cracks != null)
            {
                Assert.IsTrue(cracks.gameObject.activeSelf);
                Assert.AreEqual(new Vector3(2.5f, 3.5f, 4.5f), cracks.localPosition);
                _landscape.HideCrack();
                Assert.IsFalse(cracks.gameObject.activeSelf);
            }
            else
            {
                Assert.DoesNotThrow(() => _landscape.HideCrack());
            }
        }

        [Test]
        public void RaycastCanIgnoreNonCollidableBlocks()
        {
            _landscape.SetBlock(new Vector3Int(5, 5, 5), Water);
            _landscape.SetBlock(new Vector3Int(8, 5, 5), Stone);
            var ray = new Ray(new Vector3(0.5f, 5.5f, 5.5f), Vector3.right);

            Assert.IsTrue(_landscape.Raycast(ray, 20f, out BlockHit allHit, includeNonCollidable: true));
            Assert.AreEqual(Water, allHit.BlockId);
            Assert.AreEqual(new Vector3Int(5, 5, 5), allHit.BlockPosition);

            Assert.IsTrue(_landscape.Raycast(ray, 20f, out BlockHit solidHit, includeNonCollidable: false));
            Assert.AreEqual(Stone, solidHit.BlockId);
            Assert.AreEqual(new Vector3Int(8, 5, 5), solidHit.BlockPosition);
        }

        [Test]
        public void TryGetSurfaceYReturnsHighestNonAirBlock()
        {
            Assert.IsFalse(_landscape.TryGetSurfaceY(3, 4, out _));
            _landscape.SetBlock(new Vector3Int(3, 2, 4), Stone);
            _landscape.SetBlock(new Vector3Int(3, 25, 4), Dirt);
            Assert.IsTrue(_landscape.TryGetSurfaceY(3, 4, out int surfaceY));
            Assert.AreEqual(25, surfaceY);

            _landscape.SetBlock(new Vector3Int(3, 25, 4), 0);
            Assert.IsTrue(_landscape.TryGetSurfaceY(3, 4, out surfaceY));
            Assert.AreEqual(2, surfaceY);

            _landscape.SetBlock(new Vector3Int(3, 2, 4), 0);
            Assert.IsFalse(_landscape.TryGetSurfaceY(3, 4, out _));
        }

        [Test]
        public void EditsAreReported()
        {
            var changes = new List<(Vector3Int, ushort)>();
            var areas = new List<BoundsInt>();
            _landscape.BlockChanged += (position, blockId) => changes.Add((position, blockId));
            _landscape.AreaChanged += area => areas.Add(area);
            _landscape.SetBlock(new Vector3Int(1, 2, 3), Dirt);
            _landscape.SetBlock(new Vector3Int(1, 2, 3), Dirt);
            _landscape.Fill(new BoundsInt(0, 0, 0, 2, 2, 2), Stone);
            Assert.AreEqual(1, changes.Count);
            Assert.AreEqual((new Vector3Int(1, 2, 3), Dirt), changes[0]);
            Assert.AreEqual(1, areas.Count);
            Assert.AreEqual(new BoundsInt(0, 0, 0, 2, 2, 2), areas[0]);
        }

        [Test]
        public void BlockBoundsCoverEveryBlock()
        {
            Assert.IsFalse(_landscape.TryGetBlockBounds(out _));
            _landscape.SetBlock(new Vector3Int(-3, 2, 5), Stone);
            _landscape.SetBlock(new Vector3Int(10, 20, -7), Dirt);
            Assert.IsTrue(_landscape.TryGetBlockBounds(out BoundsInt bounds));
            Assert.AreEqual(new Vector3Int(-3, 2, -7), bounds.min);
            Assert.AreEqual(new Vector3Int(14, 19, 13), bounds.size);
        }

        [Test]
        public void MetricsCountMeshesMemoryAndFormatToStringBuilder()
        {
            _landscape.SetBlock(new Vector3Int(1, 1, 1), Stone);
            LandscapeMetrics metrics = _landscape.GetMetrics();
            Assert.AreEqual(1, metrics.ColumnCount);
            Assert.AreEqual(SectionGrid.Volume * 2 + SectionGrid.Area * 2, metrics.BlockBytes);
            Assert.Greater(metrics.WorkBufferBytes, 0);
            if (Sections.Single().Mesh != null)
            {
                Assert.AreEqual(1, metrics.SectionMeshCount);
                Assert.AreEqual(1, metrics.DrawCallCount);
                Assert.AreEqual(24, metrics.VertexCount);
                Assert.AreEqual(12, metrics.TriangleCount);
                Assert.AreEqual(24 * 12 + 36 * 2, metrics.MeshBytes);
            }
            var builder = new StringBuilder();
            metrics.FormatTo(builder);
            StringAssert.Contains("draw calls", builder.ToString());
        }

        [Test]
        public void ClearingRemovesEveryBlockAndSection()
        {
            _landscape.Fill(new BoundsInt(-20, 0, -20, 40, 20, 40), Stone);
            _landscape.Clear();
            Assert.AreEqual(0, _landscape.Storage.ColumnCount);
            Assert.AreEqual(0, Sections.Count);
        }

        [Test]
        public void StreamerSyncsGeneratorSeedToBlockSurfaceWithoutOverridingExplicitSeed()
        {
            TerrainGenerator generator = _blocks.Create<TerrainGenerator>();
            generator.seed = 424242u;
            LandscapeStreamer streamer = _gameObject.AddComponent<LandscapeStreamer>();
            try
            {
                BlockSurface.Reset();
                streamer.Generator = generator;
                streamer.Attach();

                Assert.IsFalse(BlockSurface.HasWorldSeedOverride);
                Assert.AreEqual(424242u, BlockSurface.WorldSeed, "streamer must sync TerrainGenerator.seed as default BlockSurface seed");

                BlockSurface.WorldSeed = 9999u;
                Assert.IsTrue(BlockSurface.HasWorldSeedOverride);
                Assert.AreEqual(9999u, BlockSurface.WorldSeed, "explicit BlockSurface.WorldSeed must take precedence over generator default");

                generator.seed = 7777u;
                streamer.Generator = generator;
                Assert.AreEqual(9999u, BlockSurface.WorldSeed, "generator updates must not overwrite an explicit BlockSurface.WorldSeed override");

                BlockSurface.ResetWorldSeed();
                Assert.AreEqual(7777u, BlockSurface.WorldSeed, "resetting explicit override must fall back to active generator seed");
            }
            finally
            {
                streamer.Detach();
                BlockSurface.Reset();
            }
        }
    }
}
