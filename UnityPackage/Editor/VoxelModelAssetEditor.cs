using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="VoxelModelAsset"/> displaying sub-voxel footprint metrics,
    /// coordinate-preserving resize controls, and 1-click sculpting, PNG slice exchange, and Mesh baking.
    /// </summary>
    [CustomEditor(typeof(VoxelModelAsset))]
    public sealed class VoxelModelAssetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var model = (VoxelModelAsset)target;
            Vector3 localSize = model.LocalSize;

            EditorGUILayout.LabelField("Sub-Voxel Model", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Footprint",
                $"{model.SizeX} x {model.SizeY} x {model.SizeZ} px @ {model.PixelsPerUnit} PPU = {localSize.x:0.##} x {localSize.y:0.##} x {localSize.z:0.##} units");
            EditorGUILayout.LabelField(
                "Occupancy",
                $"{model.CountSolidVoxels()} / {model.Volume} solid voxels ({Mathf.Max(0, model.Palette.Length - 1)} palette colors)");

            EditorGUILayout.Space(4f);
            Vector3Int currentSize = model.Size;
            Vector3Int editedSize = EditorGUILayout.Vector3IntField("Size (X, Y, Z)", currentSize);
            editedSize.x = Mathf.Clamp(editedSize.x, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            editedSize.y = Mathf.Clamp(editedSize.y, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            editedSize.z = Mathf.Clamp(editedSize.z, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            if (editedSize != currentSize)
            {
                Undo.RecordObject(model, "Resize Voxel Model");
                model.Resize(editedSize.x, editedSize.y, editedSize.z, true);
                EditorUtility.SetDirty(model);
            }

            int currentPpu = model.PixelsPerUnit;
            int nextPpu = EditorGUILayout.IntSlider("Pixels Per Unit", currentPpu, VoxelModelAsset.MinPixelsPerUnit, VoxelModelAsset.MaxPixelsPerUnit);
            if (nextPpu != currentPpu)
            {
                Undo.RecordObject(model, "Change Voxel Pixels Per Unit");
                model.PixelsPerUnit = nextPpu;
                EditorUtility.SetDirty(model);
            }

            Vector3 currentPivot = model.Pivot;
            Vector3 nextPivot = EditorGUILayout.Vector3Field("Pivot", currentPivot);
            if (nextPivot != currentPivot)
            {
                Undo.RecordObject(model, "Change Voxel Pivot");
                model.Pivot = nextPivot;
                EditorUtility.SetDirty(model);
            }

            serializedObject.Update();
            SerializedProperty paletteProperty = serializedObject.FindProperty("palette");
            if (paletteProperty != null)
            {
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(paletteProperty, new GUIContent("Palette (Index 0 = Air)"), true);
                if (EditorGUI.EndChangeCheck())
                {
                    serializedObject.ApplyModifiedProperties();
                }
            }

            EditorGUILayout.Space(6f);
            if (GUILayout.Button("Open in 3D Voxel Sculptor", GUILayout.Height(26f)))
            {
                VoxelSculptorWindow.Open(model);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Bake 3D Prop Mesh"))
                {
                    VoxelMeshBaker.BakeAsset(model);
                }
                if (GUILayout.Button("Import Slice PNG..."))
                {
                    string path = EditorUtility.OpenFilePanel("Import Horizontal Y-Slice PNG Strip", "Assets", "png");
                    if (!string.IsNullOrEmpty(path))
                    {
                        Undo.RecordObject(model, "Import Voxel PNG Strip");
                        if (!VoxelSliceStripCodec.TryImportFromPngFile(path, model.Size, model, out string error))
                        {
                            EditorUtility.DisplayDialog("Slice Strip Import Failed", error, "OK");
                        }
                        else
                        {
                            EditorUtility.SetDirty(model);
                        }
                    }
                }
                if (GUILayout.Button("Export Slice PNG..."))
                {
                    string defaultName = string.IsNullOrEmpty(model.name) ? "VoxelModel_Slices" : $"{model.name}_Slices";
                    string path = EditorUtility.SaveFilePanel("Export Horizontal Y-Slice PNG Strip", "Assets", defaultName, "png");
                    if (!string.IsNullOrEmpty(path))
                    {
                        VoxelSliceStripCodec.ExportToPngFile(model, path);
                        AssetDatabase.Refresh();
                    }
                }
            }
        }
    }
}
