using System.Collections;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Props;
using UnityEngine;
using UnityEngine.TestTools;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Play Mode tests verifying BlockyProp GPU-instanced material sharing, cutaway sync, and deterministic teardown.</summary>
    public class BlockyPropPlayModeTests
    {
        [UnityTest]
        public IEnumerator BlockyPropsWithDifferentModelsShareOneInstancedMaterialAndUploadGpuOnlyMesh()
        {
            VoxelModelAsset crateModel = CreateSolidModel("PlayModeCrate", 8, 8, 8, new Color32(168, 119, 76, 255));
            VoxelModelAsset lanternModel = CreateHollowLanternModel("PlayModeLantern");

            GameObject firstObject = new GameObject("FirstProp");
            GameObject secondObject = new GameObject("SecondProp");
            try
            {
                BlockyProp firstProp = firstObject.AddComponent<BlockyProp>();
                BlockyProp secondProp = secondObject.AddComponent<BlockyProp>();
                firstProp.Model = crateModel;
                secondProp.Model = lanternModel;
                firstProp.TintColor = Color.white;
                secondProp.TintColor = new Color(1f, 0.9f, 0.7f, 1f);
                secondProp.SetLighting(0.75f, new Color(1f, 0.55f, 0.15f, 1f));
                yield return null;

                Assert.IsNotNull(firstProp.ActiveMesh);
                Assert.IsNotNull(secondProp.ActiveMesh);
                Assert.AreEqual(24, firstProp.ActiveMesh.vertexCount, "uniform 8x8x8 crate must greedy-merge to 6 quads (24 verts)");
                Assert.Greater(secondProp.ActiveMesh.vertexCount, 24);

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsFalse(firstProp.ActiveMesh.isReadable, "Play Mode runtime prop mesh must drop CPU copy after GPU upload");
                    Assert.IsFalse(secondProp.ActiveMesh.isReadable);

                    MeshRenderer firstRenderer = firstObject.GetComponent<MeshRenderer>();
                    MeshRenderer secondRenderer = secondObject.GetComponent<MeshRenderer>();
                    Assert.IsNotNull(firstRenderer.sharedMaterial);
                    Assert.AreSame(
                        firstRenderer.sharedMaterial,
                        secondRenderer.sharedMaterial,
                        "props with different VoxelModelAssets must share one GPU-instanced material");
                    Assert.IsTrue(firstRenderer.sharedMaterial.enableInstancing);

                    var firstBlock = new MaterialPropertyBlock();
                    var secondBlock = new MaterialPropertyBlock();
                    firstRenderer.GetPropertyBlock(firstBlock);
                    secondRenderer.GetPropertyBlock(secondBlock);
                    Assert.AreEqual(Color.white, firstBlock.GetColor("_BaseColor"));
                    Assert.AreEqual(new Color(1f, 0.9f, 0.7f, 1f), secondBlock.GetColor("_BaseColor"));
                }

                // Deterministic teardown on disable releases transient mesh and re-enabling rebuilds cleanly.
                firstProp.enabled = false;
                Assert.IsNull(firstProp.ActiveMesh);
                Assert.IsNull(firstObject.GetComponent<MeshFilter>().sharedMesh);

                firstProp.enabled = true;
                yield return null;
                Assert.IsNotNull(firstProp.ActiveMesh);
                Assert.AreEqual(24, firstProp.ActiveMesh.vertexCount);
            }
            finally
            {
                Object.Destroy(firstObject);
                Object.Destroy(secondObject);
                Object.Destroy(crateModel);
                Object.Destroy(lanternModel);
                BlockyProp.ClearSharedMaterials();
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator BlockyPropSupportsPrebakedMeshAndFollowsLandscapeCutaway()
        {
            VoxelModelAsset model = CreateSolidModel("PlayModeWorkbench", 8, 8, 8, new Color32(150, 110, 72, 255));
            VoxelBuildSettings bakeSettings = VoxelBuildSettings.Default;
            bakeSettings.ShouldMarkNoLongerReadable = false;
            Mesh prebakedMesh = VoxelMeshBuilder.Build(model, bakeSettings);

            BlockDefinition stone = ScriptableObject.CreateInstance<BlockDefinition>();
            stone.id = 1;
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.blocks = new[] { stone };

            GameObject landscapeObject = new GameObject("CutawayLandscape");
            GameObject propObject = new GameObject("PrebakedProp");
            propObject.transform.position = new Vector3(0f, 1f, 0f);
            try
            {
                Landscape landscape = landscapeObject.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SetBlock(new Vector3Int(0, 0, 0), stone);
                landscape.CompleteRebuilds();

                BlockyProp prop = propObject.AddComponent<BlockyProp>();
                prop.PrebakedMesh = prebakedMesh;
                prop.CutawayLandscape = landscape;
                yield return null;

                MeshFilter filter = propObject.GetComponent<MeshFilter>();
                MeshRenderer renderer = propObject.GetComponent<MeshRenderer>();
                Assert.AreSame(prebakedMesh, prop.ActiveMesh);
                Assert.AreSame(prebakedMesh, filter.sharedMesh);

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsNotNull(renderer.sharedMaterial);
                    Assert.IsFalse(renderer.sharedMaterial.IsKeywordEnabled(BlockyProp.CutawayKeyword));
                }

                landscape.CutawayLocalY = 3.5f;
                yield return null;

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsTrue(renderer.sharedMaterial.IsKeywordEnabled(BlockyProp.CutawayKeyword));
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    Vector4 cutawayParams = block.GetVector("_BlockyCutawayParams");
                    Assert.AreEqual(1f, cutawayParams.y, 1e-4f);
                    Assert.AreEqual(2.5f, cutawayParams.w, 1e-4f, "prop at local Y = 1 must offset landscape CutawayLocalY = 3.5 to 2.5");
                }

                landscape.CutawayLocalY = null;
                yield return null;

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsFalse(renderer.sharedMaterial.IsKeywordEnabled(BlockyProp.CutawayKeyword));
                }

                // Disabling a prebaked prop must not destroy the caller-owned prebaked Mesh asset.
                prop.enabled = false;
                Assert.IsTrue(prebakedMesh != null);
                Assert.AreSame(prebakedMesh, prop.ActiveMesh);
            }
            finally
            {
                Object.Destroy(propObject);
                Object.Destroy(landscapeObject);
                Object.Destroy(prebakedMesh);
                Object.Destroy(model);
                Object.Destroy(registry);
                Object.Destroy(stone);
                BlockyProp.ClearSharedMaterials();
            }
            yield return null;
        }

        private static VoxelModelAsset CreateSolidModel(string assetName, int sizeX, int sizeY, int sizeZ, Color32 color)
        {
            VoxelModelAsset model = VoxelModelAsset.Create(sizeX, sizeY, sizeZ);
            model.name = assetName;
            model.Palette = new[] { new Color32(0, 0, 0, 0), color };
            for (int y = 0; y < sizeY; y++)
            {
                for (int z = 0; z < sizeZ; z++)
                {
                    for (int x = 0; x < sizeX; x++)
                    {
                        model.SetVoxel(x, y, z, 1);
                    }
                }
            }
            return model;
        }

        private static VoxelModelAsset CreateHollowLanternModel(string assetName)
        {
            VoxelModelAsset model = VoxelModelAsset.Create(6, 6, 6);
            model.name = assetName;
            model.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(68, 72, 82, 255),
                new Color32(255, 200, 90, 255),
            };
            for (int y = 0; y < 6; y++)
            {
                for (int z = 0; z < 6; z++)
                {
                    for (int x = 0; x < 6; x++)
                    {
                        bool isCap = y == 0 || y == 5;
                        bool isCornerPost = (x == 0 || x == 5) && (z == 0 || z == 5);
                        bool isCore = x >= 2 && x <= 3 && y >= 2 && y <= 3 && z >= 2 && z <= 3;
                        if (isCap || isCornerPost)
                        {
                            model.SetVoxel(x, y, z, 1);
                        }
                        else if (isCore)
                        {
                            model.SetVoxel(x, y, z, 2);
                        }
                    }
                }
            }
            return model;
        }
    }
}
