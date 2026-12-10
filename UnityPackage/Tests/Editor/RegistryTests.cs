using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using UnityEngine;

namespace reromanlee.BlockyMesher.Tests
{
    public class RegistryTests
    {
        private TestBlocks _blocks;

        [SetUp]
        public void SetUp()
        {
            _blocks = new TestBlocks();
        }

        [TearDown]
        public void TearDown()
        {
            _blocks.Dispose();
        }

        [Test]
        public void AirIsBuiltInAsIdZero()
        {
            BlockDescriptor air = _blocks.Table[TestBlocks.Air];
            Assert.IsFalse(air.HasFlag(BlockFlags.IsVisible));
            Assert.IsTrue(air.HasFlag(BlockFlags.AllowsLight));
            Assert.IsFalse(air.HasFlag(BlockFlags.IsCollidable));
        }

        [Test]
        public void IdsWithoutABlockReadAsAir()
        {
            Assert.AreEqual(BlockDescriptor.Air.Flags, _blocks.Table[999].Flags);
        }

        [Test]
        public void RenderPassDecidesOpacity()
        {
            Assert.IsTrue(_blocks.Table[TestBlocks.Stone].HasFlag(BlockFlags.IsOpaque));
            Assert.IsFalse(_blocks.Table[TestBlocks.Glass].HasFlag(BlockFlags.IsOpaque));
            Assert.IsTrue(_blocks.Table[TestBlocks.Glass].HasFlag(BlockFlags.AllowsLight));
            Assert.IsTrue(_blocks.Table[TestBlocks.Glass].HasFlag(BlockFlags.HidesSameNeighbor));
            Assert.IsFalse(_blocks.Table[TestBlocks.Leaves].HasFlag(BlockFlags.AllowsLight));
            Assert.IsFalse(_blocks.Table[TestBlocks.Water].HasFlag(BlockFlags.IsCollidable));
        }

        [Test]
        public void OpaqueBlocksNeverLetLightThrough()
        {
            BlockDefinition block = _blocks.Block("Odd", 9, RenderPass.Opaque, allowsLight: true);
            _blocks.Registry.blocks = new[] { block };
            using (BlockLookupTable table = _blocks.Registry.Bake(Allocator.Temp))
            {
                Assert.IsFalse(table[9].HasFlag(BlockFlags.AllowsLight));
            }
        }

        [Test]
        public void FaceTexturesAreBakedPerFaceAsBytes()
        {
            Assert.AreEqual(1, _blocks.Table.FaceTextureLayer(TestBlocks.Dirt, (int)FaceDirection.Right));
            Assert.AreEqual(2, _blocks.Table.FaceTextureLayer(TestBlocks.Dirt, (int)FaceDirection.Up));
            Assert.AreEqual(3, _blocks.Table.FaceTextureLayer(TestBlocks.Dirt, (int)FaceDirection.Down));
        }

        [Test]
        public void LightColorsAreCollectedIntoAPalette()
        {
            BlockDescriptor red = _blocks.Table[TestBlocks.RedLamp];
            BlockDescriptor blue = _blocks.Table[TestBlocks.BlueLamp];
            Assert.AreEqual(2, _blocks.Table.LightPalette.Length);
            Assert.AreNotEqual(red.LightColorIndex, blue.LightColorIndex);
            Assert.AreEqual(new Color32(255, 0, 0, 255), _blocks.Table.LightPalette[red.LightColorIndex]);
            Assert.AreEqual(7, red.EmissionLevel);
        }

        [Test]
        public void DuplicateIdsAreReported()
        {
            _blocks.Registry.blocks = new[]
            {
                _blocks.Block("A", 5, RenderPass.Opaque),
                _blocks.Block("B", 5, RenderPass.Opaque),
            };
            StringAssert.Contains("both use id 5", string.Join("\n", _blocks.Registry.Validate()));
        }

        [Test]
        public void TooManyLightColorsAreReported()
        {
            var lamps = new BlockDefinition[BlockRegistry.MaxLightColors + 1];
            for (int index = 0; index < lamps.Length; index++)
            {
                lamps[index] = _blocks.Block($"Lamp{index}", (ushort)(index + 1), RenderPass.Opaque, emissionLevel: 7, lightColor: new Color(index / 20f, 0f, 0f));
            }
            _blocks.Registry.blocks = lamps;
            StringAssert.Contains("different light colors", string.Join("\n", _blocks.Registry.Validate()));
        }

        [Test]
        public void MissingTextureLayersAndClampWrapModeAreReported()
        {
            var array = new Texture2DArray(4, 4, 8, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
            };
            _blocks.Registry.textures = array;
            try
            {
                string report = string.Join("\n", _blocks.Registry.Validate());
                StringAssert.Contains("layer 10 doesn't exist", report);
                StringAssert.Contains("Repeat", report);
            }
            finally
            {
                Object.DestroyImmediate(array);
            }
        }

        [Test]
        public void BlockLookupTableDisposeIsIdempotent()
        {
            BlockLookupTable table = _blocks.Registry.Bake(Allocator.Temp);
            Assert.IsTrue(table.IsCreated);
            table.Dispose();
            Assert.IsFalse(table.IsCreated);
            Assert.DoesNotThrow(() => table.Dispose());
        }

        [Test]
        public void VariantSliceOverflowIsReported()
        {
            var array = new Texture2DArray(4, 4, 8, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
            };
            BlockDefinition block = _blocks.Block("StoneVariants", 1, RenderPass.Opaque, textures: new FaceTextureIndices(6));
            block.textureVariation = new BlockTextureVariation
            {
                variantCount = 4,
                variantFaces = BlockFaceMask.All,
            };
            _blocks.Registry.textures = array;
            _blocks.Registry.blocks = new[] { block };
            try
            {
                string report = string.Join("\n", _blocks.Registry.Validate());
                StringAssert.Contains("4 texture variants starting at layer 6", report);
                StringAssert.Contains("exceeding the 8 available", report);
            }
            finally
            {
                Object.DestroyImmediate(array);
            }
        }

        [Test]
        public void TooManyUniqueSurfaceStylesAreReported()
        {
            var blocks = new BlockDefinition[BlockRegistry.MaxSurfaceStyles + 2];
            for (int index = 0; index < blocks.Length; index++)
            {
                BlockDefinition block = _blocks.Block($"Styled{index}", (ushort)(index + 1), RenderPass.Opaque, textures: new FaceTextureIndices(0));
                block.textureVariation = new BlockTextureVariation
                {
                    topBottomMode = (BlockVariationMode)(1 + (index % 3)),
                    sideMode = BlockVariationMode.None,
                    hasTexelOffset = (index & 1) != 0,
                    texelOffsetFaces = BlockFaceMask.All,
                    variantCount = 1,
                    variantFaces = BlockFaceMask.All,
                    brightnessJitter = (index + 1) / 1200f,
                };
                blocks[index] = block;
            }
            _blocks.Registry.blocks = blocks;
            string report = string.Join("\n", _blocks.Registry.Validate());
            StringAssert.Contains($"More than {BlockRegistry.MaxSurfaceStyles} unique block face surface styles", report);
        }

        [Test]
        public void FaceSurfaceStylesDeduplicateAndStayZeroForUnstyledBlocks()
        {
            BlockDefinition plain = _blocks.Block("Plain", 1, RenderPass.Opaque, textures: new FaceTextureIndices(0));
            BlockDefinition grass = _blocks.Block("GrassLike", 2, RenderPass.Opaque, textures: new FaceTextureIndices(2, 1, 3));
            grass.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.MirrorHorizontal,
                hasTexelOffset = true,
                texelOffsetFaces = BlockFaceMask.TopBottom,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
            };
            grass.subBiomeTint = BlockSubBiomeTint.CreateDefault();
            grass.subBiomeTint.isEnabled = true;
            grass.subBiomeTint.faces = BlockFaceMask.Up;
            grass.subBiomeTint.strength = 0.8f;

            _blocks.Registry.blocks = new[] { plain, grass };
            using (BlockLookupTable table = _blocks.Registry.Bake(Allocator.Temp))
            {
                for (int face = 0; face < FaceDirections.Count; face++)
                {
                    Assert.AreEqual(0, table.FaceSurfaceStyle(1, face), "unstyled block must keep StyleIndex 0");
                }

                byte upStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Up);
                byte downStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Down);
                byte rightStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Right);
                byte leftStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Left);
                byte forwardStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Forward);
                byte backStyle = table.FaceSurfaceStyle(2, (int)FaceDirection.Back);

                Assert.Greater(upStyle, 0);
                Assert.Greater(downStyle, 0);
                Assert.Greater(rightStyle, 0);
                Assert.AreNotEqual(upStyle, downStyle, "tinted Up face must differ from untinted Down face");
                Assert.AreNotEqual(upStyle, rightStyle, "rotated Up face must differ from mirrored Side face");
                Assert.AreEqual(rightStyle, leftStyle, "identical side rules must deduplicate to one style row");
                Assert.AreEqual(rightStyle, forwardStyle);
                Assert.AreEqual(rightStyle, backStyle);
            }
        }

        [Test]
        public void QualityKeywordsAutoStripWhenUnusedAndRespectOverrides()
        {
            Material opaque = _blocks.Registry.GetMaterial(RenderPass.Opaque);
            if (opaque == null)
            {
                Assert.IsNull(_blocks.Registry.SurfaceStyleDataTexture);
                Assert.IsNull(_blocks.Registry.TintGradientsTexture);
                return;
            }

            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.VariationKeyword), "unstyled registry must auto-strip variation keyword");
            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword), "unstyled registry must auto-strip tint keyword");

            BlockDefinition stone = _blocks.Registry.blocks[0];
            stone.textureVariation = new BlockTextureVariation
            {
                topBottomMode = BlockVariationMode.RotateAndMirror,
                sideMode = BlockVariationMode.RotateAndMirror,
                variantCount = 1,
                variantFaces = BlockFaceMask.All,
            };
            stone.subBiomeTint = BlockSubBiomeTint.CreateDefault();
            stone.subBiomeTint.isEnabled = true;
            stone.subBiomeTint.faces = BlockFaceMask.All;
            stone.subBiomeTint.strength = 0.75f;
            _blocks.Registry.ApplyMaterialSettings();

            Assert.IsTrue(opaque.IsKeywordEnabled(BlockRegistry.VariationKeyword));
            Assert.IsTrue(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword));
            Assert.IsNotNull(_blocks.Registry.SurfaceStyleDataTexture);
            Assert.IsNotNull(_blocks.Registry.TintGradientsTexture);

            _blocks.Registry.IsTextureVariationEnabled = false;
            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.VariationKeyword));
            Assert.IsTrue(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword));

            _blocks.Registry.IsSubBiomeTintEnabled = false;
            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword));

            _blocks.Registry.ApplyQualityOverrides(true, true);
            Assert.IsTrue(opaque.IsKeywordEnabled(BlockRegistry.VariationKeyword));
            Assert.IsTrue(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword));

            _blocks.Registry.ApplyQualityOverrides(false, false);
            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.VariationKeyword));
            Assert.IsFalse(opaque.IsKeywordEnabled(BlockRegistry.TintKeyword));
        }
    }
}
