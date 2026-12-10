using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>
    /// Shows face texture previews alongside quick surface variation and sub-biome tint presets,
    /// syncing live LUT updates to referencing registries without manual rebuilds.
    /// </summary>
    [CustomEditor(typeof(BlockDefinition), true), CanEditMultipleObjects]
    public sealed class BlockDefinitionEditor : UnityEditor.Editor
    {
        private static readonly string[] FaceNames = { "Right", "Left", "Up", "Down", "Forward", "Back" };
        private static readonly string[] FaceFields = { "right", "left", "up", "down", "forward", "back" };
        private static readonly string[] SideFields = { "left", "forward", "back" };
        private static readonly string[] ExcludedProperties =
        {
            nameof(BlockDefinition.textures),
            nameof(BlockDefinition.textureVariation),
            nameof(BlockDefinition.subBiomeTint),
        };

        private SerializedProperty _textures;
        private SerializedProperty _textureVariation;
        private SerializedProperty _subBiomeTint;
        private Texture2DArray _textureArray;
        private readonly Dictionary<int, Texture2D> _previews = new Dictionary<int, Texture2D>();

        private void OnEnable()
        {
            _textures = serializedObject.FindProperty(nameof(BlockDefinition.textures));
            _textureVariation = serializedObject.FindProperty(nameof(BlockDefinition.textureVariation));
            _subBiomeTint = serializedObject.FindProperty(nameof(BlockDefinition.subBiomeTint));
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
            EditorGUI.BeginChangeCheck();
            DrawPropertiesExcluding(serializedObject, ExcludedProperties);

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

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Surface Variation and Sub-Biome Tint", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Isotropic Preset"))
                {
                    ApplyPreset(BlockVariationMode.RotateAndMirror, BlockVariationMode.RotateAndMirror, true, BlockFaceMask.All, 0.03f, BlockFaceMask.All);
                }
                if (GUILayout.Button("Grass-Like Preset"))
                {
                    ApplyPreset(BlockVariationMode.RotateAndMirror, BlockVariationMode.MirrorHorizontal, true, BlockFaceMask.TopBottom, 0.025f, BlockFaceMask.Up);
                }
                if (GUILayout.Button("Reset Surface"))
                {
                    ResetSurface();
                }
            }

            if (_textureVariation != null)
            {
                EditorGUILayout.PropertyField(_textureVariation, new GUIContent("Texture Variation"), true);
            }
            if (_subBiomeTint != null)
            {
                EditorGUILayout.PropertyField(_subBiomeTint, new GUIContent("Sub-Biome Tint"), true);
            }

            bool didChange = EditorGUI.EndChangeCheck();
            if (serializedObject.ApplyModifiedProperties() || didChange)
            {
                RefreshReferencingRegistries();
            }
        }

        private void ApplyPreset(
            BlockVariationMode topBottomMode,
            BlockVariationMode sideMode,
            bool hasTexelOffset,
            BlockFaceMask texelOffsetFaces,
            float brightnessJitter,
            BlockFaceMask tintFaces)
        {
            if (_textureVariation != null)
            {
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.topBottomMode)).enumValueIndex = (int)topBottomMode;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.sideMode)).enumValueIndex = (int)sideMode;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.hasTexelOffset)).boolValue = hasTexelOffset;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.texelOffsetFaces)).intValue = (int)texelOffsetFaces;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.brightnessJitter)).floatValue = brightnessJitter;
                _textureVariation.isExpanded = true;
            }
            if (_subBiomeTint != null)
            {
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.faces)).intValue = (int)tintFaces;
                _subBiomeTint.isExpanded = true;
            }
        }

        private void ResetSurface()
        {
            if (_textureVariation != null)
            {
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.topBottomMode)).enumValueIndex = (int)BlockVariationMode.None;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.sideMode)).enumValueIndex = (int)BlockVariationMode.None;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.hasTexelOffset)).boolValue = false;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.texelOffsetFaces)).intValue = (int)BlockFaceMask.All;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.variantCount)).intValue = 1;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.variantFaces)).intValue = (int)BlockFaceMask.All;
                _textureVariation.FindPropertyRelative(nameof(BlockTextureVariation.brightnessJitter)).floatValue = 0f;
            }
            if (_subBiomeTint != null)
            {
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.isEnabled)).boolValue = false;
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.faces)).intValue = (int)BlockFaceMask.All;
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.strength)).floatValue = 1f;
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.scaleBlocks)).floatValue = BlockSubBiomeTint.DefaultScaleBlocks;
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.verticalInfluence)).floatValue = 0f;
                _subBiomeTint.FindPropertyRelative(nameof(BlockSubBiomeTint.isSnappedToBlocks)).boolValue = false;
            }
        }

        private void RefreshReferencingRegistries()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(BlockRegistry)))
            {
                var registry = AssetDatabase.LoadAssetAtPath<BlockRegistry>(AssetDatabase.GUIDToAssetPath(guid));
                if (registry == null || registry.blocks == null)
                {
                    continue;
                }
                for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
                {
                    if (targets[targetIndex] is BlockDefinition block && Array.IndexOf(registry.blocks, block) >= 0)
                    {
                        registry.ApplyMaterialSettings();
                        break;
                    }
                }
            }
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
