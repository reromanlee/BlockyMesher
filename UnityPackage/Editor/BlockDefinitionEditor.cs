using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>Shows the texture of each face next to its layer number, taken from a registry that lists the block.</summary>
    [CustomEditor(typeof(BlockDefinition), true), CanEditMultipleObjects]
    public sealed class BlockDefinitionEditor : UnityEditor.Editor
    {
        private static readonly string[] FaceNames = { "Right", "Left", "Up", "Down", "Forward", "Back" };
        private static readonly string[] FaceFields = { "right", "left", "up", "down", "forward", "back" };
        private static readonly string[] SideFields = { "left", "forward", "back" };

        private SerializedProperty _textures;
        private Texture2DArray _textureArray;
        private readonly Dictionary<int, Texture2D> _previews = new Dictionary<int, Texture2D>();

        private void OnEnable()
        {
            _textures = serializedObject.FindProperty(nameof(BlockDefinition.textures));
            _textureArray = FindTextures((BlockDefinition)target);
        }

        private void OnDisable()
        {
            foreach (Texture2D preview in _previews.Values)
            {
                if (preview != null)
                {
                    DestroyImmediate(preview);
                }
            }
            _previews.Clear();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, nameof(BlockDefinition.textures));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Textures", EditorStyles.boldLabel);
            if (_textureArray == null)
            {
                EditorGUILayout.HelpBox("List this block in a Block Registry with a texture array to see its textures here.", MessageType.None);
            }

            if (_textures != null)
            {
                for (int face = 0; face < FaceFields.Length; face++)
                {
                    SerializedProperty layer = _textures.FindPropertyRelative(FaceFields[face]);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PropertyField(layer, new GUIContent(FaceNames[face]));
                        Rect rect = GUILayoutUtility.GetRect(32f, 32f, GUILayout.Width(32f));
                        Texture2D preview = Preview(layer.intValue);
                        if (preview != null)
                        {
                            EditorGUI.DrawPreviewTexture(rect, preview);
                        }
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    SerializedProperty right = _textures.FindPropertyRelative("right");
                    if (GUILayout.Button("Right on All Faces"))
                    {
                        foreach (string field in FaceFields)
                        {
                            _textures.FindPropertyRelative(field).intValue = right.intValue;
                        }
                    }
                    if (GUILayout.Button("Right on All Sides"))
                    {
                        foreach (string field in SideFields)
                        {
                            _textures.FindPropertyRelative(field).intValue = right.intValue;
                        }
                    }
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>A texture array layer copied into a plain texture on the GPU, which the inspector can draw.</summary>
        private Texture2D Preview(int layer)
        {
            if (_textureArray == null || layer < 0 || layer >= _textureArray.depth)
            {
                return null;
            }
            if (_previews.TryGetValue(layer, out Texture2D preview) && preview != null)
            {
                return preview;
            }
            preview = new Texture2D(_textureArray.width, _textureArray.height, _textureArray.format, false)
            {
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave,
            };
            Graphics.CopyTexture(_textureArray, layer, 0, preview, 0, 0);
            _previews[layer] = preview;
            return preview;
        }

        private static Texture2DArray FindTextures(BlockDefinition block)
        {
            if (block == null)
            {
                return null;
            }
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(BlockRegistry)))
            {
                var registry = AssetDatabase.LoadAssetAtPath<BlockRegistry>(AssetDatabase.GUIDToAssetPath(guid));
                if (registry != null && registry.textures != null && registry.blocks != null && Array.IndexOf(registry.blocks, block) >= 0)
                {
                    return registry.textures;
                }
            }
            return null;
        }
    }
}
