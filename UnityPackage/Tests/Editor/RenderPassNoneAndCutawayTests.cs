using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Storage;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using static reromanlee.BlockyMesher.Tests.TestBlocks;

namespace reromanlee.BlockyMesher.Tests
{
    public class RenderPassNoneAndCutawayTests
    {
        private const ushort NoneLantern = 8;
        private const ushort NoneLightBlocker = 9;

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int index = 0; index < _created.Count; index++)
            {
                if (_created[index] != null)
                {
                    Object.DestroyImmediate(_created[index]);
                }
            }
            _created.Clear();
            BlockyProp.ClearSharedMaterials();
        }

        [Test]
        public void RenderPassNoneDescriptorClearsVisibilityAndSkipsTextureValidation()
        {
            using (var blocks = new TestBlocks())
            {
                BlockDefinition lantern = blocks.Block(
                    "NoneLantern",
                    NoneLantern,
                    RenderPass.None,
                    allowsLight: true,
                    emissionLevel: 7,
                    lightColor: new Color(1f, 0.7f, 0.2f, 1f),
                    isCollidable: true,
                    textures: new FaceTextureIndices(999));

                var extended = new List<BlockDefinition>(blocks.Registry.blocks) { lantern };
                blocks.Registry.blocks = extended.ToArray();

                Assert.AreEqual(0, blocks.Registry.Validate().Count, "RenderPass.None must skip texture layer validation");
                Assert.IsNull(blocks.Registry.GetMaterial(RenderPass.None));

                using (BlockLookupTable table = blocks.Registry.Bake(Allocator.Persistent))
                {
                    BlockDescriptor descriptor = table[NoneLantern];
                    Assert.AreEqual(RenderPass.None, descriptor.Pass);
                    Assert.IsFalse(descriptor.HasFlag(BlockFlags.IsVisible));
                    Assert.IsFalse(descriptor.HasFlag(BlockFlags.IsOpaque));
                    Assert.IsTrue(descriptor.HasFlag(BlockFlags.AllowsLight));
                    Assert.IsTrue(descriptor.HasFlag(BlockFlags.IsCollidable));
                    Assert.AreEqual(7, descriptor.EmissionLevel);
                }
            }
        }

        [Test]
        public void RenderPassNoneEmitsZeroSectionFacesAndKeepsNeighborFacesExposed()
        {
            using (var world = CreateHarnessWithNoneBlocks())
            {
                world.Settings.IsGreedyMeshingEnabled = false;
                world.Set(5, 5, 5, NoneLantern);
                world.Run();
                Assert.AreEqual(0, world.VertexCount, "RenderPass.None block alone must emit 0 section vertices");
                Assert.AreEqual(0, world.IndexCount(RenderPass.Opaque));
                Assert.AreEqual(0, world.IndexCount(RenderPass.Cutout));
                Assert.AreEqual(0, world.IndexCount(RenderPass.Transparent));

                world.Set(5, 4, 5, Stone);
                world.Set(6, 5, 5, Stone);
                world.Run();
                Assert.AreEqual(12, world.FaceCount, "neighboring floor and side Stone blocks must keep all 6 faces exposed against RenderPass.None");
                Assert.AreEqual(48, world.VertexCount);
            }
        }

        [Test]
        public void RenderPassNonePropagatesColoredBlockLightAndRespectsSkylightTransparency()
        {
            using (var world = CreateHarnessWithNoneBlocks())
            {
                // Sealed dark room lit solely by an invisible emitting RenderPass.None lantern.
                world.Fill(new int3(0, 0, 0), new int3(16, 8, 16), Stone);
                world.Fill(new int3(1, 1, 1), new int3(15, 7, 15), Air);
                world.Run();
                int emptyRoomVertexCount = world.VertexCount;
                Assert.AreEqual(0, world.BlockLightAt(6, 3, 5));

                world.Set(5, 3, 5, NoneLantern);
                world.Run();
                int lanternColorIndex = world.Blocks.Table[NoneLantern].LightColorIndex;
                Assert.AreEqual(7, world.BlockLightAt(5, 3, 5));
                Assert.AreEqual(6, world.BlockLightAt(6, 3, 5));
                Assert.AreEqual(4, world.BlockLightAt(8, 3, 5));
                Assert.AreEqual(lanternColorIndex, world.LightColorAt(6, 3, 5));
                Assert.AreEqual(0, world.SkyAt(6, 3, 5));
                Assert.GreaterOrEqual(world.VertexCount, emptyRoomVertexCount, "room walls stay rendered around the RenderPass.None emitter");
            }

            using (var shaftWorld = CreateHarnessWithNoneBlocks())
            {
                shaftWorld.Fill(new int3(0, 0, 0), new int3(16, 10, 16), Stone);
                shaftWorld.Fill(new int3(5, 1, 5), new int3(6, 10, 6), Air);
                shaftWorld.Fill(new int3(9, 1, 9), new int3(10, 10, 10), Air);
                shaftWorld.Set(5, 9, 5, NoneLantern);
                shaftWorld.Set(9, 9, 9, NoneLightBlocker);
                shaftWorld.Run();

                Assert.AreEqual(7, shaftWorld.SkyAt(5, 1, 5), "RenderPass.None with allowsLight=true must pass full skylight");
                Assert.AreEqual(0, shaftWorld.SkyAt(9, 1, 9), "RenderPass.None with allowsLight=false must block skylight");
            }
        }

        [Test]
        public void RenderPassNonePreservesCollidersRaycastAndEditJournalPersistence()
        {
            using (var blocks = CreateTestBlocksWithNone())
            {
                GameObject landscapeObject = Track(new GameObject("NoneLandscape"));
                Landscape landscape = landscapeObject.AddComponent<Landscape>();
                landscape.Registry = blocks.Registry;
                landscape.SectionsPerColumn = 2;
                landscape.ColliderMode = ColliderMode.Boxes;

                landscape.SetBlock(new Vector3Int(4, 2, 4), NoneLantern);
                List<SectionPresenter> sections = landscape.Scheduler.Objects.ToList();
                Assert.AreEqual(1, sections.Count, "collidable RenderPass.None block must keep its section collider alive");
                Assert.IsNull(sections[0].Mesh, "section containing only RenderPass.None blocks must not create a visual Mesh");
                Assert.IsTrue(sections[0].HasColliders);
                BoxCollider[] boxes = sections[0].GameObject.GetComponents<BoxCollider>().Where(box => box.enabled).ToArray();
                Assert.AreEqual(1, boxes.Length);
                Assert.AreEqual(new Vector3(4.5f, 2.5f, 4.5f), boxes[0].center);
                Assert.AreEqual(Vector3.one, boxes[0].size);

                landscape.SetBlock(new Vector3Int(2, 2, 4), NoneLightBlocker);
                var ray = new Ray(new Vector3(0.5f, 2.5f, 4.5f), Vector3.right);

                Assert.IsTrue(landscape.Raycast(ray, 20f, out BlockHit allHit, includeNonCollidable: true));
                Assert.AreEqual(NoneLightBlocker, allHit.BlockId);
                Assert.AreEqual(new Vector3Int(2, 2, 4), allHit.BlockPosition);

                Assert.IsTrue(landscape.Raycast(ray, 20f, out BlockHit collidableHit, includeNonCollidable: false));
                Assert.AreEqual(NoneLantern, collidableHit.BlockId);
                Assert.AreEqual(new Vector3Int(4, 2, 4), collidableHit.BlockPosition);

                var journal = new EditJournal();
                journal.RecordBlock(new int3(4, 2, 4), NoneLantern);
                journal.RecordBlock(new int3(2, 2, 4), NoneLightBlocker);
                byte[] serialized = journal.Save(landscape.Storage);

                var restoredJournal = new EditJournal();
                restoredJournal.Load(serialized);
                using (var restoredStorage = new BlockStorage(2, blocks.Table.Blocks))
                {
                    BlockColumn column = restoredStorage.AddColumn(int2.zero);
                    Assert.IsTrue(restoredJournal.Apply(restoredStorage, column));
                    Assert.AreEqual(NoneLantern, restoredStorage.GetBlock(new int3(4, 2, 4)));
                    Assert.AreEqual(NoneLightBlocker, restoredStorage.GetBlock(new int3(2, 2, 4)));
                }
            }
        }

        [Test]
        public void CutawayLocalYFiltersRaycastWithoutRebuildingSections()
        {
            using (var blocks = new TestBlocks())
            {
                GameObject landscapeObject = Track(new GameObject("CutawayHouse"));
                Landscape landscape = landscapeObject.AddComponent<Landscape>();
                landscape.Registry = blocks.Registry;
                landscape.SectionsPerColumn = 2;

                landscape.Fill(new BoundsInt(3, 1, 3, 5, 1, 5), Stone);
                landscape.SetBlock(new Vector3Int(5, 2, 5), Dirt);
                landscape.Fill(new BoundsInt(3, 5, 3, 5, 1, 5), Stone);

                long buildsBefore = landscape.Scheduler.BuildsFinished;
                var topDownRay = new Ray(new Vector3(5.5f, 10.5f, 5.5f), Vector3.down);

                Assert.IsTrue(landscape.Raycast(topDownRay, 20f, out BlockHit roofHit));
                Assert.AreEqual(new Vector3Int(5, 5, 5), roofHit.BlockPosition);
                Assert.IsFalse(blocks.Registry.IsCutawayKeywordEnabled);

                landscape.CutawayLocalY = 4f;
                Assert.AreEqual(buildsBefore, landscape.Scheduler.BuildsFinished, "setting CutawayLocalY must trigger 0 section rebuilds");
                Assert.AreEqual(0, landscape.Scheduler.QueuedCount);
                Assert.IsTrue(blocks.Registry.IsCutawayKeywordEnabled);

                Assert.IsTrue(landscape.Raycast(topDownRay, 20f, out BlockHit interiorHit));
                Assert.AreEqual(new Vector3Int(5, 2, 5), interiorHit.BlockPosition, "raycast must pass through clipped roof blocks above CutawayLocalY");
                Assert.AreEqual(Dirt, interiorHit.BlockId);

                Assert.IsTrue(landscape.Raycast(topDownRay, 20f, out BlockHit ignoredCutawayHit, ignoreCutaway: true));
                Assert.AreEqual(new Vector3Int(5, 5, 5), ignoredCutawayHit.BlockPosition, "ignoreCutaway=true must still hit roof blocks");

                // Exact boundary: block at y == CutawayLocalY is clipped (only block.y < CutawayLocalY remains hit).
                landscape.CutawayLocalY = 5f;
                Assert.IsTrue(landscape.Raycast(topDownRay, 20f, out BlockHit boundaryHit));
                Assert.AreEqual(new Vector3Int(5, 2, 5), boundaryHit.BlockPosition);

                // NaN sanitizes cleanly to null and restores full raycast hits without section rebuilds.
                landscape.CutawayLocalY = float.NaN;
                Assert.IsNull(landscape.CutawayLocalY);
                Assert.IsFalse(blocks.Registry.IsCutawayKeywordEnabled);
                Assert.AreEqual(buildsBefore, landscape.Scheduler.BuildsFinished, "clearing CutawayLocalY must trigger 0 section rebuilds");
                Assert.IsTrue(landscape.Raycast(topDownRay, 20f, out BlockHit restoredRoofHit));
                Assert.AreEqual(new Vector3Int(5, 5, 5), restoredRoofHit.BlockPosition);
            }
        }

        [Test]
        public void CutawayRegistryRefCountTracksMultipleLandscapesAndTransformedRaycast()
        {
            using (var blocks = new TestBlocks())
            {
                GameObject firstObject = Track(new GameObject("FirstHouse"));
                firstObject.transform.SetPositionAndRotation(new Vector3(10f, 5f, -4f), Quaternion.Euler(0f, 90f, 0f));
                Landscape first = firstObject.AddComponent<Landscape>();
                first.Registry = blocks.Registry;
                first.SectionsPerColumn = 2;
                first.SetBlock(new Vector3Int(2, 1, 2), Stone);
                first.SetBlock(new Vector3Int(2, 5, 2), Dirt);

                GameObject secondObject = Track(new GameObject("SecondHouse"));
                Landscape second = secondObject.AddComponent<Landscape>();
                second.Registry = blocks.Registry;
                second.SectionsPerColumn = 2;
                second.SetBlock(new Vector3Int(1, 1, 1), Stone);

                first.CutawayLocalY = 4f;
                second.CutawayLocalY = 3f;
                Assert.IsTrue(blocks.Registry.IsCutawayKeywordEnabled);

                Vector3 aboveRoof = first.BlockToWorld(new Vector3Int(2, 8, 2));
                Assert.IsTrue(first.Raycast(new Ray(aboveRoof, Vector3.down), 20f, out BlockHit transformedHit));
                Assert.AreEqual(new Vector3Int(2, 1, 2), transformedHit.BlockPosition);

                first.CutawayLocalY = null;
                Assert.IsTrue(blocks.Registry.IsCutawayKeywordEnabled, "second landscape still holds active cutaway reference");

                Object.DestroyImmediate(secondObject);
                Assert.IsFalse(blocks.Registry.IsCutawayKeywordEnabled, "destroying last cutaway landscape must disable shared keyword");
            }
        }

        private static TestBlocks CreateTestBlocksWithNone()
        {
            var blocks = new TestBlocks();
            BlockDefinition lantern = blocks.Block(
                "NoneLantern",
                NoneLantern,
                RenderPass.None,
                allowsLight: true,
                emissionLevel: 7,
                lightColor: Color.yellow,
                isCollidable: true);
            BlockDefinition blocker = blocks.Block(
                "NoneLightBlocker",
                NoneLightBlocker,
                RenderPass.None,
                allowsLight: false,
                emissionLevel: 0,
                isCollidable: false);

            var extended = new List<BlockDefinition>(blocks.Registry.blocks) { lantern, blocker };
            blocks.Registry.blocks = extended.ToArray();
            blocks.Table.Dispose();
            blocks.Table = blocks.Registry.Bake(Allocator.Persistent);
            return blocks;
        }

        private BuildHarness CreateHarnessWithNoneBlocks()
        {
            return new BuildHarness(4, registry =>
            {
                BlockDefinition lantern = Track(ScriptableObject.CreateInstance<BlockDefinition>());
                lantern.name = "NoneLantern";
                lantern.id = NoneLantern;
                lantern.renderPass = RenderPass.None;
                lantern.allowsLight = true;
                lantern.emissionLevel = 7;
                lantern.lightColor = Color.yellow;
                lantern.isCollidable = true;

                BlockDefinition blocker = Track(ScriptableObject.CreateInstance<BlockDefinition>());
                blocker.name = "NoneLightBlocker";
                blocker.id = NoneLightBlocker;
                blocker.renderPass = RenderPass.None;
                blocker.allowsLight = false;
                blocker.emissionLevel = 0;
                blocker.isCollidable = false;

                var extended = new List<BlockDefinition>(registry.blocks) { lantern, blocker };
                registry.blocks = extended.ToArray();
            });
        }

        private T Track<T>(T asset) where T : Object
        {
            _created.Add(asset);
            return asset;
        }
    }
}
