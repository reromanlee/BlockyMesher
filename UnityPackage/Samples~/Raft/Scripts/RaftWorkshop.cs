using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Storage;
using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Edits the raft, showcases a glowing RenderPass.None occupancy block paired with a 3D BlockyProp deck
    /// lantern, and launches copies of it. Left-click removes a block, right-click adds one against the face
    /// under the mouse. Press S to export the raft into a BlockPattern and Space to launch a new raft.
    /// </summary>
    public sealed class RaftWorkshop : MonoBehaviour
    {
        private static readonly Vector3Int DeckLanternCell = new Vector3Int(2, 1, 4);

        [SerializeField] private Landscape raft;
        [SerializeField] private Water water;
        [SerializeField] private BlockDefinition placedBlock;
        [SerializeField] private Camera sceneCamera;

        private BlockPattern _design;
        private VoxelModelAsset _deckLanternModel;
        private BlockyProp _deckLanternProp;
        private ushort _lanternSlotBlockId;
        private int _launchedCount;
        private string _statusMessage = "";
        private float _statusMessageEndSeconds;

        private void Start()
        {
            if (raft != null)
            {
                _design = raft.Pattern;
                AttachDeckLanternShowcase();
            }
        }

        private void OnDestroy()
        {
            if (raft != null)
            {
                raft.BlockChanged -= HandleRaftBlockChanged;
            }
            if (_deckLanternModel != null)
            {
                Destroy(_deckLanternModel);
                _deckLanternModel = null;
            }
        }

        private void Update()
        {
            if (raft == null || sceneCamera == null)
            {
                return;
            }

            IRaftInputBackend input = RaftInput.Current;
            Vector3 mousePosition = input.PointerPosition;
            bool isOrbiting = input.IsAltHeld;
            bool isRemovePressed = input.IsRemovePressed;
            bool isAddPressed = input.IsAddPressed;
            bool isSavePressed = input.IsSavePressed;
            bool isLaunchPressed = input.IsLaunchPressed;

            if (!isOrbiting && (isRemovePressed || isAddPressed))
            {
                Ray ray = sceneCamera.ScreenPointToRay(mousePosition);
                if (isRemovePressed && raft.Raycast(ray, 100f, out BlockHit removeHit))
                {
                    raft.SetBlock(removeHit.BlockPosition, 0);
                }
                if (isAddPressed && raft.Raycast(ray, 100f, out BlockHit addHit))
                {
                    raft.SetBlock(addHit.AdjacentPosition, placedBlock);
                }
            }

            if (isSavePressed && raft.TryGetBlockBounds(out BoundsInt bounds))
            {
                _design = raft.Export(bounds);
                ShowMessage($"Saved the raft: {bounds.size.x} x {bounds.size.y} x {bounds.size.z} blocks, {_design.CompressedBytes} bytes");
            }
            if (isLaunchPressed)
            {
                Launch();
            }
        }

        /// <summary>
        /// Spawns a new landscape from the saved pattern. Built fresh rather than cloned so section
        /// child GameObjects are owned independently by the new landscape.
        /// </summary>
        private void Launch()
        {
            GameObject copy = new GameObject($"Raft {++_launchedCount}");
            copy.SetActive(false);
            float angleRadians = _launchedCount * 137.5f * Mathf.Deg2Rad;
            copy.transform.SetPositionAndRotation(
                raft.transform.position + new Vector3(Mathf.Cos(angleRadians), 0f, Mathf.Sin(angleRadians)) * (16f + _launchedCount * 3f) + Vector3.up * 5f,
                Quaternion.Euler(0f, _launchedCount * 40f, 0f));

            Landscape landscape = copy.AddComponent<Landscape>();
            landscape.Registry = raft.Registry;
            landscape.SectionsPerColumn = raft.SectionsPerColumn;
            landscape.ColliderMode = ColliderMode.Boxes;
            landscape.Pattern = _design;
            copy.AddComponent<Rigidbody>();
            copy.AddComponent<Buoyancy>().Water = water;
            copy.SetActive(true);
            ShowMessage($"Launched raft {_launchedCount}");
        }

        private void AttachDeckLanternShowcase()
        {
            if (raft.Registry == null || raft.Registry.blocks == null)
            {
                return;
            }

            BlockDefinition lanternSlot = null;
            for (int index = 0; index < raft.Registry.blocks.Length; index++)
            {
                BlockDefinition candidate = raft.Registry.blocks[index];
                if (candidate != null && candidate.renderPass == RenderPass.None)
                {
                    lanternSlot = candidate;
                    break;
                }
            }

            if (lanternSlot == null)
            {
                return;
            }

            _lanternSlotBlockId = (ushort)lanternSlot.id;
            if (raft.GetBlock(DeckLanternCell) == 0)
            {
                raft.SetBlock(DeckLanternCell, lanternSlot);
            }

            _deckLanternModel = CreateDeckLanternModel();
            var lanternObject = new GameObject("DeckLanternProp");
            lanternObject.transform.SetParent(raft.transform, false);
            lanternObject.transform.localPosition = new Vector3(
                DeckLanternCell.x + 0.5f,
                DeckLanternCell.y,
                DeckLanternCell.z + 0.5f);

            _deckLanternProp = lanternObject.AddComponent<BlockyProp>();
            _deckLanternProp.Model = _deckLanternModel;
            _deckLanternProp.CutawayLandscape = raft;
            _deckLanternProp.SetLighting(1f, lanternSlot.lightColor);
            raft.BlockChanged += HandleRaftBlockChanged;
        }

        private void HandleRaftBlockChanged(Vector3Int blockPosition, ushort blockId)
        {
            if (_deckLanternProp != null && blockPosition == DeckLanternCell)
            {
                _deckLanternProp.gameObject.SetActive(blockId == _lanternSlotBlockId);
            }
        }

        private static VoxelModelAsset CreateDeckLanternModel()
        {
            VoxelModelAsset model = VoxelModelAsset.Create(8, 8, 8, VoxelModelAsset.DefaultPixelsPerUnit, new Vector3(0.5f, 0f, 0.5f));
            model.name = "RaftDeckLantern";
            model.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(62, 68, 78, 255),
                new Color32(106, 76, 48, 255),
                new Color32(255, 198, 96, 255),
            };

            for (int y = 0; y < 8; y++)
            {
                for (int z = 1; z < 7; z++)
                {
                    for (int x = 1; x < 7; x++)
                    {
                        bool isPedestal = y == 0;
                        bool isCap = y == 6;
                        bool isHandle = y == 7 && x >= 3 && x <= 4 && z >= 3 && z <= 4;
                        bool isCornerPost = y >= 1 && y <= 5 && (x == 1 || x == 6) && (z == 1 || z == 6);
                        bool isFlameCore = y >= 2 && y <= 4 && x >= 3 && x <= 4 && z >= 3 && z <= 4;
                        if (isPedestal)
                        {
                            model.SetVoxel(x, y, z, 2);
                        }
                        else if (isCap || isHandle || isCornerPost)
                        {
                            model.SetVoxel(x, y, z, 1);
                        }
                        else if (isFlameCore)
                        {
                            model.SetVoxel(x, y, z, 3);
                        }
                    }
                }
            }
            return model;
        }

        private void ShowMessage(string text)
        {
            _statusMessage = text;
            _statusMessageEndSeconds = Time.time + 3f;
        }

        private void OnGUI()
        {
            GUI.Box(
                new Rect(10f, Screen.height - 34f, Screen.width - 20f, 24f),
                "Left: remove block    Right: add block    Alt + drag or middle mouse: orbit    S: save design    Space: launch a copy");
            if (Time.time < _statusMessageEndSeconds)
            {
                GUI.Box(new Rect(Screen.width * 0.5f - 200f, Screen.height - 64f, 400f, 24f), _statusMessage);
            }
        }
    }
}
