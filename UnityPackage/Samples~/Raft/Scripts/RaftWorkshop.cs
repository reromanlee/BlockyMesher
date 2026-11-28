using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Storage;
using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Edits the raft and launches copies of it. Left-click removes a block, right-click adds one
    /// against the face under the mouse. Press S to export the raft into a BlockPattern and Space
    /// to launch a new raft built from that pattern.
    /// </summary>
    public sealed class RaftWorkshop : MonoBehaviour
    {
        [SerializeField] private Landscape raft;
        [SerializeField] private Water water;
        [SerializeField] private BlockDefinition placedBlock;
        [SerializeField] private Camera sceneCamera;

        private BlockPattern _design;
        private int _launchedCount;
        private string _statusMessage = "";
        private float _statusMessageEndSeconds;

        private void Start()
        {
            if (raft != null)
            {
                _design = raft.Pattern;
            }
        }

        private void Update()
        {
            if (raft == null || sceneCamera == null)
            {
                return;
            }

            Vector3 mousePosition = Vector3.zero;
            bool isOrbiting = false;
            bool isRemovePressed = false;
            bool isAddPressed = false;
            bool isSavePressed = false;
            bool isLaunchPressed = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            mousePosition = Input.mousePosition;
            isOrbiting = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            isRemovePressed = Input.GetMouseButtonDown(0);
            isAddPressed = Input.GetMouseButtonDown(1);
            isSavePressed = Input.GetKeyDown(KeyCode.S);
            isLaunchPressed = Input.GetKeyDown(KeyCode.Space);
#endif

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
