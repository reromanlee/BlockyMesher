using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Common.Lifecycle
{
    /// <summary>Safe Unity object destruction, transient hide flags, and headless graphics guards.</summary>
    internal static class UnityObjectLifecycle
    {
        public static bool IsGraphicsDeviceAvailable => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        public static HideFlags TransientAssetHideFlags => Application.isPlaying ? HideFlags.DontSave : HideFlags.HideAndDontSave;

        public static HideFlags SceneObjectHideFlags => Application.isPlaying
            ? HideFlags.DontSave | HideFlags.NotEditable
            : HideFlags.HideAndDontSave;

        public static void Destroy(Object target)
        {
            if (target == null)
            {
                return;
            }
            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
