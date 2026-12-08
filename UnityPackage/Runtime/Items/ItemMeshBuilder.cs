using System;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using UnityEngine;

namespace reromanlee.BlockyMesher.Items
{
    /// <summary>
    /// Stateless entry point generating Minecraft-style 3D extruded item meshes from 2D textures,
    /// sprites, or raw Color32 pixel spans. For frequent runtime rebuilds, reuse <see cref="ItemMeshWorkspace"/>.
    /// </summary>
    public static class ItemMeshBuilder
    {
        public const string ShaderName = "reromanlee/BlockyMesher/Item";

        /// <summary>Builds a new extruded 3D Mesh from a readable Texture2D.</summary>
        public static Mesh Build(Texture2D texture)
        {
            return Build(texture, ItemBuildSettings.Default);
        }

        /// <summary>Builds a new extruded 3D Mesh from a readable Texture2D using custom settings.</summary>
        public static Mesh Build(Texture2D texture, ItemBuildSettings settings)
        {
            if (texture == null)
            {
                throw new ArgumentNullException(nameof(texture));
            }
            Mesh mesh = CreateMesh(texture.name);
            bool isSucceeded = false;
            try
            {
                using (var workspace = new ItemMeshWorkspace(texture.width * texture.height))
                {
                    workspace.BuildInto(texture, mesh, settings);
                }
                isSucceeded = true;
                return mesh;
            }
            finally
            {
                if (!isSucceeded)
                {
                    UnityObjectLifecycle.Destroy(mesh);
                }
            }
        }

        /// <summary>Builds a new extruded 3D Mesh from a Sprite's atlas sub-rect.</summary>
        public static Mesh Build(Sprite sprite)
        {
            return Build(sprite, ItemBuildSettings.Default);
        }

        /// <summary>Builds a new extruded 3D Mesh from a Sprite's atlas sub-rect using custom settings.</summary>
        public static Mesh Build(Sprite sprite, ItemBuildSettings settings)
        {
            if (sprite == null)
            {
                throw new ArgumentNullException(nameof(sprite));
            }
            Mesh mesh = CreateMesh(sprite.name);
            bool isSucceeded = false;
            try
            {
                int initialCapacity = sprite.texture != null ? sprite.texture.width * sprite.texture.height : 256;
                using (var workspace = new ItemMeshWorkspace(initialCapacity))
                {
                    workspace.BuildInto(sprite, mesh, settings);
                }
                isSucceeded = true;
                return mesh;
            }
            finally
            {
                if (!isSucceeded)
                {
                    UnityObjectLifecycle.Destroy(mesh);
                }
            }
        }

        /// <summary>Builds a new extruded 3D Mesh from raw Color32 pixels (row-major bottom-to-top).</summary>
        public static Mesh Build(ReadOnlySpan<Color32> pixels, int width, int height, string meshName = "Blocky Item")
        {
            return Build(pixels, width, height, ItemBuildSettings.Default, meshName);
        }

        /// <summary>Builds a new extruded 3D Mesh from raw Color32 pixels using custom settings.</summary>
        public static Mesh Build(
            ReadOnlySpan<Color32> pixels,
            int width,
            int height,
            ItemBuildSettings settings,
            string meshName = "Blocky Item")
        {
            Mesh mesh = CreateMesh(meshName);
            bool isSucceeded = false;
            try
            {
                using (var workspace = new ItemMeshWorkspace(Mathf.Max(16, width * height)))
                {
                    workspace.BuildInto(pixels, width, height, mesh, settings);
                }
                isSucceeded = true;
                return mesh;
            }
            finally
            {
                if (!isSucceeded)
                {
                    UnityObjectLifecycle.Destroy(mesh);
                }
            }
        }

        /// <summary>Builds a new extruded 3D Mesh from a native Color32 pixel array with zero managed pixel copies.</summary>
        public static Mesh Build(
            NativeArray<Color32> pixels,
            int width,
            int height,
            ItemBuildSettings settings,
            string meshName = "Blocky Item")
        {
            Mesh mesh = CreateMesh(meshName);
            bool isSucceeded = false;
            try
            {
                using (var workspace = new ItemMeshWorkspace(16))
                {
                    workspace.BuildInto(pixels, width, height, new RectInt(0, 0, width, height), mesh, settings);
                }
                isSucceeded = true;
                return mesh;
            }
            finally
            {
                if (!isSucceeded)
                {
                    UnityObjectLifecycle.Destroy(mesh);
                }
            }
        }

        private static Mesh CreateMesh(string meshName)
        {
            return new Mesh
            {
                name = string.IsNullOrEmpty(meshName) ? "Blocky Item" : meshName,
            };
        }
    }
}
