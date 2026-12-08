using System.IO;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Items;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>
    /// Bakes selected readable Texture2D or Sprite assets into prebuilt 3D item Mesh .asset files
    /// so runtime item drops require zero CPU extrusion.
    /// </summary>
    public static class ItemMeshBaker
    {
        private const string MenuPath = "Assets/Create/BlockyMesher/Bake 3D Item Mesh";

        [MenuItem(MenuPath, true)]
        private static bool CanBakeSelected()
        {
            Object selected = Selection.activeObject;
            return selected is Texture2D || selected is Sprite;
        }

        [MenuItem(MenuPath)]
        public static void BakeSelected()
        {
            Object selected = Selection.activeObject;
            if (selected is Sprite selectedSprite)
            {
                BakeAsset(selectedSprite, ItemBuildSettings.Default);
                return;
            }
            if (selected is Texture2D selectedTexture)
            {
                BakeAsset(selectedTexture, ItemBuildSettings.Default);
            }
        }

        /// <summary>Bakes a readable Texture2D into a persistent Mesh asset beside the source file.</summary>
        public static Mesh BakeAsset(Texture2D texture, ItemBuildSettings settings, string outputAssetPath = null)
        {
            settings.ShouldMarkNoLongerReadable = false;
            Mesh mesh = ItemMeshBuilder.Build(texture, settings);
            string targetPath = ResolveOutputPath(texture, outputAssetPath);
            SaveMeshAsset(mesh, targetPath);
            return mesh;
        }

        /// <summary>Bakes a Sprite into a persistent Mesh asset beside the source file.</summary>
        public static Mesh BakeAsset(Sprite sprite, ItemBuildSettings settings, string outputAssetPath = null)
        {
            settings.ShouldMarkNoLongerReadable = false;
            Mesh mesh = ItemMeshBuilder.Build(sprite, settings);
            string targetPath = ResolveOutputPath(sprite, outputAssetPath);
            SaveMeshAsset(mesh, targetPath);
            return mesh;
        }

        private static string ResolveOutputPath(Object source, string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath))
            {
                return explicitPath;
            }
            string sourcePath = AssetDatabase.GetAssetPath(source);
            string directory = !string.IsNullOrEmpty(sourcePath) ? Path.GetDirectoryName(sourcePath) : "Assets";
            string fileName = $"{source.name}Mesh.asset";
            string combined = Path.Combine(directory ?? "Assets", fileName).Replace('\\', '/');
            return AssetDatabase.GenerateUniqueAssetPath(combined);
        }

        private static void SaveMeshAsset(Mesh mesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
            }
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Mesh>(assetPath));
        }
    }
}
