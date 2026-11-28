using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>Points out everything that would make the registry's blocks render or save incorrectly.</summary>
    [CustomEditor(typeof(BlockRegistry))]
    public sealed class BlockRegistryEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var registry = (BlockRegistry)target;
            List<string> problems = registry.Validate();
            EditorGUILayout.Space();

            if (problems.Count == 0)
            {
                int blockCount = registry.blocks != null ? registry.blocks.Length : 0;
                EditorGUILayout.HelpBox($"{blockCount} blocks, nothing to fix.", MessageType.Info);
            }
            else
            {
                foreach (string problem in problems)
                {
                    EditorGUILayout.HelpBox(problem, MessageType.Error);
                }
            }

            if (HasNonRepeatWrapMode(registry.textures))
            {
                if (GUILayout.Button("Set Texture Array Wrap Mode to Repeat"))
                {
                    SetWrapModeRepeat(registry.textures);
                }
            }
        }

        private static bool HasNonRepeatWrapMode(Texture2DArray textures)
        {
            if (textures == null)
            {
                return false;
            }
            return textures.wrapMode != TextureWrapMode.Repeat ||
                textures.wrapModeU != TextureWrapMode.Repeat ||
                textures.wrapModeV != TextureWrapMode.Repeat;
        }

        private static void SetWrapModeRepeat(Texture2DArray textures)
        {
            if (textures == null)
            {
                return;
            }
            string assetPath = AssetDatabase.GetAssetPath(textures);
            var importer = !string.IsNullOrEmpty(assetPath) ? AssetImporter.GetAtPath(assetPath) as TextureImporter : null;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.wrapModeU = TextureWrapMode.Repeat;
                importer.wrapModeV = TextureWrapMode.Repeat;
                importer.wrapModeW = TextureWrapMode.Repeat;
                importer.SaveAndReimport();
                return;
            }

            Undo.RecordObject(textures, "Set Texture Array Wrap Mode to Repeat");
            textures.wrapMode = TextureWrapMode.Repeat;
            textures.wrapModeU = TextureWrapMode.Repeat;
            textures.wrapModeV = TextureWrapMode.Repeat;
            textures.wrapModeW = TextureWrapMode.Repeat;
            EditorUtility.SetDirty(textures);
            if (!string.IsNullOrEmpty(assetPath))
            {
                AssetDatabase.SaveAssets();
            }
        }
    }
}
