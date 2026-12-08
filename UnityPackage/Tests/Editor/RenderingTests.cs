using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Editor;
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
                registry.AlphaCutoff = 0.35f;
                Assert.AreEqual(0.75f, opaque.GetFloat("_DirectionalShading"), 1e-4f);
                Assert.AreEqual(0.6f, opaque.GetFloat("_OcclusionStrength"), 1e-4f);
                Assert.AreEqual(0.12f, opaque.GetFloat("_MinimumLight"), 1e-4f);
                Assert.AreEqual(0.35f, cutout.GetFloat("_Cutoff"), 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(registry);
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
