using System.Collections.Generic;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Interactive showcase for 16x16, 32x32, and sprite-atlas 3D extruded items rendered via BlockyItem.
    /// Demonstrates greedy face reduction, shared GPU-instanced atlas materials, and live day/night tinting.
    /// </summary>
    public sealed class ItemShowcaseController : MonoBehaviour
    {
        private static readonly Color DaySkyColor = Color.white;
        private static readonly Color NightSkyColor = new Color(0.22f, 0.28f, 0.45f, 1f);
        private static readonly Color DayBackdropColor = new Color(0.55f, 0.72f, 0.95f, 1f);
        private static readonly Color NightBackdropColor = new Color(0.08f, 0.11f, 0.18f, 1f);

        [Header("Item Textures")]
        [SerializeField] private Texture2D diamondSwordTexture;
        [SerializeField] private Texture2D ironPickaxeTexture;
        [SerializeField] private Texture2D torchTexture;
        [SerializeField] private Texture2D rubySword32Texture;
        [SerializeField] private Texture2D itemAtlasTexture;

        [Header("Showcase")]
        [SerializeField] private Camera showcaseCamera;
        [SerializeField] private float spinDegreesPerSecond = 32f;
        [SerializeField] private float bobAmplitudeMeters = 0.08f;
        [SerializeField] private float bobSpeedRadiansPerSecond = 2.1f;
        [SerializeField] private float orbitDistanceMeters = 5.4f;
        [SerializeField] private float orbitSensitivity = 0.25f;

        private readonly List<BlockyItem> _spawnedItems = new List<BlockyItem>();
        private readonly List<Vector3> _basePositions = new List<Vector3>();
        private readonly List<Sprite> _runtimeSprites = new List<Sprite>();

        private bool _isSpinning = true;
        private bool _isNightMode;
        private float _directionalShading = 0.5f;
        private float _yawDegrees;
        private float _pitchDegrees = 14f;
        private float _elapsedSeconds;
        private string _hudSummary = string.Empty;
        private GUIStyle _hudStyle;

        private void OnEnable()
        {
            BuildShowcaseItems();
            ApplyLightingState();
            UpdateCameraPose();
        }

        private void OnDisable()
        {
            ClearShowcaseItems();
            BlockLighting.SkyColor = DaySkyColor;
        }

        private void Update()
        {
            IItemShowcaseInputBackend input = ItemShowcaseInput.Current;

            if (input.IsToggleSpinPressed)
            {
                _isSpinning = !_isSpinning;
                RefreshHudSummary();
            }
            if (input.IsToggleLightingPressed)
            {
                _isNightMode = !_isNightMode;
                ApplyLightingState();
            }
            if (input.IsDecreaseShadingPressed)
            {
                SetDirectionalShading(_directionalShading - 0.1f);
            }
            if (input.IsIncreaseShadingPressed)
            {
                SetDirectionalShading(_directionalShading + 0.1f);
            }

            Vector2 orbitDelta = input.ReadOrbitDelta(orbitSensitivity);
            if (orbitDelta.sqrMagnitude > 0f)
            {
                _yawDegrees += orbitDelta.x;
                _pitchDegrees = Mathf.Clamp(_pitchDegrees - orbitDelta.y, -35f, 65f);
            }

            float scrollDelta = input.ScrollDelta;
            if (Mathf.Abs(scrollDelta) > 0.001f)
            {
                orbitDistanceMeters = Mathf.Clamp(orbitDistanceMeters - scrollDelta * 0.45f, 2.2f, 9.5f);
            }

            if (_isSpinning)
            {
                _elapsedSeconds += Time.deltaTime;
                for (int index = 0; index < _spawnedItems.Count; index++)
                {
                    BlockyItem item = _spawnedItems[index];
                    if (item == null)
                    {
                        continue;
                    }
                    Vector3 basePosition = _basePositions[index];
                    float phase = _elapsedSeconds * bobSpeedRadiansPerSecond + index * 0.65f;
                    item.transform.localPosition = new Vector3(
                        basePosition.x,
                        basePosition.y + Mathf.Sin(phase) * bobAmplitudeMeters,
                        basePosition.z);
                    item.transform.localRotation = Quaternion.Euler(0f, _elapsedSeconds * spinDegreesPerSecond + index * 22f, 0f);
                }
            }

            UpdateCameraPose();
        }

        private void OnGUI()
        {
            if (_hudStyle == null)
            {
                _hudStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 13,
                    padding = new RectOffset(10, 10, 8, 8),
                };
            }
            GUI.Box(new Rect(14f, 14f, 420f, 92f), _hudSummary, _hudStyle);
        }

        private void BuildShowcaseItems()
        {
            ClearShowcaseItems();

            SpawnTextureItem("DiamondSword16", diamondSwordTexture, new Vector3(-2.1f, 0.35f, 0.4f), Color.black);
            SpawnTextureItem("IronPickaxe16", ironPickaxeTexture, new Vector3(-0.7f, 0.35f, 0.4f), Color.black);
            SpawnTextureItem("Torch16", torchTexture, new Vector3(0.7f, 0.35f, 0.4f), new Color(1.0f, 0.72f, 0.32f, 1f));
            SpawnTextureItem("RubySword32", rubySword32Texture, new Vector3(2.1f, 0.35f, 0.4f), Color.black);

            if (itemAtlasTexture != null && itemAtlasTexture.isReadable && itemAtlasTexture.width >= 32 && itemAtlasTexture.height >= 32)
            {
                SpawnAtlasSpriteItem("EmeraldAtlas", itemAtlasTexture, new Rect(0f, 16f, 16f, 16f), new Vector3(-1.8f, 1.45f, -0.9f), new Color(0.08f, 0.28f, 0.14f, 1f));
                SpawnAtlasSpriteItem("GoldIngotAtlas", itemAtlasTexture, new Rect(16f, 16f, 16f, 16f), new Vector3(-0.6f, 1.45f, -0.9f), Color.black);
                SpawnAtlasSpriteItem("AppleAtlas", itemAtlasTexture, new Rect(0f, 0f, 16f, 16f), new Vector3(0.6f, 1.45f, -0.9f), Color.black);
                SpawnAtlasSpriteItem("CrystalKeyAtlas", itemAtlasTexture, new Rect(16f, 0f, 16f, 16f), new Vector3(1.8f, 1.45f, -0.9f), new Color(0.24f, 0.22f, 0.65f, 1f));
            }

            RefreshHudSummary();
        }

        private void SpawnTextureItem(string itemName, Texture2D sourceTexture, Vector3 localPosition, Color emissiveBlockLight)
        {
            if (sourceTexture == null)
            {
                return;
            }
            var holder = new GameObject(itemName);
            holder.transform.SetParent(transform, false);
            holder.transform.localPosition = localPosition;

            BlockyItem item = holder.AddComponent<BlockyItem>();
            item.Texture = sourceTexture;
            item.BlockLightColor = emissiveBlockLight;
            item.DirectionalShading = _directionalShading;

            _spawnedItems.Add(item);
            _basePositions.Add(localPosition);
        }

        private void SpawnAtlasSpriteItem(string itemName, Texture2D atlas, Rect pixelRect, Vector3 localPosition, Color emissiveBlockLight)
        {
            Sprite sprite = Sprite.Create(atlas, pixelRect, new Vector2(0.5f, 0.5f), 16f);
            sprite.name = itemName;
            _runtimeSprites.Add(sprite);

            var holder = new GameObject(itemName);
            holder.transform.SetParent(transform, false);
            holder.transform.localPosition = localPosition;

            BlockyItem item = holder.AddComponent<BlockyItem>();
            item.Sprite = sprite;
            item.BlockLightColor = emissiveBlockLight;
            item.DirectionalShading = _directionalShading;

            _spawnedItems.Add(item);
            _basePositions.Add(localPosition);
        }

        private void ClearShowcaseItems()
        {
            for (int index = 0; index < _spawnedItems.Count; index++)
            {
                BlockyItem item = _spawnedItems[index];
                if (item != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(item.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(item.gameObject);
                    }
                }
            }
            _spawnedItems.Clear();
            _basePositions.Clear();

            for (int index = 0; index < _runtimeSprites.Count; index++)
            {
                Sprite sprite = _runtimeSprites[index];
                if (sprite != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(sprite);
                    }
                    else
                    {
                        DestroyImmediate(sprite);
                    }
                }
            }
            _runtimeSprites.Clear();
        }

        private void SetDirectionalShading(float value)
        {
            _directionalShading = Mathf.Clamp01(Mathf.Round(value * 10f) * 0.1f);
            for (int index = 0; index < _spawnedItems.Count; index++)
            {
                BlockyItem item = _spawnedItems[index];
                if (item != null)
                {
                    item.DirectionalShading = _directionalShading;
                }
            }
            RefreshHudSummary();
        }

        private void ApplyLightingState()
        {
            BlockLighting.SkyColor = _isNightMode ? NightSkyColor : DaySkyColor;
            if (showcaseCamera != null)
            {
                showcaseCamera.backgroundColor = _isNightMode ? NightBackdropColor : DayBackdropColor;
            }
            RefreshHudSummary();
        }

        private void UpdateCameraPose()
        {
            if (showcaseCamera == null)
            {
                return;
            }
            Vector3 target = transform.position + new Vector3(0f, 0.85f, -0.2f);
            Quaternion rotation = Quaternion.Euler(_pitchDegrees, _yawDegrees, 0f);
            showcaseCamera.transform.position = target - rotation * (Vector3.forward * orbitDistanceMeters);
            showcaseCamera.transform.LookAt(target, Vector3.up);
        }

        private void RefreshHudSummary()
        {
            int totalVertices = 0;
            int totalTriangles = 0;
            for (int index = 0; index < _spawnedItems.Count; index++)
            {
                Mesh mesh = _spawnedItems[index] != null ? _spawnedItems[index].ActiveMesh : null;
                if (mesh != null)
                {
                    totalVertices += mesh.vertexCount;
                    totalTriangles += (int)(mesh.GetIndexCount(0) / 3u);
                }
            }

            string lightingLabel = _isNightMode ? "Night (Cave Torch Glow)" : "Daylight";
            string spinLabel = _isSpinning ? "Spinning" : "Paused";
            _hudSummary =
                $"BlockyMesher 3D Item Showcase | Items: {_spawnedItems.Count} | Verts: {totalVertices} | Tris: {totalTriangles}\n" +
                $"Lighting: {lightingLabel} | Shading: {_directionalShading:F1} | Turntable: {spinLabel}\n" +
                "Drag: Orbit | Scroll: Zoom | Space: Pause | L: Day/Night | Q/E: Shading";
        }
    }
}
