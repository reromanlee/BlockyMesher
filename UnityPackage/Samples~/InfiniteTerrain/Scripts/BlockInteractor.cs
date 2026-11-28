using System;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;
using UnityEngine.Serialization;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Breaks and places blocks where the camera looks. Hold the left mouse button to break,
    /// right-click to place, press 1 to 9 or scroll the mouse wheel to pick the block.
    /// F5 saves edits and F9 loads them back via PlayerPrefs.
    /// </summary>
    public sealed class BlockInteractor : MonoBehaviour
    {
        private const string SaveKey = "BlockyMesher.Samples.InfiniteTerrain.Edits";

        [SerializeField] private Landscape landscape;
        [SerializeField] private LandscapeStreamer streamer;

        [FormerlySerializedAs("placeable")]
        [SerializeField] private BlockDefinition[] placeableBlocks = Array.Empty<BlockDefinition>();

        [FormerlySerializedAs("reach")]
        [SerializeField, Min(0.5f)] private float reachMeters = 8f;

        [FormerlySerializedAs("secondsToBreak")]
        [SerializeField, Min(0.05f)] private float breakDurationSeconds = 0.5f;

        private int _selectedIndex;
        private Vector3Int _breakingBlockPosition = new Vector3Int(int.MinValue, 0, 0);
        private float _breakProgress;
        private string _statusMessage = "";
        private float _statusMessageEndSeconds;

        private void OnDisable()
        {
            StopBreaking();
        }

        private void Update()
        {
            if (landscape == null || placeableBlocks == null || placeableBlocks.Length == 0)
            {
                return;
            }
            if (_selectedIndex < 0 || _selectedIndex >= placeableBlocks.Length)
            {
                _selectedIndex = 0;
            }

            int requestedSelection = -1;
            float scrollDelta = 0f;
            bool isSavePressed = false;
            bool isLoadPressed = false;
            bool isBreakHeld = false;
            bool isPlacePressed = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            int shortcutCount = Mathf.Min(placeableBlocks.Length, 9);
            for (int index = 0; index < shortcutCount; index++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + index))
                {
                    requestedSelection = index;
                }
            }
            scrollDelta = Input.mouseScrollDelta.y;
            isSavePressed = Input.GetKeyDown(KeyCode.F5);
            isLoadPressed = Input.GetKeyDown(KeyCode.F9);
            isBreakHeld = Input.GetMouseButton(0);
            isPlacePressed = Input.GetMouseButtonDown(1);
#endif

            if (requestedSelection >= 0)
            {
                _selectedIndex = requestedSelection;
            }
            if (scrollDelta != 0f)
            {
                int direction = scrollDelta > 0f ? -1 : 1;
                _selectedIndex = (_selectedIndex + direction + placeableBlocks.Length) % placeableBlocks.Length;
            }

            if (isSavePressed && streamer != null)
            {
                PlayerPrefs.SetString(SaveKey, Convert.ToBase64String(streamer.SaveEdits()));
                PlayerPrefs.Save();
                ShowMessage($"Saved {streamer.EditedSectionCount} edited sections");
            }
            if (isLoadPressed && streamer != null && PlayerPrefs.HasKey(SaveKey))
            {
                streamer.LoadEdits(Convert.FromBase64String(PlayerPrefs.GetString(SaveKey)));
                ShowMessage("Loaded your edits");
            }

            // Only edit blocks while the mouse looks around; the first click captures the cursor.
            if (Cursor.lockState != CursorLockMode.Locked || !landscape.Raycast(new Ray(transform.position, transform.forward), reachMeters, out BlockHit hit))
            {
                StopBreaking();
                return;
            }

            if (isBreakHeld)
            {
                if (hit.BlockPosition != _breakingBlockPosition)
                {
                    _breakingBlockPosition = hit.BlockPosition;
                    _breakProgress = 0f;
                }
                _breakProgress += Time.deltaTime / Mathf.Max(0.05f, breakDurationSeconds);
                if (_breakProgress >= 1f)
                {
                    landscape.SetBlock(hit.BlockPosition, 0);
                    StopBreaking();
                }
                else
                {
                    landscape.ShowCrack(hit.BlockPosition, _breakProgress);
                }
            }
            else
            {
                StopBreaking();
            }

            if (isPlacePressed)
            {
                landscape.SetBlock(hit.AdjacentPosition, placeableBlocks[_selectedIndex]);
            }
        }

        private void StopBreaking()
        {
            _breakProgress = 0f;
            _breakingBlockPosition = new Vector3Int(int.MinValue, 0, 0);
            if (landscape != null)
            {
                landscape.HideCrack();
            }
        }

        private void ShowMessage(string text)
        {
            _statusMessage = text;
            _statusMessageEndSeconds = Time.time + 3f;
        }

        private void OnGUI()
        {
            if (placeableBlocks == null || placeableBlocks.Length == 0)
            {
                return;
            }
            if (_selectedIndex < 0 || _selectedIndex >= placeableBlocks.Length)
            {
                _selectedIndex = 0;
            }
            float width = Screen.width;
            GUI.Label(new Rect(width * 0.5f - 6f, Screen.height * 0.5f - 11f, 20f, 22f), "+");
            BlockDefinition selectedBlock = placeableBlocks[_selectedIndex];
            string blockName = selectedBlock != null ? selectedBlock.name : "None";
            string helpText = $"Placing: {blockName}  (1-9 or wheel)    Left: break    Right: place    F5/F9: save/load    T: day/night    F1: stats";
            GUI.Box(new Rect(10f, Screen.height - 34f, width - 20f, 24f), helpText);
            if (Time.time < _statusMessageEndSeconds)
            {
                GUI.Box(new Rect(width * 0.5f - 150f, Screen.height - 64f, 300f, 24f), _statusMessage);
            }
        }
    }
}
