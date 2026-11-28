using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using UnityEngine;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Minimal reusable BlockRegistry fixture covering all render passes, lights, and collider flags.</summary>
    internal sealed class TestBlocks : IDisposable
    {
        public const ushort Air = 0;
        public const ushort Stone = 1;
        public const ushort Glass = 2;
        public const ushort Leaves = 3;
        public const ushort RedLamp = 4;
        public const ushort BlueLamp = 5;
        public const ushort Water = 6;
        public const ushort Dirt = 7;

        public readonly BlockRegistry Registry;
        public BlockLookupTable Table;

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        public TestBlocks()
        {
            Registry = Create<BlockRegistry>();
            Registry.blocks = new[]
            {
                Block("Stone", Stone, RenderPass.Opaque, textures: new FaceTextureIndices(10)),
                Block("Glass", Glass, RenderPass.Cutout, allowsLight: true, hidesSameNeighbor: true, textures: new FaceTextureIndices(20)),
                Block("Leaves", Leaves, RenderPass.Cutout, textures: new FaceTextureIndices(30)),
                Block("RedLamp", RedLamp, RenderPass.Opaque, emissionLevel: 7, lightColor: Color.red),
                Block("BlueLamp", BlueLamp, RenderPass.Opaque, emissionLevel: 5, lightColor: Color.blue),
                Block("Water", Water, RenderPass.Transparent, allowsLight: true, hidesSameNeighbor: true, isCollidable: false),
                Block("Dirt", Dirt, RenderPass.Opaque, textures: new FaceTextureIndices(1, 2, 3)),
            };
            Table = Registry.Bake(Allocator.Persistent);
        }

        public BlockDefinition Block(
            string name,
            ushort id,
            RenderPass renderPass,
            bool allowsLight = false,
            int emissionLevel = 0,
            Color? lightColor = null,
            bool hidesSameNeighbor = false,
            bool isCollidable = true,
            FaceTextureIndices textures = default)
        {
            BlockDefinition block = Create<BlockDefinition>();
            block.name = name;
            block.id = id;
            block.renderPass = renderPass;
            block.allowsLight = allowsLight;
            block.emissionLevel = emissionLevel;
            block.lightColor = lightColor ?? Color.white;
            block.hidesSameNeighborFaces = hidesSameNeighbor;
            block.isCollidable = isCollidable;
            block.textures = textures;
            return block;
        }

        public T Create<T>() where T : ScriptableObject
        {
            T instance = ScriptableObject.CreateInstance<T>();
            _created.Add(instance);
            return instance;
        }

        public void Dispose()
        {
            Table.Dispose();
            for (int index = 0; index < _created.Count; index++)
            {
                UnityEngine.Object.DestroyImmediate(_created[index]);
            }
            _created.Clear();
        }
    }
}
