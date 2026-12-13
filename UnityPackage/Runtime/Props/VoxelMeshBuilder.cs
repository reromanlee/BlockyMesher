using System;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;

namespace reromanlee.BlockyMesher.Props
{
    /// <summary>
    /// Stateless entry point generating 3-axis greedy vertex-color 3D meshes from <see cref="VoxelModelAsset"/>
    /// assets or raw palette-indexed sub-voxel grids. Reuse <see cref="VoxelMeshWorkspace"/> for frequent rebuilds.
    /// </summary>
    public static class VoxelMeshBuilder
    {
        public const string ShaderName = "reromanlee/BlockyMesher/Prop";

        /// <summary>Builds a new 3D prop Mesh from a <see cref="VoxelModelAsset"/> using default settings.</summary>
        public static Mesh Build(VoxelModelAsset model)
        {
            return Build(model, VoxelBuildSettings.Default);
        }

        /// <summary>Builds a new 3D prop Mesh from a <see cref="VoxelModelAsset"/> using custom settings.</summary>
        public static Mesh Build(VoxelModelAsset model, VoxelBuildSettings settings)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            Mesh mesh = CreateMesh(model.name);
            bool isSucceeded = false;
            try
            {
                using (var workspace = new VoxelMeshWorkspace(model.Volume))
                {
                    workspace.BuildInto(model, mesh, settings);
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

        /// <summary>Builds a new 3D prop Mesh from raw palette-indexed voxels (X fastest, then Z, then Y).</summary>
        public static Mesh Build(
            ReadOnlySpan<byte> voxels,
            int sizeX,
            int sizeY,
            int sizeZ,
            ReadOnlySpan<Color32> palette,
            VoxelBuildSettings settings,
            string meshName = "Blocky Prop")
        {
            Mesh mesh = CreateMesh(meshName);
            bool isSucceeded = false;
            try
            {
                int capacity = Mathf.Clamp(
                    sizeX * sizeY * sizeZ,
                    16,
                    VoxelModelAsset.MaxDimension * VoxelModelAsset.MaxDimension * VoxelModelAsset.MaxDimension);
                using (var workspace = new VoxelMeshWorkspace(capacity))
                {
                    workspace.BuildInto(voxels, sizeX, sizeY, sizeZ, palette, mesh, settings);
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
                name = string.IsNullOrEmpty(meshName) ? "Blocky Prop" : meshName,
            };
        }
    }
}
