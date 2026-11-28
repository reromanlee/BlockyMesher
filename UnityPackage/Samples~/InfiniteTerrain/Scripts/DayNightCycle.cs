using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Press T to cycle daylight. Vertices store skylight exposure directly, so changing the global
    /// skylight color updates every section without rebuilding meshes. Press F1 to toggle metrics.
    /// </summary>
    public sealed class DayNightCycle : MonoBehaviour
    {
        [SerializeField] private Camera sceneCamera;
        [SerializeField] private LandscapeMetricsOverlay stats;
        [SerializeField, Min(1f)] private float secondsPerDay = 40f;

        private static readonly Color DayLight = new Color(1f, 0.97f, 0.9f);
        private static readonly Color DuskLight = new Color(1f, 0.55f, 0.35f);
        private static readonly Color NightLight = new Color(0.14f, 0.16f, 0.3f);
        private static readonly Color DaySky = new Color(0.55f, 0.72f, 0.95f);
        private static readonly Color DuskSky = new Color(0.85f, 0.5f, 0.4f);
        private static readonly Color NightSky = new Color(0.03f, 0.04f, 0.1f);

        private bool _isRunning;
        private float _cycleTime;

        private void Start()
        {
            Apply();
        }

        private void Update()
        {
            bool isToggleCyclePressed = false;
            bool isToggleStatsPressed = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            isToggleCyclePressed = Input.GetKeyDown(KeyCode.T);
            isToggleStatsPressed = Input.GetKeyDown(KeyCode.F1);
#endif

            if (isToggleCyclePressed)
            {
                _isRunning = !_isRunning;
            }
            if (isToggleStatsPressed && stats != null)
            {
                stats.IsVisible = !stats.IsVisible;
            }
            if (!_isRunning)
            {
                return;
            }

            _cycleTime = (_cycleTime + Time.deltaTime / Mathf.Max(1f, secondsPerDay)) % 1f;
            Apply();
        }

        /// <summary>Cycle time 0 is noon, 0.5 is midnight; dusk and dawn sit in between.</summary>
        private void Apply()
        {
            float sunHeight = Mathf.Cos(_cycleTime * 2f * Mathf.PI);
            BlockLighting.SkyColor = BlendColor(DayLight, DuskLight, NightLight, sunHeight);
            Color skyColor = BlendColor(DaySky, DuskSky, NightSky, sunHeight);
            RenderSettings.fogColor = skyColor;
            if (sceneCamera != null)
            {
                sceneCamera.backgroundColor = skyColor;
            }
        }

        private static Color BlendColor(Color dayColor, Color duskColor, Color nightColor, float sunHeight)
        {
            if (sunHeight >= 0f)
            {
                return Color.Lerp(duskColor, dayColor, sunHeight);
            }
            return Color.Lerp(duskColor, nightColor, -sunHeight);
        }
    }
}
