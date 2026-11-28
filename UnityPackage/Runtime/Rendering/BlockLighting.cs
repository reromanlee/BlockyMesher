using reromanlee.BlockyMesher.Common.Lifecycle;
using UnityEngine;

namespace reromanlee.BlockyMesher.Rendering
{
    /// <summary>Global skylight color shared by all rendered landscapes.</summary>
    public static class BlockLighting
    {
        private static readonly int SkyColorPropertyId = Shader.PropertyToID("_BlockySkyColor");
        private static Color _skyColor = Color.white;

        /// <summary>
        /// Full skylight color applied in the block shader without rebuilding meshes.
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
            Apply();
        }

        internal static void Apply()
        {
            if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                Shader.SetGlobalColor(SkyColorPropertyId, _skyColor);
            }
        }
    }
}
