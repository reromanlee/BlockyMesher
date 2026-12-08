using reromanlee.BlockyMesher.Common.Lifecycle;
using UnityEngine;

namespace reromanlee.BlockyMesher.Rendering
{
    /// <summary>Global skylight and darkness floor colors shared by landscapes, 3D items, and sky clouds.</summary>
    public static class BlockLighting
    {
        private static readonly int SkyColorPropertyId = Shader.PropertyToID("_BlockySkyColor");
        private static readonly int DarkestLightColorPropertyId = Shader.PropertyToID("_BlockyDarkestLightColor");
        private static Color _skyColor = Color.white;
        private static Color _darkestLightColor = Color.clear;

        /// <summary>
        /// Full skylight color applied in shaders without rebuilding meshes.
        /// </summary>
        public static Color SkyColor
        {
            get => _skyColor;
            set
            {
                _skyColor = value;
                Apply();
            }
        }

        /// <summary>
        /// Optional global darkest ambient floor color for unlit caves (alpha > 0 overrides per-registry darkestLightColor;
        /// Color.clear defers back to each BlockRegistry's Inspector darkestLightColor).
        /// </summary>
        public static Color DarkestLightColor
        {
            get => _darkestLightColor;
            set
            {
                _darkestLightColor = value;
                Apply();
            }
        }

        /// <summary>Clears the global darkest-light override so each BlockRegistry uses its own Inspector color.</summary>
        public static void ResetDarkestLightColor()
        {
            _darkestLightColor = Color.clear;
            Apply();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            Reset();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void ResetOnEditorLoad()
        {
            Reset();
        }
#endif

        internal static void Reset()
        {
            _skyColor = Color.white;
            _darkestLightColor = Color.clear;
            Apply();
        }

        internal static void Apply()
        {
            if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Shader.SetGlobalColor(SkyColorPropertyId, _skyColor);
                Shader.SetGlobalColor(DarkestLightColorPropertyId, _darkestLightColor);
            }
        }
    }
}
