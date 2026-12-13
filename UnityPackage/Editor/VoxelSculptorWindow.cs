using System;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Props;
using reromanlee.BlockyMesher.Rendering;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    public enum VoxelSculptTool
    {
        Add = 0,
        Erase = 1,
        Paint = 2,
        Eyedropper = 3,
        BoxFill = 4,
    }

    public struct VoxelPickHit
    {
        public bool DidHitVoxel;
        public bool DidHitWorkPlane;
        public Vector3Int VoxelCell;
        public Vector3Int PlacementCell;
        public Vector3Int FaceNormal;
    }

    /// <summary>
    /// Interactive 3D sub-voxel pixel sculptor window with orbit/pan/zoom PreviewRenderUtility viewport,
    /// DDA sub-voxel ray picking, X/Z mirror symmetry, Y-layer isolation, palette editing, Undo history,
    /// PNG slice-strip import/export, and 1-click Mesh asset baking.
    /// </summary>
    public sealed class VoxelSculptorWindow : EditorWindow
    {
        private static readonly string[] ToolLabels = { "Add", "Erase", "Paint", "Pick", "Box Fill" };

        [SerializeField] private VoxelModelAsset targetModel;
        [SerializeField] private VoxelSculptTool activeTool = VoxelSculptTool.Add;
        [SerializeField] private byte activePaletteIndex = 1;
        [SerializeField] private bool isMirrorXEnabled;
        [SerializeField] private bool isMirrorZEnabled;
        [SerializeField] private bool isLayerFilterEnabled;
        [SerializeField] private bool isSingleLayerIsolated;
        [SerializeField] private int isolatedLayerY;
        [SerializeField] private int workPlaneY;

        private PreviewRenderUtility _previewUtility;
        private VoxelMeshWorkspace _previewWorkspace;
        private Mesh _previewMesh;
        private Mesh _gridFloorMesh;
        private Material _previewMaterial;
        private Material _wireMaterial;
        private byte[] _filteredVoxelScratch = Array.Empty<byte>();
        private bool _isPreviewDirty = true;

        private float _orbitYawDegrees = -35f;
        private float _orbitPitchDegrees = 28f;
        private float _orbitDistance = 2.6f;
        private Vector3 _orbitPivot = new Vector3(0f, 0.5f, 0f);
        private Vector2 _sidebarScroll;
        private readonly GUIContent _slotColorLabel = new GUIContent();

        private bool _isDraggingBoxFill;
        private Vector3Int _boxFillStartCell;
        private Vector3Int _boxFillCurrentCell;

        public VoxelModelAsset TargetModel
        {
            get => targetModel;
            set
            {
                if (targetModel == value)
                {
                    return;
                }
                targetModel = value;
                ClampStateToModel();
                FrameModel();
                MarkPreviewDirty();
            }
        }

        public VoxelSculptTool ActiveTool
        {
            get => activeTool;
            set => activeTool = value;
        }

        public byte ActivePaletteIndex
        {
            get => activePaletteIndex;
            set => activePaletteIndex = (byte)Mathf.Clamp(value, 1, VoxelModelAsset.MaxSolidColorCount);
        }

        public bool IsMirrorXEnabled
        {
            get => isMirrorXEnabled;
            set => isMirrorXEnabled = value;
        }

        public bool IsMirrorZEnabled
        {
            get => isMirrorZEnabled;
            set => isMirrorZEnabled = value;
        }

        public bool IsLayerFilterEnabled
        {
            get => isLayerFilterEnabled;
            set
            {
                if (isLayerFilterEnabled == value)
                {
                    return;
                }
                isLayerFilterEnabled = value;
                MarkPreviewDirty();
            }
        }

        public bool IsSingleLayerIsolated
        {
            get => isSingleLayerIsolated;
            set
            {
                if (isSingleLayerIsolated == value)
                {
                    return;
                }
                isSingleLayerIsolated = value;
                MarkPreviewDirty();
            }
        }

        public int IsolatedLayerY
        {
            get => isolatedLayerY;
            set
            {
                int maxLayer = targetModel != null ? targetModel.SizeY - 1 : 0;
                int clamped = Mathf.Clamp(value, 0, Mathf.Max(0, maxLayer));
                if (isolatedLayerY == clamped)
                {
                    return;
                }
                isolatedLayerY = clamped;
                MarkPreviewDirty();
            }
        }

        [MenuItem("Window/BlockyMesher/3D Voxel Sculptor")]
        public static void OpenMenu()
        {
            Open(Selection.activeObject as VoxelModelAsset);
        }

        public static VoxelSculptorWindow Open(VoxelModelAsset model)
        {
            var window = GetWindow<VoxelSculptorWindow>("3D Voxel Sculptor");
            window.minSize = new Vector2(620f, 420f);
            if (model != null)
            {
                window.TargetModel = model;
            }
            window.Show();
            return window;
        }

        /// <summary>
        /// Exact Amanatides and Woo 3D sub-voxel raycast against a <see cref="VoxelModelAsset"/> in mesh local space,
        /// falling back to the horizontal work plane <paramref name="floorLayerY"/> when no solid voxel is hit.
        /// </summary>
        public static bool TryPickModel(
            VoxelModelAsset model,
            Ray localRay,
            out VoxelPickHit hit,
            int minVisibleY = 0,
            int maxVisibleY = int.MaxValue,
            int floorLayerY = 0)
        {
            hit = default;
            if (model == null || localRay.direction.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            Vector3 directionNormalized = localRay.direction.normalized;
            int sizeX = model.SizeX;
            int sizeY = model.SizeY;
            int sizeZ = model.SizeZ;
            float pixelsPerUnit = model.PixelsPerUnit;
            Vector3 gridOriginOffset = -Vector3.Scale(model.Pivot, model.LocalSize);

            Vector3 gridRayOrigin = (localRay.origin - gridOriginOffset) * pixelsPerUnit;
            Vector3 gridRayDirection = directionNormalized;

            int clampedMinY = Mathf.Clamp(minVisibleY, 0, sizeY - 1);
            int clampedMaxY = Mathf.Clamp(maxVisibleY, clampedMinY, sizeY - 1);

            if (TryIntersectAabb(
                gridRayOrigin,
                gridRayDirection,
                Vector3.zero,
                new Vector3(sizeX, sizeY, sizeZ),
                out float tEnter,
                out float tExit,
                out Vector3Int entryNormal))
            {
                float startDistance = Mathf.Max(0f, tEnter + 1e-4f);
                Vector3 startPoint = gridRayOrigin + gridRayDirection * startDistance;
                var cell = new Vector3Int(
                    Mathf.Clamp(Mathf.FloorToInt(startPoint.x), 0, sizeX - 1),
                    Mathf.Clamp(Mathf.FloorToInt(startPoint.y), 0, sizeY - 1),
                    Mathf.Clamp(Mathf.FloorToInt(startPoint.z), 0, sizeZ - 1));

                var step = new Vector3Int(
                    Math.Sign(gridRayDirection.x),
                    Math.Sign(gridRayDirection.y),
                    Math.Sign(gridRayDirection.z));
                var delta = new Vector3(
                    Mathf.Abs(gridRayDirection.x) > 1e-6f ? Mathf.Abs(1f / gridRayDirection.x) : float.PositiveInfinity,
                    Mathf.Abs(gridRayDirection.y) > 1e-6f ? Mathf.Abs(1f / gridRayDirection.y) : float.PositiveInfinity,
                    Mathf.Abs(gridRayDirection.z) > 1e-6f ? Mathf.Abs(1f / gridRayDirection.z) : float.PositiveInfinity);
                var next = new Vector3(
                    NextBoundary(startPoint.x, gridRayDirection.x, cell.x),
                    NextBoundary(startPoint.y, gridRayDirection.y, cell.y),
                    NextBoundary(startPoint.z, gridRayDirection.z, cell.z));

                float maxLocalTravel = Mathf.Max(0f, tExit - startDistance) + 1e-3f;
                float traveled = 0f;
                Vector3Int faceNormal = tEnter >= 0f ? entryNormal : Vector3Int.zero;
                int maxSteps = sizeX + sizeY + sizeZ + 4;

                for (int stepIndex = 0; stepIndex < maxSteps && traveled <= maxLocalTravel; stepIndex++)
                {
                    if (cell.x < 0 || cell.x >= sizeX || cell.y < 0 || cell.y >= sizeY || cell.z < 0 || cell.z >= sizeZ)
                    {
                        break;
                    }

                    if (cell.y >= clampedMinY && cell.y <= clampedMaxY && model.GetVoxel(cell) != 0)
                    {
                        hit = new VoxelPickHit
                        {
                            DidHitVoxel = true,
                            VoxelCell = cell,
                            PlacementCell = cell + faceNormal,
                            FaceNormal = faceNormal,
                        };
                        return true;
                    }

                    if (next.x < next.y && next.x < next.z)
                    {
                        cell.x += step.x;
                        traveled = next.x;
                        next.x += delta.x;
                        faceNormal = new Vector3Int(-step.x, 0, 0);
                    }
                    else if (next.y < next.z)
                    {
                        cell.y += step.y;
                        traveled = next.y;
                        next.y += delta.y;
                        faceNormal = new Vector3Int(0, -step.y, 0);
                    }
                    else
                    {
                        cell.z += step.z;
                        traveled = next.z;
                        next.z += delta.z;
                        faceNormal = new Vector3Int(0, 0, -step.z);
                    }
                }
            }

            int clampedFloorY = Mathf.Clamp(floorLayerY, 0, sizeY - 1);
            if (Mathf.Abs(gridRayDirection.y) > 1e-6f)
            {
                float planeT = (clampedFloorY - gridRayOrigin.y) / gridRayDirection.y;
                if (planeT >= 0f)
                {
                    Vector3 planePoint = gridRayOrigin + gridRayDirection * planeT;
                    int floorX = Mathf.FloorToInt(planePoint.x);
                    int floorZ = Mathf.FloorToInt(planePoint.z);
                    if ((uint)floorX < (uint)sizeX && (uint)floorZ < (uint)sizeZ)
                    {
                        var floorCell = new Vector3Int(floorX, clampedFloorY, floorZ);
                        hit = new VoxelPickHit
                        {
                            DidHitVoxel = false,
                            DidHitWorkPlane = true,
                            VoxelCell = floorCell,
                            PlacementCell = floorCell,
                            FaceNormal = Vector3Int.up,
                        };
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Applies the active sculpt tool using a pick result, recording Undo history and X/Z mirror symmetry.</summary>
        public bool ApplyPick(VoxelPickHit hit)
        {
            if (targetModel == null || (!hit.DidHitVoxel && !hit.DidHitWorkPlane))
            {
                return false;
            }

            EnsureActivePaletteCapacity();
            switch (activeTool)
            {
                case VoxelSculptTool.Add:
                {
                    Vector3Int targetCell = hit.DidHitVoxel ? hit.PlacementCell : hit.VoxelCell;
                    if (!targetModel.IsInBounds(targetCell.x, targetCell.y, targetCell.z))
                    {
                        return false;
                    }
                    RecordModelUndo("Add Voxel");
                    SetSymmetricVoxel(targetCell, activePaletteIndex);
                    CommitModelEdit();
                    return true;
                }
                case VoxelSculptTool.Erase:
                {
                    if (!hit.DidHitVoxel)
                    {
                        return false;
                    }
                    RecordModelUndo("Erase Voxel");
                    SetSymmetricVoxel(hit.VoxelCell, 0);
                    CommitModelEdit();
                    return true;
                }
                case VoxelSculptTool.Paint:
                {
                    if (!hit.DidHitVoxel)
                    {
                        return false;
                    }
                    RecordModelUndo("Paint Voxel");
                    SetSymmetricVoxel(hit.VoxelCell, activePaletteIndex);
                    CommitModelEdit();
                    return true;
                }
                case VoxelSculptTool.Eyedropper:
                {
                    if (!hit.DidHitVoxel)
                    {
                        return false;
                    }
                    byte sampled = targetModel.GetVoxel(hit.VoxelCell);
                    if (sampled == 0)
                    {
                        return false;
                    }
                    activePaletteIndex = sampled;
                    Repaint();
                    return true;
                }
                case VoxelSculptTool.BoxFill:
                {
                    Vector3Int targetCell = hit.DidHitVoxel ? hit.PlacementCell : hit.VoxelCell;
                    if (!targetModel.IsInBounds(targetCell.x, targetCell.y, targetCell.z))
                    {
                        return false;
                    }
                    return ApplyBoxFill(targetCell, targetCell, activePaletteIndex);
                }
                default:
                    return false;
            }
        }

        /// <summary>Fills an axis-aligned sub-voxel box (plus active X/Z mirror counterparts) with Undo support.</summary>
        public bool ApplyBoxFill(Vector3Int firstCorner, Vector3Int secondCorner, byte paletteIndex)
        {
            if (targetModel == null)
            {
                return false;
            }

            Vector3Int min = Vector3Int.Min(firstCorner, secondCorner);
            Vector3Int max = Vector3Int.Max(firstCorner, secondCorner);
            min = new Vector3Int(
                Mathf.Clamp(min.x, 0, targetModel.SizeX - 1),
                Mathf.Clamp(min.y, 0, targetModel.SizeY - 1),
                Mathf.Clamp(min.z, 0, targetModel.SizeZ - 1));
            max = new Vector3Int(
                Mathf.Clamp(max.x, 0, targetModel.SizeX - 1),
                Mathf.Clamp(max.y, 0, targetModel.SizeY - 1),
                Mathf.Clamp(max.z, 0, targetModel.SizeZ - 1));

            if (paletteIndex > 0)
            {
                EnsurePaletteCapacityFor(paletteIndex);
            }

            RecordModelUndo(paletteIndex == 0 ? "Box Erase Voxels" : "Box Fill Voxels");
            for (int y = min.y; y <= max.y; y++)
            {
                for (int z = min.z; z <= max.z; z++)
                {
                    for (int x = min.x; x <= max.x; x++)
                    {
                        SetSymmetricVoxel(new Vector3Int(x, y, z), paletteIndex);
                    }
                }
            }
            CommitModelEdit();
            return true;
        }

        public Mesh BakeTargetModel(string outputAssetPath = null)
        {
            if (targetModel == null)
            {
                return null;
            }
            return VoxelMeshBaker.BakeAsset(targetModel, VoxelBuildSettings.Default, outputAssetPath);
        }

        private void OnEnable()
        {
            Undo.undoRedoPerformed += HandleUndoRedo;
            if (targetModel == null && Selection.activeObject is VoxelModelAsset selectedModel)
            {
                targetModel = selectedModel;
            }
            ClampStateToModel();
            MarkPreviewDirty();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= HandleUndoRedo;
            ReleaseResources();
        }

        private void OnSelectionChange()
        {
            if (targetModel == null && Selection.activeObject is VoxelModelAsset selectedModel)
            {
                TargetModel = selectedModel;
                Repaint();
            }
        }

        private void HandleUndoRedo()
        {
            ClampStateToModel();
            MarkPreviewDirty();
            Repaint();
        }

        private void OnGUI()
        {
            DrawTopToolbar();

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSidebar();
                Rect viewportRect = GUILayoutUtility.GetRect(
                    260f,
                    10000f,
                    260f,
                    10000f,
                    GUILayout.ExpandWidth(true),
                    GUILayout.ExpandHeight(true));
                DrawViewport(viewportRect);
            }
        }

        private void DrawTopToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();
                var nextModel = (VoxelModelAsset)EditorGUILayout.ObjectField(
                    targetModel,
                    typeof(VoxelModelAsset),
                    false,
                    GUILayout.Width(200f));
                if (EditorGUI.EndChangeCheck())
                {
                    TargetModel = nextModel;
                }

                if (GUILayout.Button("New...", EditorStyles.toolbarButton, GUILayout.Width(54f)))
                {
                    CreateNewModelAsset();
                }

                GUILayout.Space(6f);
                activeTool = (VoxelSculptTool)GUILayout.Toolbar(
                    (int)activeTool,
                    ToolLabels,
                    EditorStyles.toolbarButton,
                    GUILayout.Width(250f));

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("Frame", EditorStyles.toolbarButton, GUILayout.Width(52f)))
                {
                    FrameModel();
                }

                using (new EditorGUI.DisabledScope(targetModel == null))
                {
                    if (GUILayout.Button("Bake Mesh", EditorStyles.toolbarButton, GUILayout.Width(76f)))
                    {
                        BakeTargetModel();
                    }
                }
            }
        }

        private void DrawSidebar()
        {
            using (var scroll = new EditorGUILayout.ScrollViewScope(_sidebarScroll, GUILayout.Width(250f)))
            {
                _sidebarScroll = scroll.scrollPosition;

                if (targetModel == null)
                {
                    EditorGUILayout.HelpBox("Assign or create a VoxelModelAsset to start sculpting.", MessageType.Info);
                    return;
                }

                ClampStateToModel();
                DrawGridSettingsSection();
                EditorGUILayout.Space(6f);
                DrawSymmetryAndLayersSection();
                EditorGUILayout.Space(6f);
                DrawPaletteSection();
                EditorGUILayout.Space(6f);
                DrawImportExportSection();
            }
        }

        private void DrawGridSettingsSection()
        {
            EditorGUILayout.LabelField("Grid Dimensions", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("8x8x8"))
                {
                    ResizeModelWithUndo(8, 8, 8);
                }
                if (GUILayout.Button("16x8x8"))
                {
                    ResizeModelWithUndo(16, 8, 8);
                }
                if (GUILayout.Button("8x16x8"))
                {
                    ResizeModelWithUndo(8, 16, 8);
                }
                if (GUILayout.Button("16^3"))
                {
                    ResizeModelWithUndo(16, 16, 16);
                }
            }

            Vector3Int currentSize = targetModel.Size;
            Vector3Int editedSize = EditorGUILayout.Vector3IntField("Size (X, Y, Z)", currentSize);
            editedSize.x = Mathf.Clamp(editedSize.x, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            editedSize.y = Mathf.Clamp(editedSize.y, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            editedSize.z = Mathf.Clamp(editedSize.z, VoxelModelAsset.MinDimension, VoxelModelAsset.MaxDimension);
            if (editedSize != currentSize)
            {
                ResizeModelWithUndo(editedSize.x, editedSize.y, editedSize.z);
            }

            int currentPpu = targetModel.PixelsPerUnit;
            int nextPpu = EditorGUILayout.IntSlider("Pixels / Unit", currentPpu, VoxelModelAsset.MinPixelsPerUnit, VoxelModelAsset.MaxPixelsPerUnit);
            if (nextPpu != currentPpu)
            {
                RecordModelUndo("Change Voxel Pixels Per Unit");
                targetModel.PixelsPerUnit = nextPpu;
                CommitModelEdit();
            }

            Vector3 currentPivot = targetModel.Pivot;
            Vector3 nextPivot = EditorGUILayout.Vector3Field("Pivot", currentPivot);
            if (nextPivot != currentPivot)
            {
                RecordModelUndo("Change Voxel Pivot");
                targetModel.Pivot = nextPivot;
                CommitModelEdit();
            }

            Vector3 localUnits = targetModel.LocalSize;
            EditorGUILayout.LabelField(
                "Scene Footprint",
                $"{localUnits.x:0.##} x {localUnits.y:0.##} x {localUnits.z:0.##} u ({targetModel.CountSolidVoxels()} solid)");
        }

        private void DrawSymmetryAndLayersSection()
        {
            EditorGUILayout.LabelField("Symmetry & Y-Slice", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                isMirrorXEnabled = GUILayout.Toggle(isMirrorXEnabled, "Mirror X", "Button");
                isMirrorZEnabled = GUILayout.Toggle(isMirrorZEnabled, "Mirror Z", "Button");
            }

            int maxY = Mathf.Max(0, targetModel.SizeY - 1);
            workPlaneY = EditorGUILayout.IntSlider("Floor Plane Y", Mathf.Clamp(workPlaneY, 0, maxY), 0, maxY);

            bool nextFilter = EditorGUILayout.Toggle("Enable Y-Layer Slice", isLayerFilterEnabled);
            if (nextFilter != isLayerFilterEnabled)
            {
                IsLayerFilterEnabled = nextFilter;
            }

            if (isLayerFilterEnabled)
            {
                bool nextSingle = EditorGUILayout.Toggle("Single Y Layer Only", isSingleLayerIsolated);
                if (nextSingle != isSingleLayerIsolated)
                {
                    IsSingleLayerIsolated = nextSingle;
                }
                int nextLayer = EditorGUILayout.IntSlider("Active Layer Y", Mathf.Clamp(isolatedLayerY, 0, maxY), 0, maxY);
                if (nextLayer != isolatedLayerY)
                {
                    IsolatedLayerY = nextLayer;
                    workPlaneY = isolatedLayerY;
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Fill Layer"))
                {
                    int fillY = isLayerFilterEnabled ? isolatedLayerY : workPlaneY;
                    ApplyBoxFill(
                        new Vector3Int(0, fillY, 0),
                        new Vector3Int(targetModel.SizeX - 1, fillY, targetModel.SizeZ - 1),
                        activePaletteIndex);
                }
                if (GUILayout.Button("Clear All"))
                {
                    RecordModelUndo("Clear Voxel Model");
                    targetModel.ClearVoxels();
                    CommitModelEdit();
                }
            }
        }

        private void DrawPaletteSection()
        {
            Color32[] palette = targetModel.Palette;
            int solidCount = Mathf.Max(1, palette.Length - 1);
            activePaletteIndex = (byte)Mathf.Clamp(activePaletteIndex, 1, solidCount);

            EditorGUILayout.LabelField($"Palette ({solidCount} / {VoxelModelAsset.MaxSolidColorCount})", EditorStyles.boldLabel);

            Color currentColor = palette[activePaletteIndex];
            _slotColorLabel.text = $"Slot #{activePaletteIndex}";
            EditorGUI.BeginChangeCheck();
            Color editedColor = EditorGUILayout.ColorField(_slotColorLabel, currentColor, true, false, false);
            if (EditorGUI.EndChangeCheck())
            {
                RecordModelUndo("Edit Voxel Palette Color");
                Color32 updated = editedColor;
                palette[activePaletteIndex] = new Color32(updated.r, updated.g, updated.b, 255);
                targetModel.Palette = palette;
                CommitModelEdit();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(palette.Length >= VoxelModelAsset.MaxPaletteLength))
                {
                    if (GUILayout.Button("+ Add Swatch"))
                    {
                        RecordModelUndo("Add Voxel Palette Swatch");
                        var expanded = new Color32[palette.Length + 1];
                        Array.Copy(palette, expanded, palette.Length);
                        expanded[expanded.Length - 1] = palette[activePaletteIndex];
                        targetModel.Palette = expanded;
                        activePaletteIndex = (byte)(expanded.Length - 1);
                        CommitModelEdit();
                        palette = targetModel.Palette;
                    }
                }
            }

            const int columns = 8;
            int swatchCount = palette.Length - 1;
            for (int start = 1; start <= swatchCount; start += columns)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    int end = Mathf.Min(swatchCount, start + columns - 1);
                    for (int paletteSlot = start; paletteSlot <= end; paletteSlot++)
                    {
                        Rect swatchRect = GUILayoutUtility.GetRect(24f, 22f, GUILayout.Width(24f), GUILayout.Height(22f));
                        if (paletteSlot == activePaletteIndex)
                        {
                            EditorGUI.DrawRect(swatchRect, Color.white);
                            swatchRect.xMin += 2f;
                            swatchRect.yMin += 2f;
                            swatchRect.xMax -= 2f;
                            swatchRect.yMax -= 2f;
                        }
                        Color32 entry = palette[paletteSlot];
                        EditorGUI.DrawRect(swatchRect, new Color32(entry.r, entry.g, entry.b, 255));
                        if (Event.current.type == EventType.MouseDown && swatchRect.Contains(Event.current.mousePosition))
                        {
                            activePaletteIndex = (byte)paletteSlot;
                            Event.current.Use();
                            Repaint();
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }
        }

        private void DrawImportExportSection()
        {
            EditorGUILayout.LabelField("PNG Slice Strip & Baking", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Import Strip..."))
                {
                    string path = EditorUtility.OpenFilePanel("Import Horizontal Y-Slice PNG Strip", "Assets", "png");
                    if (!string.IsNullOrEmpty(path))
                    {
                        RecordModelUndo("Import Voxel PNG Strip");
                        if (!VoxelSliceStripCodec.TryImportFromPngFile(path, targetModel.Size, targetModel, out string error))
                        {
                            EditorUtility.DisplayDialog("Slice Strip Import Failed", error, "OK");
                        }
                        else
                        {
                            CommitModelEdit();
                        }
                    }
                }
                if (GUILayout.Button("Export Strip..."))
                {
                    string defaultName = string.IsNullOrEmpty(targetModel.name) ? "VoxelModel_Slices" : $"{targetModel.name}_Slices";
                    string path = EditorUtility.SaveFilePanel("Export Horizontal Y-Slice PNG Strip", "Assets", defaultName, "png");
                    if (!string.IsNullOrEmpty(path))
                    {
                        VoxelSliceStripCodec.ExportToPngFile(targetModel, path);
                        AssetDatabase.Refresh();
                    }
                }
            }

            if (GUILayout.Button("Bake Readable 3D Mesh Asset"))
            {
                BakeTargetModel();
            }
        }

        private void DrawViewport(Rect rect)
        {
            if (rect.width < 16f || rect.height < 16f)
            {
                return;
            }

            if (targetModel == null)
            {
                EditorGUI.DrawRect(rect, new Color(0.14f, 0.16f, 0.19f, 1f));
                return;
            }

            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                EditorGUI.HelpBox(rect, "3D viewport preview is disabled under headless -nographics mode.", MessageType.Info);
                return;
            }

            EnsurePreviewResources();
            if (_isPreviewDirty)
            {
                RebuildPreviewMeshes();
            }

            HandleViewportInput(rect);

            if (Event.current.type == EventType.Repaint && _previewUtility != null)
            {
                BlockLighting.Apply();
                _previewUtility.BeginPreview(rect, GUIStyle.none);

                Camera previewCamera = _previewUtility.camera;
                ConfigureOrbitCamera(previewCamera);
                previewCamera.clearFlags = CameraClearFlags.SolidColor;
                previewCamera.backgroundColor = new Color(0.14f, 0.16f, 0.20f, 1f);
                previewCamera.nearClipPlane = 0.02f;
                previewCamera.farClipPlane = 64f;

                if (_gridFloorMesh != null && _wireMaterial != null)
                {
                    _previewUtility.DrawMesh(_gridFloorMesh, Matrix4x4.identity, _wireMaterial, 0);
                }
                if (_previewMesh != null && _previewMesh.vertexCount > 0 && _previewMaterial != null)
                {
                    _previewUtility.DrawMesh(_previewMesh, Matrix4x4.identity, _previewMaterial, 0);
                }

                previewCamera.Render();
                Texture rendered = _previewUtility.EndPreview();
                GUI.DrawTexture(rect, rendered, ScaleMode.StretchToFill, false);
            }
        }

        private void HandleViewportInput(Rect rect)
        {
            Event current = Event.current;
            if (!rect.Contains(current.mousePosition) && !_isDraggingBoxFill)
            {
                return;
            }

            if (current.type == EventType.ScrollWheel && rect.Contains(current.mousePosition))
            {
                _orbitDistance = Mathf.Clamp(_orbitDistance * (1f + current.delta.y * 0.04f), 0.4f, 24f);
                current.Use();
                Repaint();
                return;
            }

            bool isOrbitDrag = current.button == 1 || (current.button == 0 && current.alt);
            bool isPanDrag = current.button == 2;
            if (current.type == EventType.MouseDrag && (isOrbitDrag || isPanDrag))
            {
                if (isOrbitDrag)
                {
                    _orbitYawDegrees = Mathf.Repeat(_orbitYawDegrees + current.delta.x * 0.5f, 360f);
                    _orbitPitchDegrees = Mathf.Clamp(_orbitPitchDegrees + current.delta.y * 0.4f, -85f, 85f);
                }
                else if (_previewUtility != null)
                {
                    ConfigureOrbitCamera(_previewUtility.camera);
                    Transform camTransform = _previewUtility.camera.transform;
                    float panScale = _orbitDistance * 0.002f;
                    _orbitPivot -= (camTransform.right * current.delta.x - camTransform.up * current.delta.y) * panScale;
                }
                current.Use();
                Repaint();
                return;
            }

            if (current.button == 0 && !current.alt)
            {
                if (current.type == EventType.MouseDown && rect.Contains(current.mousePosition))
                {
                    Ray ray = BuildViewportRay(rect, current.mousePosition);
                    ResolveVisibleLayerRange(out int minY, out int maxY, out int floorY);
                    if (TryPickModel(targetModel, ray, out VoxelPickHit hit, minY, maxY, floorY))
                    {
                        if (activeTool == VoxelSculptTool.BoxFill)
                        {
                            Vector3Int startCell = current.shift && hit.DidHitVoxel
                                ? hit.VoxelCell
                                : (hit.DidHitVoxel ? hit.PlacementCell : hit.VoxelCell);
                            if (targetModel.IsInBounds(startCell.x, startCell.y, startCell.z))
                            {
                                _isDraggingBoxFill = true;
                                _boxFillStartCell = startCell;
                                _boxFillCurrentCell = startCell;
                            }
                        }
                        else
                        {
                            ApplyPick(hit);
                        }
                    }
                    current.Use();
                }
                else if (current.type == EventType.MouseDrag && _isDraggingBoxFill)
                {
                    Ray ray = BuildViewportRay(rect, current.mousePosition);
                    ResolveVisibleLayerRange(out int minY, out int maxY, out int floorY);
                    if (TryPickModel(targetModel, ray, out VoxelPickHit hit, minY, maxY, floorY))
                    {
                        Vector3Int candidate = current.shift && hit.DidHitVoxel
                            ? hit.VoxelCell
                            : (hit.DidHitVoxel ? hit.PlacementCell : hit.VoxelCell);
                        if (targetModel.IsInBounds(candidate.x, candidate.y, candidate.z))
                        {
                            _boxFillCurrentCell = candidate;
                        }
                    }
                    current.Use();
                    Repaint();
                }
                else if (current.type == EventType.MouseUp && _isDraggingBoxFill)
                {
                    _isDraggingBoxFill = false;
                    byte fillValue = current.shift ? (byte)0 : activePaletteIndex;
                    ApplyBoxFill(_boxFillStartCell, _boxFillCurrentCell, fillValue);
                    current.Use();
                }
            }
        }

        private Ray BuildViewportRay(Rect viewportRect, Vector2 guiMousePosition)
        {
            Camera previewCamera = _previewUtility.camera;
            ConfigureOrbitCamera(previewCamera);
            float normalizedX = Mathf.Clamp01((guiMousePosition.x - viewportRect.x) / Mathf.Max(1f, viewportRect.width));
            float normalizedY = 1f - Mathf.Clamp01((guiMousePosition.y - viewportRect.y) / Mathf.Max(1f, viewportRect.height));
            return previewCamera.ViewportPointToRay(new Vector3(normalizedX, normalizedY, 0f));
        }

        private void ConfigureOrbitCamera(Camera previewCamera)
        {
            Quaternion rotation = Quaternion.Euler(_orbitPitchDegrees, _orbitYawDegrees, 0f);
            Vector3 position = _orbitPivot + rotation * new Vector3(0f, 0f, -_orbitDistance);
            previewCamera.transform.SetPositionAndRotation(position, rotation);
            previewCamera.fieldOfView = 42f;
        }

        private void FrameModel()
        {
            if (targetModel == null)
            {
                return;
            }
            Vector3 localSize = targetModel.LocalSize;
            Vector3 minCorner = -Vector3.Scale(targetModel.Pivot, localSize);
            _orbitPivot = minCorner + localSize * 0.5f;
            float maxSpan = Mathf.Max(localSize.x, Mathf.Max(localSize.y, localSize.z));
            _orbitDistance = Mathf.Clamp(maxSpan * 2.2f, 0.8f, 20f);
            Repaint();
        }

        private void ResolveVisibleLayerRange(out int minVisibleY, out int maxVisibleY, out int floorY)
        {
            int maxModelLayer = targetModel != null ? Mathf.Max(0, targetModel.SizeY - 1) : 0;
            if (!isLayerFilterEnabled)
            {
                minVisibleY = 0;
                maxVisibleY = maxModelLayer;
                floorY = Mathf.Clamp(workPlaneY, 0, maxModelLayer);
                return;
            }

            int clampedLayer = Mathf.Clamp(isolatedLayerY, 0, maxModelLayer);
            minVisibleY = isSingleLayerIsolated ? clampedLayer : 0;
            maxVisibleY = clampedLayer;
            floorY = clampedLayer;
        }

        private void SetSymmetricVoxel(Vector3Int cell, byte paletteIndex)
        {
            targetModel.SetVoxel(cell, paletteIndex);
            int mirroredX = targetModel.SizeX - 1 - cell.x;
            int mirroredZ = targetModel.SizeZ - 1 - cell.z;

            if (isMirrorXEnabled && mirroredX != cell.x)
            {
                targetModel.SetVoxel(mirroredX, cell.y, cell.z, paletteIndex);
            }
            if (isMirrorZEnabled && mirroredZ != cell.z)
            {
                targetModel.SetVoxel(cell.x, cell.y, mirroredZ, paletteIndex);
            }
            if (isMirrorXEnabled && isMirrorZEnabled && mirroredX != cell.x && mirroredZ != cell.z)
            {
                targetModel.SetVoxel(mirroredX, cell.y, mirroredZ, paletteIndex);
            }
        }

        private void ResizeModelWithUndo(int newSizeX, int newSizeY, int newSizeZ)
        {
            if (targetModel == null)
            {
                return;
            }
            RecordModelUndo("Resize Voxel Model");
            targetModel.Resize(newSizeX, newSizeY, newSizeZ, true);
            ClampStateToModel();
            FrameModel();
            CommitModelEdit();
        }

        private void CreateNewModelAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Create Voxel Model Asset",
                "NewVoxelProp",
                "asset",
                "Choose a location for the new VoxelModelAsset.");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            VoxelModelAsset created = VoxelModelAsset.Create();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = created;
            TargetModel = created;
        }

        private void RecordModelUndo(string actionName)
        {
            if (targetModel != null)
            {
                Undo.RecordObject(targetModel, actionName);
            }
        }

        private void CommitModelEdit()
        {
            if (targetModel != null && EditorUtility.IsPersistent(targetModel))
            {
                EditorUtility.SetDirty(targetModel);
            }
            MarkPreviewDirty();
            Repaint();
        }

        private void ClampStateToModel()
        {
            if (targetModel == null)
            {
                return;
            }
            int maxLayer = Mathf.Max(0, targetModel.SizeY - 1);
            isolatedLayerY = Mathf.Clamp(isolatedLayerY, 0, maxLayer);
            workPlaneY = Mathf.Clamp(workPlaneY, 0, maxLayer);
            int maxPalette = Mathf.Max(1, targetModel.Palette.Length - 1);
            activePaletteIndex = (byte)Mathf.Clamp(activePaletteIndex, 1, maxPalette);
        }

        private void EnsureActivePaletteCapacity()
        {
            EnsurePaletteCapacityFor(activePaletteIndex);
        }

        private void EnsurePaletteCapacityFor(byte requiredIndex)
        {
            if (targetModel == null || requiredIndex == 0)
            {
                return;
            }
            Color32[] current = targetModel.Palette;
            if (requiredIndex < current.Length)
            {
                return;
            }
            var expanded = new Color32[requiredIndex + 1];
            Array.Copy(current, expanded, current.Length);
            for (int index = current.Length; index < expanded.Length; index++)
            {
                expanded[index] = new Color32(255, 255, 255, 255);
            }
            targetModel.Palette = expanded;
        }

        private void MarkPreviewDirty()
        {
            _isPreviewDirty = true;
        }

        private void EnsurePreviewResources()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            if (_previewUtility == null)
            {
                _previewUtility = new PreviewRenderUtility();
            }
            if (_previewWorkspace == null || _previewWorkspace.IsDisposed)
            {
                _previewWorkspace = new VoxelMeshWorkspace(512);
            }
            if (_previewMesh == null)
            {
                _previewMesh = new Mesh
                {
                    name = "VoxelSculptorPreview",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            if (_gridFloorMesh == null)
            {
                _gridFloorMesh = new Mesh
                {
                    name = "VoxelSculptorFloor",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            if (_previewMaterial == null)
            {
                Shader propShader = Shader.Find(VoxelMeshBuilder.ShaderName);
                if (propShader != null)
                {
                    _previewMaterial = new Material(propShader)
                    {
                        name = "VoxelSculptorPreviewMaterial",
                        hideFlags = HideFlags.HideAndDontSave,
                        enableInstancing = true,
                    };
                }
            }
            if (_wireMaterial == null)
            {
                Shader wireShader = Shader.Find("Hidden/Internal-Colored");
                if (wireShader != null)
                {
                    _wireMaterial = new Material(wireShader)
                    {
                        name = "VoxelSculptorGridMaterial",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    _wireMaterial.SetInt("_ZWrite", 0);
                }
            }
        }

        private void RebuildPreviewMeshes()
        {
            _isPreviewDirty = false;
            if (targetModel == null || _previewWorkspace == null || _previewMesh == null)
            {
                return;
            }

            var buildSettings = new VoxelBuildSettings
            {
                IsGreedyMeshingEnabled = true,
                PixelsPerUnit = targetModel.PixelsPerUnit,
                HasPivotOverride = true,
                Pivot = targetModel.Pivot,
                ShouldMarkNoLongerReadable = false,
            };

            ResolveVisibleLayerRange(out int minY, out int maxY, out int floorY);
            if (!isLayerFilterEnabled)
            {
                _previewWorkspace.BuildInto(targetModel, _previewMesh, buildSettings);
            }
            else
            {
                int volume = targetModel.Volume;
                if (_filteredVoxelScratch.Length < volume)
                {
                    _filteredVoxelScratch = new byte[volume];
                }
                Array.Clear(_filteredVoxelScratch, 0, volume);
                int sliceStride = targetModel.SizeX * targetModel.SizeZ;
                byte[] sourceVoxels = targetModel.Voxels;
                for (int y = minY; y <= maxY; y++)
                {
                    Array.Copy(sourceVoxels, y * sliceStride, _filteredVoxelScratch, y * sliceStride, sliceStride);
                }
                _previewWorkspace.BuildInto(
                    _filteredVoxelScratch.AsSpan(0, volume),
                    targetModel.SizeX,
                    targetModel.SizeY,
                    targetModel.SizeZ,
                    targetModel.Palette.AsSpan(),
                    _previewMesh,
                    buildSettings);
            }

            RebuildFloorGridMesh(floorY);
        }

        private void RebuildFloorGridMesh(int floorLayerY)
        {
            if (_gridFloorMesh == null || targetModel == null)
            {
                return;
            }

            int sizeX = targetModel.SizeX;
            int sizeZ = targetModel.SizeZ;
            float invPpu = 1f / targetModel.PixelsPerUnit;
            Vector3 origin = -Vector3.Scale(targetModel.Pivot, targetModel.LocalSize);
            float planeY = origin.y + floorLayerY * invPpu + 0.0005f;

            int lineCount = (sizeX + 1) + (sizeZ + 1);
            var vertices = new Vector3[lineCount * 2];
            var colors = new Color32[lineCount * 2];
            var indices = new int[lineCount * 2];
            var gridColor = new Color32(110, 128, 152, 130);
            var centerColor = new Color32(175, 205, 245, 190);

            int cursor = 0;
            for (int x = 0; x <= sizeX; x++)
            {
                float worldX = origin.x + x * invPpu;
                Color32 lineColor = (x * 2 == sizeX) ? centerColor : gridColor;
                vertices[cursor] = new Vector3(worldX, planeY, origin.z);
                colors[cursor] = lineColor;
                indices[cursor] = cursor;
                cursor++;

                vertices[cursor] = new Vector3(worldX, planeY, origin.z + sizeZ * invPpu);
                colors[cursor] = lineColor;
                indices[cursor] = cursor;
                cursor++;
            }

            for (int z = 0; z <= sizeZ; z++)
            {
                float worldZ = origin.z + z * invPpu;
                Color32 lineColor = (z * 2 == sizeZ) ? centerColor : gridColor;
                vertices[cursor] = new Vector3(origin.x, planeY, worldZ);
                colors[cursor] = lineColor;
                indices[cursor] = cursor;
                cursor++;

                vertices[cursor] = new Vector3(origin.x + sizeX * invPpu, planeY, worldZ);
                colors[cursor] = lineColor;
                indices[cursor] = cursor;
                cursor++;
            }

            _gridFloorMesh.Clear();
            _gridFloorMesh.vertices = vertices;
            _gridFloorMesh.colors32 = colors;
            _gridFloorMesh.SetIndices(indices, MeshTopology.Lines, 0);
        }

        private void ReleaseResources()
        {
            if (_previewUtility != null)
            {
                _previewUtility.Cleanup();
                _previewUtility = null;
            }
            if (_previewWorkspace != null)
            {
                _previewWorkspace.Dispose();
                _previewWorkspace = null;
            }
            if (_previewMesh != null)
            {
                DestroyImmediate(_previewMesh);
                _previewMesh = null;
            }
            if (_gridFloorMesh != null)
            {
                DestroyImmediate(_gridFloorMesh);
                _gridFloorMesh = null;
            }
            if (_previewMaterial != null)
            {
                DestroyImmediate(_previewMaterial);
                _previewMaterial = null;
            }
            if (_wireMaterial != null)
            {
                DestroyImmediate(_wireMaterial);
                _wireMaterial = null;
            }
        }

        private static bool TryIntersectAabb(
            Vector3 origin,
            Vector3 direction,
            Vector3 boxMin,
            Vector3 boxMax,
            out float tNear,
            out float tFar,
            out Vector3Int hitNormal)
        {
            tNear = float.NegativeInfinity;
            tFar = float.PositiveInfinity;
            hitNormal = Vector3Int.zero;

            for (int axis = 0; axis < 3; axis++)
            {
                float originAxis = origin[axis];
                float directionAxis = direction[axis];
                float minAxis = boxMin[axis];
                float maxAxis = boxMax[axis];

                if (Mathf.Abs(directionAxis) <= 1e-7f)
                {
                    if (originAxis < minAxis || originAxis > maxAxis)
                    {
                        return false;
                    }
                    continue;
                }

                float invDirection = 1f / directionAxis;
                float t1 = (minAxis - originAxis) * invDirection;
                float t2 = (maxAxis - originAxis) * invDirection;
                int normalSign = -Math.Sign(directionAxis);

                if (t1 > t2)
                {
                    float swap = t1;
                    t1 = t2;
                    t2 = swap;
                }

                if (t1 > tNear)
                {
                    tNear = t1;
                    hitNormal = axis == 0
                        ? new Vector3Int(normalSign, 0, 0)
                        : (axis == 1 ? new Vector3Int(0, normalSign, 0) : new Vector3Int(0, 0, normalSign));
                }
                if (t2 < tFar)
                {
                    tFar = t2;
                }
                if (tNear > tFar || tFar < 0f)
                {
                    return false;
                }
            }
            return true;
        }

        private static float NextBoundary(float origin, float direction, int cellCoordinate)
        {
            if (direction > 1e-6f)
            {
                return (cellCoordinate + 1f - origin) / direction;
            }
            if (direction < -1e-6f)
            {
                return (origin - cellCoordinate) / -direction;
            }
            return float.PositiveInfinity;
        }
    }
}
