using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Editor;
using reromanlee.BlockyMesher.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Tests
{
    public class RenderingTests
    {
        [Test]
        public void AmbientOcclusionIsSeamlessBetweenFacesSideBySide()
        {
            for (int solid = 0; solid < (1 << 10); solid++)
            {
                int[] strip = new int[12];
                int bit = 0;
                for (int index = 0; index < 12; index++)
                {
                    if (index != 5 && index != 6)
                    {
                        strip[index] = (solid >> bit++) & 1;
                    }
                }

                int caseA = CaseAround(strip, 1);
                int caseB = CaseAround(strip, 2);
                for (float v = 0.05f; v < 1f; v += 0.1f)
                {
                    Assert.AreEqual(
                        AmbientOcclusionBaker.Sample(caseA, 1f, v),
                        AmbientOcclusionBaker.Sample(caseB, 0f, v),
                        1e-4f,
                        $"strip {solid}, v = {v}");
                }
            }
        }

        [Test]
        public void AmbientOcclusionIsSeamlessBetweenFacesAboveEachOther()
        {
            for (int occlusionCase = 0; occlusionCase < 256; occlusionCase++)
            {
                for (float t = 0.05f; t < 1f; t += 0.1f)
                {
                    Assert.AreEqual(
                        AmbientOcclusionBaker.Sample(occlusionCase, t, 0.3f),
                        AmbientOcclusionBaker.Sample(Transpose(occlusionCase), 0.3f, t),
                        1e-4f);
                }
            }
        }

        [Test]
        public void OpenFacesAreFullyLitAndSolidEdgesDarken()
        {
            Assert.AreEqual(1f, AmbientOcclusionBaker.Sample(0, 0.01f, 0.01f), 1e-4f);
            Assert.Less(AmbientOcclusionBaker.Sample(1 << 3, 0.01f, 0.5f), 0.7f);
            Assert.AreEqual(1f, AmbientOcclusionBaker.Sample(1 << 3, 0.99f, 0.5f), 1e-4f);
            float innerCorner = AmbientOcclusionBaker.Sample((1 << 3) | (1 << 1), 0.01f, 0.01f);
            Assert.Less(innerCorner, AmbientOcclusionBaker.Sample(1 << 3, 0.01f, 0.01f));
        }

        [Test]
        public void ShadowsFadeWhereTheNeighborBlockEnds()
        {
            const int right = 1 << 4;
            const int topRight = 1 << 7;
            const int bottomRow = (1 << 0) | (1 << 1) | (1 << 2);
            float middle = AmbientOcclusionBaker.Sample(right, 0.97f, 0.5f);
            float end = AmbientOcclusionBaker.Sample(right, 0.97f, 0.97f);
            float continued = AmbientOcclusionBaker.Sample(right | topRight, 0.97f, 0.97f);
            Assert.Greater(end, middle + 0.05f);
            Assert.Less(continued, end - 0.05f);

            float corner = AmbientOcclusionBaker.Sample(right | bottomRow, 0.97f, 0.03f);
            Assert.Less(corner, AmbientOcclusionBaker.Sample(bottomRow, 0.5f, 0.03f));
            Assert.Less(corner, AmbientOcclusionBaker.Sample(right | bottomRow, 0.97f, 0.97f));
        }

        [Test]
        public void ADiagonalBlockShadesLessThanAnEdgeBlock()
        {
            Assert.Greater(AmbientOcclusionBaker.Sample(1 << 7, 0.97f, 0.97f), AmbientOcclusionBaker.Sample(1 << 4, 0.97f, 0.5f));
        }

        [Test]
        public void TheBakedPngMatchesTheSampleFunction()
        {
            var png = new Texture2D(2, 2);
            png.LoadImage(File.ReadAllBytes(Path.GetFullPath(BlockRegistry.AmbientOcclusionTexturePath)));
            try
            {
                Assert.AreEqual(256, png.width);
                int[] cases = { 0, 1, 16, 90, 255 };
                for (int caseIndex = 0; caseIndex < cases.Length; caseIndex++)
                {
                    int occlusionCase = cases[caseIndex];
                    Vector2Int origin = AmbientOcclusionBaker.TileOrigin(occlusionCase);
                    int textureY = png.height - origin.y - AmbientOcclusionBaker.TileSize;
                    for (int y = 0; y < 16; y += 5)
                    {
                        for (int x = 0; x < 16; x += 5)
                        {
                            float expected = AmbientOcclusionBaker.Sample(occlusionCase, x / 15f, y / 15f);
                            Assert.AreEqual(expected, png.GetPixel(origin.x + x, textureY + y).r, 1f / 255f + 1e-4f, $"case {occlusionCase} at {x}, {y}");
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(png);
            }
        }

        [Test]
        public void TheImportedArrayHasOneLayerPerCaseInGridOrder()
        {
            Texture2DArray array = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            Assert.IsNotNull(array, "BlockOcclusion.png must import as a 2D array");
            Assert.AreEqual(256, array.depth);
            Assert.AreEqual(1, array.mipmapCount, "ambient occlusion tiles must disable mipmaps to match explicit LOD 0 sampling");
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("Reading layers back needs a graphics device.");
            }

            float[] layer = ReadLayer(array, 1);
            Assert.Less(layer[0], 0.8f);
            Assert.AreEqual(1f, layer[15 * 16 + 15], 2f / 255f);
        }

        [Test]
        public void EachRenderPassGetsItsOwnMaterialSetupOrDegradesSafelyWhenHeadless()
        {
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            try
            {
                Material opaque = registry.GetMaterial(RenderPass.Opaque);
                Material cutout = registry.GetMaterial(RenderPass.Cutout);
                Material transparent = registry.GetMaterial(RenderPass.Transparent);

                if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsNull(opaque);
                    Assert.IsNull(cutout);
                    Assert.IsNull(transparent);
                    Assert.AreEqual(0, registry.GetMaterials(0b111).Length);
                    return;
                }

                Assert.IsNotNull(opaque);
                Assert.AreEqual(BlockRegistry.ShaderName, opaque.shader.name);
                Assert.AreEqual((int)RenderQueue.Geometry, opaque.renderQueue);
                Assert.IsFalse(opaque.IsKeywordEnabled("_ALPHATEST_ON"));
                Assert.IsTrue(cutout.IsKeywordEnabled("_ALPHATEST_ON"));
                Assert.AreEqual((int)RenderQueue.Transparent, transparent.renderQueue);
                Assert.AreEqual(0f, transparent.GetFloat("_ZWrite"));
                Assert.AreSame(opaque, registry.GetMaterial(RenderPass.Opaque));

                registry.DirectionalShading = 0.75f;
                registry.OcclusionStrength = 0.6f;
                registry.MinimumLight = 0.12f;
                registry.DarkestLightColor = new Color(0.05f, 0.08f, 0.14f, 1f);
                registry.LightFalloff = 0.45f;
                registry.AlphaCutoff = 0.35f;
                Assert.AreEqual(0.75f, opaque.GetFloat("_DirectionalShading"), 1e-4f);
                Assert.AreEqual(0.6f, opaque.GetFloat("_OcclusionStrength"), 1e-4f);
                Assert.AreEqual(0.12f, opaque.GetFloat("_MinimumLight"), 1e-4f);
                Assert.AreEqual(0.45f, opaque.GetFloat("_LightFalloff"), 1e-4f);
                Color syncedDarkest = opaque.GetColor("_DarkestLightColor");
                Assert.AreEqual(0.05f, syncedDarkest.r, 1e-3f);
                Assert.AreEqual(0.08f, syncedDarkest.g, 1e-3f);
                Assert.AreEqual(0.14f, syncedDarkest.b, 1e-3f);
                Assert.AreEqual(0.35f, cutout.GetFloat("_Cutoff"), 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(registry);
            }
        }

        [Test]
        public void NonGreedyAndGreedyQuadrantUvsMatchWithoutShear()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var tilePixels = new Color[256];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    if (x < 8 && y < 8)
                    {
                        tilePixels[y * 16 + x] = Color.red;      // (u<0.5, v<0.5) bottom-left
                    }
                    else if (x < 8 && y >= 8)
                    {
                        tilePixels[y * 16 + x] = Color.green;    // (u<0.5, v>=0.5) top-left
                    }
                    else if (x >= 8 && y >= 8)
                    {
                        tilePixels[y * 16 + x] = Color.blue;     // (u>=0.5, v>=0.5) top-right
                    }
                    else
                    {
                        tilePixels[y * 16 + x] = Color.yellow;   // (u>=0.5, v<0.5) bottom-right
                    }
                }
            }
            textures.SetPixels(tilePixels, 0);
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;

            var world = new GameObject("UvRegressionWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;

                bool[] greedyModes = { false, true };
                for (int modeIndex = 0; modeIndex < greedyModes.Length; modeIndex++)
                {
                    bool isGreedy = greedyModes[modeIndex];
                    landscape.IsGreedyMeshingEnabled = isGreedy;
                    landscape.Clear();
                    landscape.SetBlock(new Vector3Int(2, 1, 2), 1);
                    landscape.CompleteRebuilds();

                    Texture2D capture = CaptureTopFace(new Vector3(2.5f, 4f, 2.5f));
                    try
                    {
                        Color bottomLeft = capture.GetPixel(16, 16);
                        Color topLeft = capture.GetPixel(16, 48);
                        Color topRight = capture.GetPixel(48, 48);
                        Color bottomRight = capture.GetPixel(48, 16);

                        Assert.That(bottomLeft.r, Is.GreaterThan(0.75f), $"greedy={isGreedy} bottom-left should be red");
                        Assert.That(bottomLeft.g, Is.LessThan(0.2f), $"greedy={isGreedy} bottom-left should be red");

                        Assert.That(topLeft.g, Is.GreaterThan(0.75f), $"greedy={isGreedy} top-left should be green");
                        Assert.That(topLeft.r, Is.LessThan(0.2f), $"greedy={isGreedy} top-left should be green");

                        Assert.That(topRight.b, Is.GreaterThan(0.75f), $"greedy={isGreedy} top-right should be blue");
                        Assert.That(topRight.r, Is.LessThan(0.2f), $"greedy={isGreedy} top-right should be blue");

                        Assert.That(bottomRight.r, Is.GreaterThan(0.75f), $"greedy={isGreedy} bottom-right should be yellow");
                        Assert.That(bottomRight.g, Is.GreaterThan(0.75f), $"greedy={isGreedy} bottom-right should be yellow");
                        Assert.That(bottomRight.b, Is.LessThan(0.2f), $"greedy={isGreedy} bottom-right should be yellow");
                    }
                    finally
                    {
                        Object.DestroyImmediate(capture);
                    }
                }
            }
            finally
            {
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void AmbientOcclusionShadowAlignsWithOccludingEdge()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var whitePixels = new Color[256];
            for (int index = 0; index < whitePixels.Length; index++)
            {
                whitePixels[index] = Color.white;
            }
            textures.SetPixels(whitePixels, 0);
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 1f;

            var world = new GameObject("AoRegressionWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.HasSmoothLighting = false;

                // Floor block at (2, 1, 2); single solid occluding wall strictly along its +Z (+V) edge.
                landscape.SetBlock(new Vector3Int(2, 1, 2), 1);
                landscape.SetBlock(new Vector3Int(2, 2, 3), 1);
                landscape.CompleteRebuilds();

                Texture2D capture = CaptureTopFace(new Vector3(2.5f, 4f, 2.5f));
                try
                {
                    float nearWallEdge = capture.GetPixel(32, 60).r;   // +Z (+V) edge touching wall
                    float oppositeEdge = capture.GetPixel(32, 4).r;    // -Z (-V) open edge
                    float leftEdge = capture.GetPixel(4, 32).r;        // -X (-U) symmetric side
                    float rightEdge = capture.GetPixel(60, 32).r;      // +X (+U) symmetric side

                    Assert.That(nearWallEdge, Is.LessThan(0.72f), "Edge touching solid wall must be darkened by AO");
                    Assert.That(oppositeEdge, Is.GreaterThan(0.92f), "Opposite open edge must remain fully lit");
                    Assert.That(Mathf.Abs(leftEdge - rightEdge), Is.LessThan(0.05f), "Left and right edges must be symmetric");
                    Assert.That(leftEdge, Is.GreaterThan(0.85f), "Unoccluded side edges must stay bright");
                }
                finally
                {
                    Object.DestroyImmediate(capture);
                }
            }
            finally
            {
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void DarkestLightColorAndFalloffRenderInUnlitAndDimCaves()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var whitePixels = new Color[256];
            for (int index = 0; index < whitePixels.Length; index++)
            {
                whitePixels[index] = Color.white;
            }
            textures.SetPixels(whitePixels, 0);
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;

            var world = new GameObject("DarkestLightWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            Color previousDarkest = BlockLighting.DarkestLightColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockLighting.ResetDarkestLightColor();

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.HasSmoothLighting = false;

                // Sealed dark room (floor y=0, ceiling y=8, four perimeter walls) so (2, 2, 2) has sky == 0.
                landscape.Fill(new BoundsInt(0, 0, 0, 16, 1, 16), 1);
                landscape.Fill(new BoundsInt(0, 8, 0, 16, 1, 16), 1);
                landscape.Fill(new BoundsInt(0, 1, 0, 16, 7, 1), 1);
                landscape.Fill(new BoundsInt(0, 1, 15, 16, 7, 1), 1);
                landscape.Fill(new BoundsInt(0, 1, 0, 1, 7, 16), 1);
                landscape.Fill(new BoundsInt(15, 1, 0, 1, 7, 16), 1);
                landscape.SetBlock(new Vector3Int(2, 1, 2), 1);
                landscape.CompleteRebuilds();

                // Per-registry darkestLightColor tint
                registry.DarkestLightColor = new Color(0.15f, 0.25f, 0.45f, 1f);
                Texture2D registryCapture = CaptureTopFace(new Vector3(2.5f, 4f, 2.5f));
                try
                {
                    Color sample = registryCapture.GetPixel(32, 32);
                    Assert.That(sample.b, Is.GreaterThan(sample.g + 0.1f), "Per-registry darkestLightColor blue channel should lead");
                    Assert.That(sample.g, Is.GreaterThan(sample.r + 0.05f), "Per-registry darkestLightColor green channel should exceed red");
                    Assert.That(sample.r, Is.GreaterThan(0.08f), "Unlit cave floor must not be pitch black");
                }
                finally
                {
                    Object.DestroyImmediate(registryCapture);
                }

                // Global BlockLighting.DarkestLightColor override (without rebuilding meshes)
                BlockLighting.DarkestLightColor = new Color(0.50f, 0.15f, 0.10f, 1f);
                Texture2D globalCapture = CaptureTopFace(new Vector3(2.5f, 4f, 2.5f));
                try
                {
                    Color sample = globalCapture.GetPixel(32, 32);
                    Assert.That(sample.r, Is.GreaterThan(0.40f), "Global BlockLighting.DarkestLightColor should override registry color");
                    Assert.That(sample.r, Is.GreaterThan(sample.b + 0.25f), "Global override should switch tint to warm red");
                }
                finally
                {
                    Object.DestroyImmediate(globalCapture);
                }

                // Open a dim tunnel from x = 0 so skylight tapers along x = 1..8, then verify convex darkness falloff and smooth floor blending.
                BlockLighting.ResetDarkestLightColor();
                registry.DarkestLightColor = Color.black;
                landscape.Fill(new BoundsInt(0, 2, 2, 1, 1, 1), 0); // sky at x = 0 is 6; x = 5 is 1; x = 6+ is 0.
                landscape.Fill(new BoundsInt(1, 1, 2, 8, 1, 1), 1);
                landscape.CompleteRebuilds();

                registry.LightFalloff = 0f;
                Texture2D linearMidCapture = CaptureTopFace(new Vector3(3.5f, 4f, 2.5f));
                Texture2D linearDimCapture = CaptureTopFace(new Vector3(5.5f, 4f, 2.5f));
                registry.LightFalloff = 0.5f;
                Texture2D quadraticMidCapture = CaptureTopFace(new Vector3(3.5f, 4f, 2.5f));
                Texture2D quadraticDimCapture = CaptureTopFace(new Vector3(5.5f, 4f, 2.5f));
                registry.LightFalloff = 1f;
                Texture2D cubicMidCapture = CaptureTopFace(new Vector3(3.5f, 4f, 2.5f));
                try
                {
                    float linearMid = linearMidCapture.GetPixel(32, 32).r;
                    float quadraticMid = quadraticMidCapture.GetPixel(32, 32).r;
                    float cubicMid = cubicMidCapture.GetPixel(32, 32).r;
                    float linearDim = linearDimCapture.GetPixel(32, 32).r;
                    float quadraticDim = quadraticDimCapture.GetPixel(32, 32).r;

                    Assert.That(linearMid, Is.GreaterThan(0.35f).And.LessThan(0.85f));
                    Assert.That(quadraticMid, Is.LessThan(linearMid - 0.10f), "Quadratic falloff must taper mid-cave levels smoothly downward");
                    Assert.That(cubicMid, Is.LessThan(quadraticMid - 0.05f), "Higher LightFalloff must deepen convex darkness taper");
                    Assert.That(cubicMid, Is.GreaterThan(0.02f), "Mid-cave light must stay visible under deep falloff");
                    Assert.That(quadraticDim, Is.LessThan(linearDim * 0.5f), "Level 1 -> 0 transition must be much gentler under convex falloff than linear");
                }
                finally
                {
                    Object.DestroyImmediate(linearMidCapture);
                    Object.DestroyImmediate(linearDimCapture);
                    Object.DestroyImmediate(quadraticMidCapture);
                    Object.DestroyImmediate(quadraticDimCapture);
                    Object.DestroyImmediate(cubicMidCapture);
                }

                // Verify smooth ambient floor blend keeps dim cave blocks strictly brighter than level-0 unlit blocks even when curved sky < darkestLightColor.
                registry.DarkestLightColor = new Color(0.12f, 0.14f, 0.18f, 1f);
                registry.LightFalloff = 0.5f;
                Texture2D blendedMidCapture = CaptureTopFace(new Vector3(2.5f, 4f, 2.5f));
                Texture2D blendedDimCapture = CaptureTopFace(new Vector3(4.5f, 4f, 2.5f));
                Texture2D blendedDarkCapture = CaptureTopFace(new Vector3(7.5f, 4f, 2.5f));
                try
                {
                    float blendedMid = blendedMidCapture.GetPixel(32, 32).r;
                    float blendedDim = blendedDimCapture.GetPixel(32, 32).r;
                    float blendedDark = blendedDarkCapture.GetPixel(32, 32).r;
                    Assert.That(blendedMid, Is.GreaterThan(blendedDim + 0.08f), "Mid-cave must stay clearly brighter than dim cave");
                    Assert.That(blendedDim, Is.GreaterThan(blendedDark + 0.015f), "Smooth floor blend must keep dim block distinct above darkestLightColor without hard clipping");
                }
                finally
                {
                    Object.DestroyImmediate(blendedMidCapture);
                    Object.DestroyImmediate(blendedDimCapture);
                    Object.DestroyImmediate(blendedDarkCapture);
                }
            }
            finally
            {
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                BlockLighting.DarkestLightColor = previousDarkest;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void GreedyCaveFloorRendersZeroSkyLeakPinholes()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var stonePixels = new Color[256];
            for (int index = 0; index < stonePixels.Length; index++)
            {
                stonePixels[index] = new Color(0.5f, 0.5f, 0.5f, 1f);
            }
            textures.SetPixels(stonePixels, 0);
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0.35f;
            registry.OcclusionStrength = 1f;
            registry.DarkestLightColor = new Color(0.04f, 0.05f, 0.07f, 1f);
            registry.LightFalloff = 0.35f;

            var world = new GameObject("WatertightCaveWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            Color previousDarkest = BlockLighting.DarkestLightColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockLighting.ResetDarkestLightColor();

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.HasSmoothLighting = true;
                landscape.IsGreedyMeshingEnabled = true;

                // Sealed dark two-section cave with irregular stepped walls and pillars spanning the x = 16 seam.
                landscape.Fill(new BoundsInt(0, 0, 0, 32, 10, 16), 1);
                landscape.Fill(new BoundsInt(1, 2, 1, 30, 7, 14), 0);
                landscape.Fill(new BoundsInt(4, 2, 1, 5, 3, 3), 1);
                landscape.Fill(new BoundsInt(11, 2, 6, 2, 4, 2), 1);
                landscape.Fill(new BoundsInt(15, 2, 1, 5, 2, 4), 1);
                landscape.Fill(new BoundsInt(18, 2, 10, 6, 3, 4), 1);
                landscape.Fill(new BoundsInt(8, 1, 10, 11, 1, 3), 0);
                landscape.CompleteRebuilds();

                Vector3[] cameraPositions =
                {
                    new Vector3(5.3f, 5.2f, 11.7f),
                    new Vector3(13.7f, 4.6f, 3.4f),
                    new Vector3(24.2f, 5.1f, 6.8f),
                    new Vector3(9.4f, 4.1f, 5.9f),
                };
                Vector3[] targets =
                {
                    new Vector3(16.0f, 2.0f, 5.5f),
                    new Vector3(19.5f, 2.0f, 10.5f),
                    new Vector3(14.5f, 2.0f, 8.2f),
                    new Vector3(17.2f, 1.5f, 11.2f),
                };

                Color brightSkyBackground = new Color(0.55f, 0.72f, 0.95f, 1f);
                for (int view = 0; view < cameraPositions.Length; view++)
                {
                    Texture2D frame = CapturePerspective(cameraPositions[view], targets[view], brightSkyBackground, 256);
                    try
                    {
                        Color[] pixels = frame.GetPixels();
                        int leakedPixels = 0;
                        for (int pixelIndex = 0; pixelIndex < pixels.Length; pixelIndex++)
                        {
                            Color pixel = pixels[pixelIndex];
                            if (pixel.b > 0.25f || pixel.g > 0.25f || pixel.r > 0.25f)
                            {
                                leakedPixels++;
                            }
                        }
                        Assert.AreEqual(0, leakedPixels, $"Camera angle {view} leaked {leakedPixels} bright sky pinhole pixels through dark cave geometry");
                    }
                    finally
                    {
                        Object.DestroyImmediate(frame);
                    }
                }
            }
            finally
            {
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                BlockLighting.DarkestLightColor = previousDarkest;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void TextureVariationDiversifiesGreedyFloorWithoutMipmapSeams()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            // Mipmapped asymmetric tile so rotation, texel shift, and mip-seam prevention are all exercised simultaneously.
            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, true, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var tilePixels = new Color[256];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    if (x < 8 && y < 8)
                    {
                        tilePixels[y * 16 + x] = new Color(0.95f, 0.12f, 0.12f, 1f);
                    }
                    else if (x < 8 && y >= 8)
                    {
                        tilePixels[y * 16 + x] = new Color(0.12f, 0.92f, 0.18f, 1f);
                    }
                    else if (x >= 8 && y >= 8)
                    {
                        tilePixels[y * 16 + x] = new Color(0.14f, 0.24f, 0.95f, 1f);
                    }
                    else
                    {
                        tilePixels[y * 16 + x] = new Color(0.95f, 0.88f, 0.14f, 1f);
                    }
                }
            }
            textures.SetPixels(tilePixels, 0);
            textures.Apply(true, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;
            block.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.MirrorHorizontal,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.All,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0f,
            };

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;
            registry.IsTextureVariationEnabled = true;

            var world = new GameObject("VariationFloorWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockSurface.Reset();
                BlockSurface.WorldSeed = 1337u;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.IsGreedyMeshingEnabled = true;
                landscape.Fill(new BoundsInt(0, 0, 0, 16, 1, 16), 1);
                landscape.CompleteRebuilds();

                Texture2D variedA = CaptureTopRegion(new Vector3(4f, 6f, 4f), 2f, 128);
                BlockSurface.WorldSeed = 9001u;
                Texture2D variedB = CaptureTopRegion(new Vector3(4f, 6f, 4f), 2f, 128);
                BlockSurface.WorldSeed = 1337u;
                Texture2D variedARepeat = CaptureTopRegion(new Vector3(4f, 6f, 4f), 2f, 128);

                registry.IsTextureVariationEnabled = false;
                Texture2D registryOff = CaptureTopRegion(new Vector3(4f, 6f, 4f), 2f, 128);

                registry.IsTextureVariationEnabled = true;
                BlockSurface.TextureVariationOverride = false;
                Texture2D globalOff = CaptureTopRegion(new Vector3(4f, 6f, 4f), 2f, 128);

                try
                {
                    int distinctSignatures = CountDistinctBlockSignatures(variedA, 4, 32);
                    Assert.GreaterOrEqual(distinctSignatures, 6, "4x4 greedy varied blocks should exhibit diverse pixel patterns");
                    Assert.Greater(CountDifferingPixels(variedA, variedB, 0.1f), 500, "changing WorldSeed must alter variation patterns");
                    Assert.AreEqual(0, CountDifferingPixels(variedA, variedARepeat, 0.01f), "restoring WorldSeed must reproduce exact pixels");
                    Assert.AreEqual(1, CountDistinctBlockSignatures(registryOff, 4, 32), "disabling registry variation must restore identical tiling");
                    Assert.AreEqual(1, CountDistinctBlockSignatures(globalOff, 4, 32), "global TextureVariationOverride=false must restore identical tiling");
                }
                finally
                {
                    Object.DestroyImmediate(variedA);
                    Object.DestroyImmediate(variedB);
                    Object.DestroyImmediate(variedARepeat);
                    Object.DestroyImmediate(registryOff);
                    Object.DestroyImmediate(globalOff);
                }
            }
            finally
            {
                BlockSurface.Reset();
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void MirrorHorizontalSidesPreserveVerticalOrientation()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var pixels = new Color[256];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    // Top half bright green (grass overhang), bottom half brown dirt.
                    pixels[y * 16 + x] = y >= 8 ? new Color(0.15f, 0.90f, 0.20f, 1f) : new Color(0.75f, 0.42f, 0.18f, 1f);
                }
            }
            textures.SetPixels(pixels, 0);
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;
            block.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.MirrorHorizontal,
                hasTexelOffset = false,
                texelOffsetFaces = BlockFaceMask.TopBottom,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
            };

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;

            var world = new GameObject("DirectionalSideWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockSurface.Reset();
                BlockSurface.WorldSeed = 42u;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.IsGreedyMeshingEnabled = true;
                landscape.Fill(new BoundsInt(2, 1, 2, 4, 1, 1), 1);
                landscape.CompleteRebuilds();

                Texture2D capture = CaptureSideRow(new Vector3(4f, 1.5f, 0f), new Vector3(4f, 1.5f, 2f), 2f, 128);
                try
                {
                    for (int blockIndex = 0; blockIndex < 4; blockIndex++)
                    {
                        int sampleX = blockIndex * 32 + 16;
                        Color topHalf = capture.GetPixel(sampleX, 74);
                        Color bottomHalf = capture.GetPixel(sampleX, 54);
                        Assert.That(topHalf.g, Is.GreaterThan(topHalf.r + 0.35f), $"block {blockIndex} top side half must stay green");
                        Assert.That(bottomHalf.r, Is.GreaterThan(bottomHalf.g + 0.15f), $"block {blockIndex} bottom side half must stay brown");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(capture);
                }
            }
            finally
            {
                BlockSurface.Reset();
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void MultiTileVariantSlicesRenderMultipleLayersInOneGreedyQuad()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(4, 4, 4, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            Color[] palette = { Color.red, Color.green, Color.blue, Color.yellow };
            for (int layer = 0; layer < 4; layer++)
            {
                var fill = new Color[16];
                for (int index = 0; index < fill.Length; index++)
                {
                    fill[index] = palette[layer];
                }
                textures.SetPixels(fill, layer);
            }
            textures.Apply(false, false);

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;
            block.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.None,
                sideMode = BlockVariationMode.None,
                hasTexelOffset = false,
                variantCount = 4,
                variantFaces = BlockFaceMask.Up,
            };

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;

            var world = new GameObject("VariantSlicesWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockSurface.Reset();
                BlockSurface.WorldSeed = 77u;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.IsGreedyMeshingEnabled = true;
                landscape.Fill(new BoundsInt(0, 0, 0, 16, 1, 16), 1);
                landscape.CompleteRebuilds();

                Texture2D capture = CaptureTopRegion(new Vector3(4f, 6f, 4f), 4f, 128);
                try
                {
                    int seenMask = 0;
                    for (int gz = 0; gz < 8; gz++)
                    {
                        for (int gx = 0; gx < 8; gx++)
                        {
                            Color sample = capture.GetPixel(gx * 16 + 8, gz * 16 + 8);
                            if (sample.r > 0.75f && sample.g < 0.25f && sample.b < 0.25f)
                            {
                                seenMask |= 1;
                            }
                            else if (sample.g > 0.75f && sample.r < 0.25f && sample.b < 0.25f)
                            {
                                seenMask |= 2;
                            }
                            else if (sample.b > 0.75f && sample.r < 0.25f && sample.g < 0.25f)
                            {
                                seenMask |= 4;
                            }
                            else if (sample.r > 0.75f && sample.g > 0.75f && sample.b < 0.25f)
                            {
                                seenMask |= 8;
                            }
                        }
                    }
                    int distinctColors = ((seenMask & 1) != 0 ? 1 : 0)
                        + ((seenMask & 2) != 0 ? 1 : 0)
                        + ((seenMask & 4) != 0 ? 1 : 0)
                        + ((seenMask & 8) != 0 ? 1 : 0);
                    Assert.GreaterOrEqual(distinctColors, 3, "multi-tile variants must sample distinct slices across a single greedy quad");
                }
                finally
                {
                    Object.DestroyImmediate(capture);
                }
            }
            finally
            {
                BlockSurface.Reset();
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void SubBiomeGradientTintVariesAcrossSpaceWithoutCrossRowBleed()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(4, 4, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var white = new Color[16];
            for (int index = 0; index < white.Length; index++)
            {
                white[index] = Color.white;
            }
            textures.SetPixels(white, 0);
            textures.Apply(false, false);

            var redToBlue = new Gradient();
            redToBlue.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.1f, 0.1f), 0f), new GradientColorKey(new Color(0.1f, 0.1f, 1f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });

            var pureGreen = new Gradient();
            pureGreen.SetKeys(
                new[] { new GradientColorKey(new Color(0.05f, 1f, 0.05f), 0f), new GradientColorKey(new Color(0.05f, 1f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });

            BlockDefinition gradientBlock = ScriptableObject.CreateInstance<BlockDefinition>();
            gradientBlock.id = 1;
            gradientBlock.textures = new FaceTextureIndices(0);
            gradientBlock.renderPass = RenderPass.Opaque;
            gradientBlock.subBiomeTint = new BlockSubBiomeTint
            {
                isEnabled = true,
                faces = BlockFaceMask.Up,
                gradient = redToBlue,
                strength = 1f,
                scaleBlocks = 6f,
                verticalInfluence = 0f,
                isSnappedToBlocks = false,
            };

            BlockDefinition greenRowBlock = ScriptableObject.CreateInstance<BlockDefinition>();
            greenRowBlock.id = 2;
            greenRowBlock.textures = new FaceTextureIndices(0);
            greenRowBlock.renderPass = RenderPass.Opaque;
            greenRowBlock.subBiomeTint = new BlockSubBiomeTint
            {
                isEnabled = true,
                faces = BlockFaceMask.Up,
                gradient = pureGreen,
                strength = 1f,
                scaleBlocks = 8f,
                verticalInfluence = 0f,
                isSnappedToBlocks = false,
            };

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { gradientBlock, greenRowBlock };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;
            registry.IsSubBiomeTintEnabled = true;

            var world = new GameObject("SubBiomeTintWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockSurface.Reset();
                BlockSurface.WorldSeed = 505u;

                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.IsGreedyMeshingEnabled = true;
                landscape.Fill(new BoundsInt(0, 0, 0, 16, 1, 16), 1);
                landscape.CompleteRebuilds();

                Texture2D tintedSeedA = CaptureTopRegion(new Vector3(8f, 10f, 8f), 8f, 128);
                BlockSurface.WorldSeed = 808u;
                Texture2D tintedSeedB = CaptureTopRegion(new Vector3(8f, 10f, 8f), 8f, 128);

                registry.IsSubBiomeTintEnabled = false;
                Texture2D tintDisabled = CaptureTopRegion(new Vector3(8f, 10f, 8f), 8f, 128);

                registry.IsSubBiomeTintEnabled = true;
                BlockSurface.SubBiomeTintOverride = false;
                Texture2D tintGlobalOff = CaptureTopRegion(new Vector3(8f, 10f, 8f), 8f, 128);

                BlockSurface.SubBiomeTintOverride = null;
                landscape.SetBlock(new Vector3Int(4, 1, 4), 2);
                landscape.CompleteRebuilds();
                Texture2D greenRowCapture = CaptureTopFace(new Vector3(4.5f, 4f, 4.5f));

                // Side face of gradientBlock (masked Up-only) must stay untinted white.
                Texture2D untintedSide = CaptureSideRow(new Vector3(4.5f, 0.5f, -1.5f), new Vector3(4.5f, 0.5f, 0f), 0.5f, 64);

                try
                {
                    float minRedMinusBlue = float.MaxValue;
                    float maxRedMinusBlue = float.MinValue;
                    Color[] pixelsA = tintedSeedA.GetPixels();
                    for (int index = 0; index < pixelsA.Length; index++)
                    {
                        float diff = pixelsA[index].r - pixelsA[index].b;
                        if (diff < minRedMinusBlue)
                        {
                            minRedMinusBlue = diff;
                        }
                        if (diff > maxRedMinusBlue)
                        {
                            maxRedMinusBlue = diff;
                        }
                    }
                    Assert.Greater(maxRedMinusBlue - minRedMinusBlue, 0.35f, "sub-biome gradient tint must produce clear spatial color variation");
                    Assert.Greater(CountDifferingPixels(tintedSeedA, tintedSeedB, 0.08f), 500, "changing WorldSeed must shift sub-biome tint distribution");

                    Color offSample = tintDisabled.GetPixel(64, 64);
                    Assert.That(offSample.r, Is.GreaterThan(0.95f));
                    Assert.That(offSample.g, Is.GreaterThan(0.95f));
                    Assert.That(offSample.b, Is.GreaterThan(0.95f));

                    Color globalOffSample = tintGlobalOff.GetPixel(64, 64);
                    Assert.That(globalOffSample.r, Is.GreaterThan(0.95f));
                    Assert.That(globalOffSample.g, Is.GreaterThan(0.95f));
                    Assert.That(globalOffSample.b, Is.GreaterThan(0.95f));

                    Color greenSample = greenRowCapture.GetPixel(32, 32);
                    Assert.That(greenSample.g, Is.GreaterThan(0.92f), "adjacent gradient row must stay pure green");
                    Assert.That(greenSample.r, Is.LessThan(0.12f), "adjacent gradient row must have zero red bleed from row 1");
                    Assert.That(greenSample.b, Is.LessThan(0.12f), "adjacent gradient row must have zero blue bleed from row 1");

                    Color sideSample = untintedSide.GetPixel(32, 32);
                    Assert.That(sideSample.r, Is.GreaterThan(0.95f), "Up-only tint mask must leave side faces untinted");
                    Assert.That(sideSample.g, Is.GreaterThan(0.95f));
                    Assert.That(sideSample.b, Is.GreaterThan(0.95f));
                }
                finally
                {
                    Object.DestroyImmediate(tintedSeedA);
                    Object.DestroyImmediate(tintedSeedB);
                    Object.DestroyImmediate(tintDisabled);
                    Object.DestroyImmediate(tintGlobalOff);
                    Object.DestroyImmediate(greenRowCapture);
                    Object.DestroyImmediate(untintedSide);
                }
            }
            finally
            {
                BlockSurface.Reset();
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(gradientBlock);
                Object.DestroyImmediate(greenRowBlock);
                Object.DestroyImmediate(textures);
            }
        }

        [Test]
        public void MovingNonIdentityLandscapeLocksTextureVariationAndTintToBlocks()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Assert.Ignore("GPU pixel readback requires a graphics device.");
            }

            var textures = new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var tilePixels = new Color[256];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    tilePixels[y * 16 + x] = (x + y) % 5 == 0
                        ? new Color(0.95f, 0.95f, 0.95f, 1f)
                        : new Color(0.55f, 0.72f, 0.42f, 1f);
                }
            }
            textures.SetPixels(tilePixels, 0);
            textures.Apply(false, false);

            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(new Color(0.75f, 1f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.85f, 0.55f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });

            BlockDefinition block = ScriptableObject.CreateInstance<BlockDefinition>();
            block.id = 1;
            block.textures = new FaceTextureIndices(0);
            block.renderPass = RenderPass.Opaque;
            block.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.MirrorHorizontal,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.All,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
                brightnessJitter = 0.08f,
            };
            block.subBiomeTint = new BlockSubBiomeTint
            {
                isEnabled = true,
                faces = BlockFaceMask.All,
                gradient = gradient,
                strength = 1f,
                scaleBlocks = 6f,
                verticalInfluence = 0f,
                isSnappedToBlocks = false,
            };

            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.textures = textures;
            registry.ambientOcclusion = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.AmbientOcclusionTexturePath);
            registry.cracks = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BlockRegistry.CrackTexturesPath);
            registry.blocks = new[] { block };
            registry.DirectionalShading = 0f;
            registry.OcclusionStrength = 0f;

            var world = new GameObject("MovingRaftWorld");
            bool previousFog = RenderSettings.fog;
            Color previousSky = BlockLighting.SkyColor;
            try
            {
                RenderSettings.fog = false;
                BlockLighting.SkyColor = Color.white;
                BlockSurface.Reset();
                BlockSurface.WorldSeed = 2026u;

                var positionA = new Vector3(13.37f, 4.25f, -7.81f);
                world.transform.position = positionA;
                Landscape landscape = world.AddComponent<Landscape>();
                landscape.Registry = registry;
                landscape.SectionsPerColumn = 1;
                landscape.IsSolidBelowWorld = false;
                landscape.IsGreedyMeshingEnabled = true;
                landscape.Fill(new BoundsInt(0, 0, 0, 4, 1, 4), 1);
                landscape.CompleteRebuilds();

                Texture2D captureA = CaptureTopRegion(positionA + new Vector3(2f, 5f, 2f), 2f, 128);

                var positionB = new Vector3(-21.63f, 9.82f, 34.19f);
                world.transform.position = positionB;
                landscape.CompleteRebuilds();

                Texture2D captureB = CaptureTopRegion(positionB + new Vector3(2f, 5f, 2f), 2f, 128);
                try
                {
                    Assert.AreEqual(0, CountDifferingPixels(captureA, captureB, 0.02f), "moving non-identity landscape must keep variation and tint locked to blocks");
                }
                finally
                {
                    Object.DestroyImmediate(captureA);
                    Object.DestroyImmediate(captureB);
                }
            }
            finally
            {
                BlockSurface.Reset();
                RenderSettings.fog = previousFog;
                BlockLighting.SkyColor = previousSky;
                Object.DestroyImmediate(world);
                Object.DestroyImmediate(registry);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(textures);
            }
        }

        private static int CountDistinctBlockSignatures(Texture2D texture, int gridCells, int pixelsPerCell)
        {
            var signatures = new System.Collections.Generic.HashSet<int>();
            for (int cellY = 0; cellY < gridCells; cellY++)
            {
                for (int cellX = 0; cellX < gridCells; cellX++)
                {
                    int originX = cellX * pixelsPerCell;
                    int originY = cellY * pixelsPerCell;
                    int signature = QuantizeColor(texture.GetPixel(originX + 6, originY + 6))
                        | (QuantizeColor(texture.GetPixel(originX + pixelsPerCell - 7, originY + 6)) << 8)
                        | (QuantizeColor(texture.GetPixel(originX + 6, originY + pixelsPerCell - 7)) << 16)
                        | (QuantizeColor(texture.GetPixel(originX + pixelsPerCell - 7, originY + pixelsPerCell - 7)) << 24);
                    signatures.Add(signature);
                }
            }
            return signatures.Count;
        }

        private static int QuantizeColor(Color color)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(color.r * 3f), 0, 3);
            int g = Mathf.Clamp(Mathf.RoundToInt(color.g * 3f), 0, 3);
            int b = Mathf.Clamp(Mathf.RoundToInt(color.b * 3f), 0, 3);
            return (r << 4) | (g << 2) | b;
        }

        private static int CountDifferingPixels(Texture2D left, Texture2D right, float tolerance)
        {
            Color[] leftPixels = left.GetPixels();
            Color[] rightPixels = right.GetPixels();
            int differing = 0;
            for (int index = 0; index < leftPixels.Length; index++)
            {
                if (Mathf.Abs(leftPixels[index].r - rightPixels[index].r) > tolerance
                    || Mathf.Abs(leftPixels[index].g - rightPixels[index].g) > tolerance
                    || Mathf.Abs(leftPixels[index].b - rightPixels[index].b) > tolerance)
                {
                    differing++;
                }
            }
            return differing;
        }

        private static Texture2D CaptureTopRegion(Vector3 cameraPosition, float orthographicHalfSize, int resolution)
        {
            var cameraObject = new GameObject("TopRegionCamera");
            var renderTexture = new RenderTexture(resolution, resolution, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(resolution, resolution, TextureFormat.RGB24, false);
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(Vector3.down, Vector3.forward));
                camera.orthographic = true;
                camera.orthographicSize = orthographicHalfSize;
                camera.aspect = 1f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 40f;
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, resolution, resolution), 0, 0);
                readback.Apply(false, false);
                RenderTexture.active = previous;
                camera.targetTexture = null;
                return readback;
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(renderTexture);
            }
        }

        private static Texture2D CaptureSideRow(Vector3 cameraPosition, Vector3 targetPosition, float orthographicHalfSize, int resolution)
        {
            var cameraObject = new GameObject("SideRowCamera");
            var renderTexture = new RenderTexture(resolution, resolution, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(resolution, resolution, TextureFormat.RGB24, false);
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(targetPosition - cameraPosition, Vector3.up));
                camera.orthographic = true;
                camera.orthographicSize = orthographicHalfSize;
                camera.aspect = 1f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 30f;
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, resolution, resolution), 0, 0);
                readback.Apply(false, false);
                RenderTexture.active = previous;
                camera.targetTexture = null;
                return readback;
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(renderTexture);
            }
        }

        private static Texture2D CapturePerspective(Vector3 cameraPosition, Vector3 targetPosition, Color background, int resolution)
        {
            var cameraObject = new GameObject("PerspectiveRegressionCamera");
            var renderTexture = new RenderTexture(resolution, resolution, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(resolution, resolution, TextureFormat.RGB24, false);
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(targetPosition - cameraPosition, Vector3.up));
                camera.orthographic = false;
                camera.fieldOfView = 65f;
                camera.aspect = 1f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = background;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 60f;
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, resolution, resolution), 0, 0);
                readback.Apply(false, false);
                RenderTexture.active = previous;
                camera.targetTexture = null;
                return readback;
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(renderTexture);
            }
        }

        private static Texture2D CaptureTopFace(Vector3 cameraPosition)
        {
            var cameraObject = new GameObject("RegressionCamera");
            var renderTexture = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(64, 64, TextureFormat.RGB24, false);
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(Vector3.down, Vector3.forward));
                camera.orthographic = true;
                camera.orthographicSize = 0.5f;
                camera.aspect = 1f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 20f;
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, 64f, 64f), 0, 0);
                readback.Apply(false, false);
                RenderTexture.active = previous;
                camera.targetTexture = null;
                return readback;
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(renderTexture);
            }
        }

        private static int CaseAround(int[] strip, int centerColumn)
        {
            int occlusionCase = 0;
            int bit = 0;
            for (int dv = -1; dv <= 1; dv++)
            {
                for (int du = -1; du <= 1; du++)
                {
                    if (du == 0 && dv == 0)
                    {
                        continue;
                    }
                    if (strip[(dv + 1) * 4 + centerColumn + du] != 0)
                    {
                        occlusionCase |= 1 << bit;
                    }
                    bit++;
                }
            }
            return occlusionCase;
        }

        private static int Transpose(int occlusionCase)
        {
            int[] cells = new int[9];
            int bit = 0;
            for (int index = 0; index < 9; index++)
            {
                if (index != 4)
                {
                    cells[index] = (occlusionCase >> bit++) & 1;
                }
            }
            int result = 0;
            bit = 0;
            for (int dv = 0; dv < 3; dv++)
            {
                for (int du = 0; du < 3; du++)
                {
                    if (du == 1 && dv == 1)
                    {
                        continue;
                    }
                    if (cells[du * 3 + dv] != 0)
                    {
                        result |= 1 << bit;
                    }
                    bit++;
                }
            }
            return result;
        }

        private static float[] ReadLayer(Texture2DArray array, int layer)
        {
            RenderTexture target = RenderTexture.GetTemporary(array.width, array.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(array.width, array.height, TextureFormat.RGBA32, false, true);
            try
            {
                Graphics.Blit(array, target, layer, 0);
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, array.width, array.height), 0, 0);
                RenderTexture.active = previous;
                Color[] pixels = readback.GetPixels();
                float[] values = new float[pixels.Length];
                for (int index = 0; index < pixels.Length; index++)
                {
                    values[index] = pixels[index].r;
                }
                return values;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
            }
        }
    }
}
