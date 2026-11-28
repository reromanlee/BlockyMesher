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
    }
}
