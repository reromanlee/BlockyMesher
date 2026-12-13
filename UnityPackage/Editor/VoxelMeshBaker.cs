using System;
using System.IO;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Props;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>
    /// Bakes <see cref="VoxelModelAsset"/> assets into persistent readable 3D <see cref="Mesh"/> .asset files,
    /// updating existing Mesh GUIDs in place via <see cref="EditorUtility.CopySerialized"/> so prefab references
    /// and ahead-of-time outline caches remain intact.
    /// </summary>
    public static class VoxelMeshBaker
    {
        public const string MenuPath = "Assets/Create/BlockyMesher/Bake 3D Voxel Prop Mesh";

        [MenuItem(MenuPath, true)]
        private static bool CanBakeSelected()
        {
            Object[] selection = Selection.objects;
            if (selection == null || selection.Length == 0)
            {
                return false;
            }
            for (int index = 0; index < selection.Length; index++)
            {
                if (selection[index] is VoxelModelAsset)
                {
                    return true;
                }
            }
            return false;
        }

        [MenuItem(MenuPath)]
        public static void BakeSelected()
        {
            Object[] selection = Selection.objects;
            if (selection == null)
            {
                return;
            }
            for (int index = 0; index < selection.Length; index++)
            {
                if (selection[index] is VoxelModelAsset selectedModel)
                {
                    BakeAsset(selectedModel, VoxelBuildSettings.Default);
                }
            }
        }

        /// <summary>Bakes a <see cref="VoxelModelAsset"/> into a persistent readable Mesh asset using default settings.</summary>
        public static Mesh BakeAsset(VoxelModelAsset model, string outputAssetPath = null)
        {
            return BakeAsset(model, VoxelBuildSettings.Default, outputAssetPath);
        }

        /// <summary>
        /// Bakes a <see cref="VoxelModelAsset"/> into a persistent readable Mesh asset, updating any existing Mesh
        /// at <paramref name="outputAssetPath"/> in place without changing its GUID.
        /// </summary>
        public static Mesh BakeAsset(VoxelModelAsset model, VoxelBuildSettings settings, string outputAssetPath = null)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            settings.ShouldMarkNoLongerReadable = false;
            Mesh builtMesh = VoxelMeshBuilder.Build(model, settings);
            builtMesh.name = string.IsNullOrEmpty(model.name) ? "VoxelPropMesh" : $"{model.name}Mesh";
            string targetPath = ResolveOutputPath(model, outputAssetPath);
            return SaveMeshAsset(builtMesh, targetPath);
        }

        public static string ResolveDefaultOutputPath(VoxelModelAsset model)
        {
            return ResolveOutputPath(model, null);
        }

        private static string ResolveOutputPath(VoxelModelAsset source, string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath))
            {
                return explicitPath.Replace('\\', '/');
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string directory = !string.IsNullOrEmpty(sourcePath) ? Path.GetDirectoryName(sourcePath) : "Assets";
            string baseName = string.IsNullOrEmpty(source.name) ? "VoxelProp" : source.name;
            string combined = Path.Combine(directory ?? "Assets", $"{baseName}Mesh.asset").Replace('\\', '/');

            if (AssetDatabase.LoadAssetAtPath<Mesh>(combined) != null)
            {
                return combined;
            }
            if (AssetDatabase.LoadMainAssetAtPath(combined) != null)
            {
                return AssetDatabase.GenerateUniqueAssetPath(combined);
            }
            return combined;
        }

        private static Mesh SaveMeshAsset(Mesh builtMesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            Mesh persisted;
            if (existing != null)
            {
                string preservedName = existing.name;
                EditorUtility.CopySerialized(builtMesh, existing);
                existing.name = string.IsNullOrEmpty(preservedName) ? builtMesh.name : preservedName;
                Object.DestroyImmediate(builtMesh);
                EditorUtility.SetDirty(existing);
                persisted = existing;
            }
            else
            {
                string directory = Path.GetDirectoryName(assetPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                    AssetDatabase.Refresh();
                }
                AssetDatabase.CreateAsset(builtMesh, assetPath);
                persisted = builtMesh;
            }

            AssetDatabase.SaveAssets();
            if (!Application.isBatchMode)
            {
                EditorGUIUtility.PingObject(persisted);
            }
            return persisted;
        }
    }
}
