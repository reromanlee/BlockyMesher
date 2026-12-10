using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Generation;
using reromanlee.BlockyMesher.Rendering;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Opt-in showcase renderer exporting PNG snapshots to BlockyMesherPreviews for visual verification.</summary>
    [Explicit, Category("Preview")]
    public class PreviewRenderer
    {
        private const ushort Stone = 1;
        private const ushort Grass = 2;
        private const ushort Dirt = 3;
        private const ushort Planks = 4;
        private const ushort Glass = 5;
        private const ushort Leaves = 6;
        private const ushort RedLamp = 7;
        private const ushort BlueLamp = 8;
        private const ushort WarmLamp = 9;
        private const ushort Log = 10;
        private const ushort Chalk = 11;

        private static readonly Color Sky = new Color(0.55f, 0.72f, 0.95f);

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
        }

        [Test]
        public void RenderPreviews()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Preview rendering requires a graphics device.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Sky;
            RenderSettings.fogStartDistance = 45f;
            RenderSettings.fogEndDistance = 120f;
            BlockLighting.SkyColor = new Color(1f, 0.97f, 0.9f);

            var landscapeObject = new GameObject("Preview Landscape");
            _created.Add(landscapeObject);
            Landscape landscape = landscapeObject.AddComponent<Landscape>();
            landscape.Registry = CreateRegistry();
            landscape.SectionsPerColumn = 3;
            landscape.IsSolidBelowWorld = true;

            var watch = Stopwatch.StartNew();
            Landscape.EditBatch batch = landscape.BatchEdits();
            BuildWorld(landscape);
            long editingMilliseconds = watch.ElapsedMilliseconds;
            long beforeBuilds = landscape.Scheduler.BuildsFinished;
            batch.Dispose();
            Debug.Log($"Edits took {editingMilliseconds} ms, then {landscape.Scheduler.BuildsFinished - beforeBuilds} sections built in {watch.ElapsedMilliseconds - editingMilliseconds} ms");

            landscape.ShowCrack(new Vector3Int(-19, 9, -19), 0.7f);
            string folder = Path.GetFullPath("BlockyMesherPreviews");
            Directory.CreateDirectory(folder);
            RenderSnapshot(folder, "overview", new Vector3(-13f, 25f, -17f), new Vector3(9f, 10f, 8f));
            RenderSnapshot(folder, "overhang", new Vector3(6f, 12.5f, -0.5f), new Vector3(6f, 10f, 6f));
            RenderSnapshot(folder, "house", new Vector3(17.5f, 11.6f, 3.4f), new Vector3(17.5f, 10.5f, 8f));
            RenderSnapshot(folder, "closeup", new Vector3(11.5f, 17f, -4.5f), new Vector3(16f, 10f, 3f));
            RenderSnapshot(folder, "crack", new Vector3(-20.8f, 11.2f, -21.2f), new Vector3(-18.5f, 9.5f, -18.5f));
            RenderSnapshot(folder, "ao", new Vector3(-21f, 15f, -24f), new Vector3(-16f, 9f, -16f));
            Debug.Log($"Previews written to {folder}");
        }

        [Test]
        public void RenderStreamedTerrain()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Preview rendering requires a graphics device.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Sky;
            RenderSettings.fogStartDistance = 50f;
            RenderSettings.fogEndDistance = 100f;
            BlockLighting.SkyColor = new Color(1f, 0.97f, 0.9f);

            BlockRegistry registry = CreateRegistry();
            NoiseTerrainStep terrain = ScriptableObject.CreateInstance<NoiseTerrainStep>();
            _created.Add(terrain);
            terrain.surfaceBlock = registry.blocks[Grass - 1];
            terrain.subsurfaceBlock = registry.blocks[Dirt - 1];
            terrain.stoneBlock = registry.blocks[Stone - 1];
            terrain.baseHeightBlocks = 40;
            terrain.amplitudeBlocks = 18f;
            terrain.horizontalScaleBlocks = 80f;
            terrain.hasCaves = true;

            TerrainGenerator generator = ScriptableObject.CreateInstance<TerrainGenerator>();
            _created.Add(generator);
            generator.steps = new GenerationStep[] { terrain };
            generator.seed = 12345;

            var world = new GameObject("Streamed World");
            _created.Add(world);
            Landscape landscape = world.AddComponent<Landscape>();
            landscape.Registry = registry;
            landscape.SectionsPerColumn = 6;
            landscape.IsSolidBelowWorld = true;

            LandscapeStreamer streamer = world.AddComponent<LandscapeStreamer>();
            streamer.Generator = generator;
            streamer.ViewRadiusColumns = 6;

            var player = new GameObject("Player");
            _created.Add(player);
            player.transform.position = new Vector3(8f, 70f, 8f);
            streamer.FocusPoints.Add(player.transform);
            streamer.Attach();

            var cloudsObject = new GameObject("Streamed Clouds");
            _created.Add(cloudsObject);
            CloudLayer clouds = cloudsObject.AddComponent<CloudLayer>();
            clouds.CloudPattern = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.reromanlee.blockymesher/Runtime/Clouds/Textures/CloudPattern.png");
            clouds.FocusTarget = player.transform;
            clouds.RenderMode = CloudRenderMode.Volumetric;
            clouds.AltitudeMeters = 84f;
            clouds.CellSizeMeters = 6.5f;
            clouds.ThicknessMeters = 2.6f;
            clouds.ViewRadiusCells = 30;
            clouds.Opacity = 0.85f;
            clouds.DirectionalShading = 1f;
            clouds.FadeStartFraction = 0.65f;
            clouds.Step(92f);

            try
            {
                var watch = Stopwatch.StartNew();
                streamer.LoadEverything();
                Debug.Log($"Streamed {streamer.LoadedColumnCount} columns and built {landscape.Scheduler.BuildsFinished} sections in {watch.ElapsedMilliseconds} ms; {landscape.Scheduler.Objects.Count} sections rendered");

                string folder = Path.GetFullPath("BlockyMesherPreviews");
                Directory.CreateDirectory(folder);
                RenderSnapshot(folder, "streamed", new Vector3(8f, 70f, 8f), new Vector3(68f, 54f, 72f));
                RenderSnapshot(folder, "terrain-clouds", new Vector3(6f, 62f, 6f), new Vector3(66f, 59f, 70f), 60f);

                var ground = new Vector3Int(8, landscape.HeightBlocks - 1, 8);
                while (ground.y > 0 && landscape.GetBlock(ground) == 0)
                {
                    ground.y--;
                }
                RenderSnapshot(folder, "streamed-ground", ground + new Vector3(0.5f, 2.7f, 0.5f), ground + new Vector3(40f, 10f, 25f));

                if (FindCave(landscape, out Vector3Int cave))
                {
                    landscape.SetBlock(cave + new Vector3Int(2, 0, 0), WarmLamp);
                    landscape.CompleteRebuilds();
                    RenderSnapshot(folder, "cave", cave + new Vector3(-1.5f, 0.6f, 0.5f), cave + new Vector3(3f, 0f, 0.5f));
                }
                Debug.Log($"Previews written to {folder}");
            }
            finally
            {
                streamer.Detach();
            }
        }

        [Test]
        public void RenderItemsShowcase()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Preview rendering requires a graphics device.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Sky;
            RenderSettings.fogStartDistance = 28f;
            RenderSettings.fogEndDistance = 85f;
            BlockLighting.SkyColor = new Color(1f, 0.98f, 0.94f);

            var pedestalObject = new GameObject("Item Pedestal Landscape");
            _created.Add(pedestalObject);
            Landscape landscape = pedestalObject.AddComponent<Landscape>();
            landscape.Registry = CreateRegistry();
            landscape.SectionsPerColumn = 2;
            landscape.IsSolidBelowWorld = true;

            using (landscape.BatchEdits())
            {
                landscape.Fill(new BoundsInt(-12, 0, -12, 24, 6, 24), Stone);
                landscape.Fill(new BoundsInt(-12, 6, -12, 24, 2, 24), Dirt);
                landscape.Fill(new BoundsInt(-12, 8, -12, 24, 1, 24), Grass);
                // Clean elevated stone gallery plinth
                landscape.Fill(new BoundsInt(-5, 9, -2, 10, 1, 5), Stone);
                landscape.Fill(new BoundsInt(-4, 9, -1, 8, 1, 3), Planks);
                landscape.SetBlock(new Vector3Int(-5, 10, 2), WarmLamp);
                landscape.SetBlock(new Vector3Int(4, 10, 2), WarmLamp);
            }

            string sampleTexturesRoot = Path.GetFullPath(Path.Combine("Packages", "com.reromanlee.blockymesher", "Samples~", "ItemShowcase", "Textures"));
            if (!Directory.Exists(sampleTexturesRoot))
            {
                sampleTexturesRoot = Path.GetFullPath(Path.Combine("..", "UnityPackage", "Samples~", "ItemShowcase", "Textures"));
            }

            Texture2D diamondSword = LoadSampleTexture(Path.Combine(sampleTexturesRoot, "DiamondSword.png"));
            Texture2D ironPickaxe = LoadSampleTexture(Path.Combine(sampleTexturesRoot, "IronPickaxe.png"));
            Texture2D torch = LoadSampleTexture(Path.Combine(sampleTexturesRoot, "Torch.png"));
            Texture2D rubySword32 = LoadSampleTexture(Path.Combine(sampleTexturesRoot, "RubySword32.png"));
            Texture2D itemAtlas = LoadSampleTexture(Path.Combine(sampleTexturesRoot, "ItemAtlas.png"));

            SpawnPreviewItem("DiamondSword", diamondSword, null, new Vector3(-2.1f, 10.85f, 0.2f), Quaternion.Euler(0f, -26f, 0f), 1.35f, Color.black);
            SpawnPreviewItem("IronPickaxe", ironPickaxe, null, new Vector3(-0.7f, 10.85f, 0.35f), Quaternion.Euler(0f, 22f, 0f), 1.35f, Color.black);
            SpawnPreviewItem("Torch", torch, null, new Vector3(0.65f, 10.82f, 0.35f), Quaternion.Euler(0f, -18f, 0f), 1.25f, new Color(1f, 0.72f, 0.3f, 1f));
            SpawnPreviewItem("RubySword32", rubySword32, null, new Vector3(2.05f, 10.9f, 0.2f), Quaternion.Euler(0f, 28f, 0f), 1.42f, Color.black);

            if (itemAtlas != null && itemAtlas.width >= 32 && itemAtlas.height >= 32)
            {
                Sprite emerald = Sprite.Create(itemAtlas, new Rect(0f, 16f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
                Sprite goldIngot = Sprite.Create(itemAtlas, new Rect(16f, 16f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
                Sprite apple = Sprite.Create(itemAtlas, new Rect(0f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
                Sprite key = Sprite.Create(itemAtlas, new Rect(16f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
                _created.Add(emerald);
                _created.Add(goldIngot);
                _created.Add(apple);
                _created.Add(key);

                SpawnPreviewItem("Emerald", null, emerald, new Vector3(-1.65f, 11.95f, 1.35f), Quaternion.Euler(0f, -22f, 0f), 0.92f, new Color(0.08f, 0.26f, 0.14f, 1f));
                SpawnPreviewItem("GoldIngot", null, goldIngot, new Vector3(-0.55f, 11.95f, 1.35f), Quaternion.Euler(0f, 18f, 0f), 0.92f, Color.black);
                SpawnPreviewItem("Apple", null, apple, new Vector3(0.55f, 11.95f, 1.35f), Quaternion.Euler(0f, -20f, 0f), 0.92f, Color.black);
                SpawnPreviewItem("CrystalKey", null, key, new Vector3(1.65f, 11.95f, 1.35f), Quaternion.Euler(0f, 24f, 0f), 0.92f, new Color(0.24f, 0.22f, 0.62f, 1f));
            }

            var cloudsObject = new GameObject("Gallery Clouds");
            _created.Add(cloudsObject);
            CloudLayer clouds = cloudsObject.AddComponent<CloudLayer>();
            clouds.CloudPattern = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.reromanlee.blockymesher/Runtime/Clouds/Textures/CloudPattern.png");
            clouds.RenderMode = CloudRenderMode.Volumetric;
            clouds.AltitudeMeters = 32f;
            clouds.CellSizeMeters = 6f;
            clouds.ThicknessMeters = 2.2f;
            clouds.ViewRadiusCells = 20;
            clouds.Opacity = 0.8f;
            clouds.Step(4f);

            string folder = Path.GetFullPath("BlockyMesherPreviews");
            Directory.CreateDirectory(folder);
            RenderSnapshot(folder, "items", new Vector3(-0.05f, 11.45f, -5.65f), new Vector3(0f, 11.2f, 0.45f), 46f);
            Debug.Log($"Item showcase preview written to {folder}");
        }

        [Test]
        public void RenderRaftShowcase()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Preview rendering requires a graphics device.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Sky;
            RenderSettings.fogStartDistance = 60f;
            RenderSettings.fogEndDistance = 160f;
            BlockLighting.SkyColor = Color.white;

            string waterTexturePath = Path.GetFullPath(Path.Combine("Packages", "com.reromanlee.blockymesher", "Samples~", "Raft", "Water.png"));
            if (!File.Exists(waterTexturePath))
            {
                waterTexturePath = Path.GetFullPath(Path.Combine("..", "UnityPackage", "Samples~", "Raft", "Water.png"));
            }

            Texture2D rawWaterTexture = LoadSampleTexture(waterTexturePath);
            var grayscaleWaterTexture = new Texture2D(rawWaterTexture.width, rawWaterTexture.height, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 8,
            };
            Color[] rawPixels = rawWaterTexture.GetPixels();
            grayscaleWaterTexture.SetPixels(rawPixels);
            grayscaleWaterTexture.Apply(true, false);
            _created.Add(grayscaleWaterTexture);

            var waterTexture = new Texture2D(rawWaterTexture.width, rawWaterTexture.height, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 8,
            };
            var oceanTint = new Color(0.21f, 0.50f, 0.74f, 1f);
            for (int index = 0; index < rawPixels.Length; index++)
            {
                rawPixels[index] *= oceanTint;
            }
            waterTexture.SetPixels(rawPixels);
            waterTexture.Apply(true, false);
            _created.Add(waterTexture);

            GameObject waterPlane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            _created.Add(waterPlane);
            waterPlane.name = "Preview Water";
            waterPlane.transform.position = Vector3.zero;
            waterPlane.transform.localScale = new Vector3(40f, 1f, 40f);
            Shader waterShader = Shader.Find("reromanlee/BlockyMesher/Samples/Water");
            bool usesSampleWaterShader = waterShader != null;
            if (waterShader == null)
            {
                waterShader = Shader.Find("Unlit/Texture");
            }
            if (waterShader == null)
            {
                waterShader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            var waterMaterial = new Material(waterShader);
            _created.Add(waterMaterial);
            if (usesSampleWaterShader)
            {
                waterMaterial.SetTexture("_BaseMap", grayscaleWaterTexture);
                waterMaterial.SetTextureScale("_BaseMap", new Vector2(400f, 400f));
                waterMaterial.SetColor("_BaseColor", oceanTint);
                waterMaterial.SetFloat("_DetailScale", 0.618f);
                waterMaterial.SetFloat("_DetailBlend", 0.5f);
                waterMaterial.SetFloat("_SubBiomeTint", 0.12f);
            }
            else
            {
                waterMaterial.SetTexture("_MainTex", waterTexture);
                waterMaterial.SetTextureScale("_MainTex", new Vector2(400f, 400f));
                if (waterMaterial.HasProperty("_BaseMap"))
                {
                    waterMaterial.SetTexture("_BaseMap", waterTexture);
                    waterMaterial.SetTextureScale("_BaseMap", new Vector2(400f, 400f));
                }
            }
            waterPlane.GetComponent<MeshRenderer>().sharedMaterial = waterMaterial;

            var raftObject = new GameObject("Preview Raft");
            _created.Add(raftObject);
            raftObject.transform.position = new Vector3(-4.5f, 0.15f, -3f);
            Landscape raft = raftObject.AddComponent<Landscape>();
            raft.Registry = CreateRegistry();
            raft.SectionsPerColumn = 1;
            raft.IsSolidBelowWorld = false;

            using (raft.BatchEdits())
            {
                raft.Fill(new BoundsInt(0, 0, 0, 9, 1, 6), Log);
                raft.Fill(new BoundsInt(4, 1, 1, 5, 3, 4), Planks);
                raft.Fill(new BoundsInt(5, 1, 2, 3, 2, 2), 0);
                raft.Fill(new BoundsInt(4, 1, 2, 1, 2, 2), 0);
                raft.SetBlock(new Vector3Int(6, 2, 1), Glass);
                raft.SetBlock(new Vector3Int(8, 2, 2), Glass);
                raft.SetBlock(new Vector3Int(8, 2, 3), Glass);
                raft.Fill(new BoundsInt(3, 4, 0, 7, 1, 6), Planks);
                raft.Fill(new BoundsInt(1, 1, 4, 1, 6, 1), Log);
                raft.SetBlock(new Vector3Int(1, 7, 4), RedLamp);
                raft.SetBlock(new Vector3Int(1, 1, 1), BlueLamp);
            }

            string folder = Path.GetFullPath("BlockyMesherPreviews");
            Directory.CreateDirectory(folder);
            RenderSnapshot(folder, "raft", new Vector3(-8.2f, 9.5f, -13.8f), new Vector3(0.2f, 2.5f, 0.2f), 50f);
            Debug.Log($"Raft preview written to {folder}");
        }

        private Texture2D LoadSampleTexture(string path)
        {
            Assert.That(File.Exists(path), Is.True, $"Expected sample item texture at {path}");
            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            Assert.That(tex.LoadImage(bytes, false), Is.True);
            tex.Apply(false, false);
            _created.Add(tex);
            return tex;
        }

        private void SpawnPreviewItem(string itemName, Texture2D sourceTexture, Sprite sourceSprite, Vector3 position, Quaternion rotation, float uniformScale, Color blockLight)
        {
            var holder = new GameObject(itemName);
            _created.Add(holder);
            holder.transform.SetPositionAndRotation(position, rotation);
            holder.transform.localScale = Vector3.one * uniformScale;

            BlockyItem item = holder.AddComponent<BlockyItem>();
            if (sourceSprite != null)
            {
                item.Sprite = sourceSprite;
            }
            else
            {
                item.Texture = sourceTexture;
            }
            item.BlockLightColor = blockLight;
            item.DirectionalShading = 0.55f;
        }

        private static bool FindCave(Landscape landscape, out Vector3Int cave)
        {
            for (int radius = 0; radius < 40; radius++)
            {
                for (int z = -radius; z <= radius; z++)
                {
                    for (int x = -radius; x <= radius; x++)
                    {
                        for (int y = 12; y < 40; y++)
                        {
                            cave = new Vector3Int(x, y, z);
                            if (landscape.GetBlock(cave) != 0 || landscape.GetBlock(cave + Vector3Int.up * 6) == 0)
                            {
                                continue;
                            }
                            bool isRoomy = true;
                            for (int dx = -1; dx <= 3 && isRoomy; dx++)
                            {
                                isRoomy = landscape.GetBlock(cave + new Vector3Int(dx, 0, 0)) == 0
                                    && landscape.GetBlock(cave + new Vector3Int(dx, 1, 0)) == 0;
                            }
                            if (isRoomy)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            cave = default;
            return false;
        }

        private static void BuildWorld(Landscape landscape)
        {
            void Fill(int3 min, int3 max, ushort blockId)
            {
                landscape.Fill(new BoundsInt(min.x, min.y, min.z, max.x - min.x, max.y - min.y, max.z - min.z), blockId);
            }

            void Set(int x, int y, int z, ushort blockId)
            {
                landscape.SetBlock(new Vector3Int(x, y, z), blockId);
            }

            for (int z = -24; z < 40; z++)
            {
                for (int x = -24; x < 40; x++)
                {
                    int height = TerrainHeight(x, z);
                    Fill(new int3(x, 0, z), new int3(x + 1, height - 3, z + 1), Stone);
                    Fill(new int3(x, height - 3, z), new int3(x + 1, height, z + 1), Dirt);
                    Set(x, height, z, Grass);
                }
            }

            Fill(new int3(-1, 0, -1), new int3(13, 9, 11), Dirt);
            Fill(new int3(-1, 9, -1), new int3(13, 10, 11), Grass);
            Fill(new int3(-1, 10, -1), new int3(13, 30, 11), 0);
            Fill(new int3(1, 16, 1), new int3(11, 17, 9), Stone);
            int2[] pillars = { new int2(1, 1), new int2(10, 1), new int2(1, 8), new int2(10, 8) };
            for (int index = 0; index < pillars.Length; index++)
            {
                int2 pillar = pillars[index];
                Fill(new int3(pillar.x, 0, pillar.y), new int3(pillar.x + 1, 16, pillar.y + 1), Stone);
            }
            Set(8, 10, 6, WarmLamp);

            // Plain pad with single block, 2 x 2 block, and L-shape showcasing ambient occlusion.
            Fill(new int3(-22, 0, -22), new int3(-10, 9, -10), Chalk);
            Fill(new int3(-22, 9, -22), new int3(-10, 30, -10), 0);
            Set(-19, 9, -19, Chalk);
            Fill(new int3(-16, 9, -19), new int3(-14, 11, -17), Chalk);
            Fill(new int3(-19, 9, -14), new int3(-13, 10, -13), Chalk);
            Fill(new int3(-19, 9, -16), new int3(-18, 10, -14), Chalk);

            const int floorY = 9;
            Fill(new int3(13, 0, 1), new int3(23, floorY + 1, 11), Stone);
            Fill(new int3(13, floorY + 1, 1), new int3(23, 30, 11), 0);
            Fill(new int3(14, floorY + 1, 2), new int3(21, floorY + 5, 9), Planks);
            Fill(new int3(15, floorY + 1, 3), new int3(20, floorY + 4, 8), 0);
            Fill(new int3(17, floorY + 1, 2), new int3(18, floorY + 3, 3), 0);
            Fill(new int3(14, floorY + 2, 4), new int3(15, floorY + 3, 7), Glass);
            Set(15, floorY + 2, 7, RedLamp);
            Set(19, floorY + 2, 7, BlueLamp);

            int groundY = TerrainHeight(-5, 12);
            Fill(new int3(-7, groundY + 4, 10), new int3(-2, groundY + 7, 15), Leaves);
            Fill(new int3(-5, groundY + 1, 12), new int3(-4, groundY + 6, 13), Log);
        }

        private static int TerrainHeight(int x, int z)
        {
            return 8 + (int)math.round(2.5f * math.sin(x / 6f) + 2f * math.cos(z / 7f) + math.sin((x + z) / 9f));
        }

        private void RenderSnapshot(string folder, string fileName, Vector3 position, Vector3 target, float fieldOfView = 60f)
        {
            var cameraObject = new GameObject("Preview Camera");
            _created.Add(cameraObject);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Sky;
            camera.fieldOfView = fieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 400f;

            var renderTexture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            _created.Add(renderTexture);
            _created.Add(image);
            camera.targetTexture = renderTexture;
            camera.Render();

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = renderTexture;
            image.ReadPixels(new Rect(0f, 0f, 1280f, 720f), 0, 0);
            RenderTexture.active = previous;
            camera.targetTexture = null;
            File.WriteAllBytes(Path.Combine(folder, fileName + ".png"), image.EncodeToPNG());
        }

        private BlockRegistry CreateRegistry()
        {
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            _created.Add(registry);
            registry.textures = CreateTextures();
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            BlockDefinition stone = Block("Stone", Stone, new FaceTextureIndices(0));
            stone.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.RotateAndMirror,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.All,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0.04f,
            };
            stone.subBiomeTint = CreateTint(
                BlockFaceMask.All,
                new Color(0.88f, 0.92f, 0.98f),
                new Color(0.98f, 0.98f, 0.98f),
                new Color(1f, 0.95f, 0.88f),
                0.5f,
                30f,
                0.35f);

            BlockDefinition grass = Block("Grass", Grass, new FaceTextureIndices(2, 1, 3));
            grass.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.MirrorHorizontal,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.TopBottom,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0.03f,
            };
            grass.subBiomeTint = CreateTint(
                BlockFaceMask.Up,
                new Color(0.82f, 1f, 0.84f),
                new Color(0.96f, 1f, 0.90f),
                new Color(1f, 0.92f, 0.64f),
                0.85f,
                28f,
                0f);

            BlockDefinition dirt = Block("Dirt", Dirt, new FaceTextureIndices(3));
            dirt.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.RotateAndMirror,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.All,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0.035f,
            };
            dirt.subBiomeTint = CreateTint(
                BlockFaceMask.All,
                new Color(0.90f, 0.88f, 0.86f),
                new Color(1f, 0.98f, 0.95f),
                new Color(1f, 0.93f, 0.85f),
                0.55f,
                22f,
                0.25f);

            BlockDefinition leaves = Block("Leaves", Leaves, new FaceTextureIndices(6), RenderPass.Cutout);
            leaves.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.RotateAndMirror,
                hasTexelOffset = false,
                texelOffsetFaces = BlockFaceMask.All,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0.05f,
            };
            leaves.subBiomeTint = CreateTint(
                BlockFaceMask.All,
                new Color(0.78f, 0.98f, 0.82f),
                new Color(0.95f, 1f, 0.88f),
                new Color(1f, 0.94f, 0.68f),
                0.8f,
                24f,
                0.2f);

            registry.isTextureVariationEnabled = true;
            registry.isSubBiomeTintEnabled = true;
            registry.blocks = new[]
            {
                stone,
                grass,
                dirt,
                Block("Planks", Planks, new FaceTextureIndices(4)),
                Block("Glass", Glass, new FaceTextureIndices(5), RenderPass.Cutout, allowsLight: true, hidesSame: true),
                leaves,
                Block("Red Lamp", RedLamp, new FaceTextureIndices(7), emissionLevel: 7, lightColor: new Color(1f, 0.25f, 0.2f)),
                Block("Blue Lamp", BlueLamp, new FaceTextureIndices(8), emissionLevel: 7, lightColor: new Color(0.25f, 0.45f, 1f)),
                Block("Warm Lamp", WarmLamp, new FaceTextureIndices(9), emissionLevel: 7, lightColor: new Color(1f, 0.7f, 0.35f)),
                Block("Log", Log, new FaceTextureIndices(10, 11, 11)),
                Block("Chalk", Chalk, new FaceTextureIndices(12)),
            };
            return registry;
        }

        private static BlockSubBiomeTint CreateTint(
            BlockFaceMask faces,
            Color lowColor,
            Color midColor,
            Color highColor,
            float strength,
            float scaleBlocks,
            float verticalInfluence)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(lowColor, 0f),
                    new GradientColorKey(midColor, 0.5f),
                    new GradientColorKey(highColor, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f),
                });
            return new BlockSubBiomeTint
            {
                isEnabled = true,
                faces = faces,
                gradient = gradient,
                strength = strength,
                scaleBlocks = scaleBlocks,
                verticalInfluence = verticalInfluence,
                isSnappedToBlocks = false,
            };
        }

        private BlockDefinition Block(
            string name,
            ushort id,
            FaceTextureIndices textures,
            RenderPass renderPass = RenderPass.Opaque,
            bool allowsLight = false,
            bool hidesSame = false,
            int emissionLevel = 0,
            Color? lightColor = null)
        {
            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            _created.Add(block);
            block.name = name;
            block.id = id;
            block.textures = textures;
            block.renderPass = renderPass;
            block.allowsLight = allowsLight;
            block.hidesSameNeighborFaces = hidesSame;
            block.emissionLevel = emissionLevel;
            block.lightColor = lightColor ?? Color.white;
            return block;
        }

        private Texture2DArray CreateTextures()
        {
            Func<int, int, Color>[] painters =
            {
                (x, y) => Gray(0.52f, 0.1f, x, y, 1),
                (x, y) => Tint(new Color(0.36f, 0.62f, 0.25f), 0.12f, x, y, 2),
                (x, y) => y >= 12 - Noise(x, 0, 3) * 3 ? Tint(new Color(0.36f, 0.62f, 0.25f), 0.12f, x, y, 2) : Tint(new Color(0.53f, 0.38f, 0.25f), 0.12f, x, y, 3),
                (x, y) => Tint(new Color(0.53f, 0.38f, 0.25f), 0.12f, x, y, 3),
                (x, y) => y % 4 == 0 ? new Color(0.45f, 0.33f, 0.2f) : Tint(new Color(0.72f, 0.56f, 0.34f), 0.06f, x, y, 4),
                (x, y) => x == 0 || y == 0 || x == 15 || y == 15 ? new Color(0.85f, 0.93f, 0.95f) : (x == y && x > 3 && x < 9 ? Color.white : Color.clear),
                (x, y) => Noise(x, y, 6) < 0.3f ? Color.clear : Tint(new Color(0.22f, 0.5f, 0.18f), 0.15f, x, y, 6),
                (x, y) => Lamp(new Color(1f, 0.35f, 0.3f), x, y),
                (x, y) => Lamp(new Color(0.35f, 0.55f, 1f), x, y),
                (x, y) => Lamp(new Color(1f, 0.78f, 0.45f), x, y),
                (x, y) => Tint(x % 5 == 0 ? new Color(0.3f, 0.21f, 0.12f) : new Color(0.42f, 0.3f, 0.18f), 0.08f, x, y, 10),
                (x, y) => math.abs(math.length(new float2(x - 7.5f, y - 7.5f)) % 3f - 1.5f) < 0.6f ? new Color(0.45f, 0.33f, 0.2f) : new Color(0.65f, 0.5f, 0.3f),
                (x, y) => new Color(0.9f, 0.9f, 0.88f),
            };
            var array = new Texture2DArray(16, 16, painters.Length, TextureFormat.RGBA32, true, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var pixels = new Color[256];
            for (int layer = 0; layer < painters.Length; layer++)
            {
                for (int y = 0; y < 16; y++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        pixels[y * 16 + x] = painters[layer](x, y);
                    }
                }
                array.SetPixels(pixels, layer);
            }
            array.Apply(true);
            _created.Add(array);
            return array;
        }

        private static float Noise(int x, int y, int seed)
        {
            uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
            hash ^= hash >> 13;
            hash *= 0x5bd1e995u;
            hash ^= hash >> 15;
            return (hash & 0xFFFFu) / 65535f;
        }

        private static Color Gray(float value, float spread, int x, int y, int seed)
        {
            float sample = value + (Noise(x, y, seed) - 0.5f) * spread * 2f;
            return new Color(sample, sample, sample);
        }

        private static Color Tint(Color color, float spread, int x, int y, int seed)
        {
            float shade = 1f + (Noise(x, y, seed) - 0.5f) * spread * 2f;
            return new Color(color.r * shade, color.g * shade, color.b * shade);
        }

        private static Color Lamp(Color color, int x, int y)
        {
            float glow = 1f - math.saturate(math.length(new float2(x - 7.5f, y - 7.5f)) / 10f);
            return Color.Lerp(color * 0.8f, Color.white, glow * 0.7f);
        }
    }
}
