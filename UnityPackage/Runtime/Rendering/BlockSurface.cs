using System;
using reromanlee.BlockyMesher.Common.Lifecycle;
using UnityEngine;

namespace reromanlee.BlockyMesher.Rendering
{
    /// <summary>
    /// Global world seed and runtime quality overrides for GPU block texture variation and sub-biome tinting.
    /// Updates shaders with zero mesh rebuilds and notifies active landscapes to refresh registry shader keywords.
    /// </summary>
    public static class BlockSurface
    {
        private static readonly int WorldSeedPropertyId = Shader.PropertyToID("_BlockyWorldSeed");

        private static uint _overrideWorldSeed;
        private static bool _hasWorldSeedOverride;
        private static uint _defaultWorldSeed;
        private static bool _hasDefaultWorldSeed;
        private static bool? _textureVariationOverride;
        private static bool? _subBiomeTintOverride;

        /// <summary>Raised when global surface quality overrides change so active landscapes sync registry keywords.</summary>
        internal static event Action Changed;

        /// <summary>Whether an explicit global <see cref="WorldSeed"/> override is active.</summary>
        public static bool HasWorldSeedOverride => _hasWorldSeedOverride;

        /// <summary>
        /// Explicit global seed driving deterministic block texture variation and sub-biome noise across all landscapes.
        /// Reading returns the active global seed (explicit override, synced streamer default, or 0).
        /// </summary>
        public static uint WorldSeed
        {
            get => _hasWorldSeedOverride ? _overrideWorldSeed : (_hasDefaultWorldSeed ? _defaultWorldSeed : 0u);
            set
            {
                _overrideWorldSeed = value;
                _hasWorldSeedOverride = true;
                Apply();
            }
        }

        /// <summary>
        /// Optional global quality override for GPU block texture variation
        /// (null defers to each BlockRegistry; false strips variation shaders globally for low-end WebGL/Android).
        /// </summary>
        public static bool? TextureVariationOverride
        {
            get => _textureVariationOverride;
            set
            {
                if (_textureVariationOverride == value)
                {
                    return;
                }
                _textureVariationOverride = value;
                Changed?.Invoke();
            }
        }

        /// <summary>
        /// Optional global quality override for seeded sub-biome gradient tinting
        /// (null defers to each BlockRegistry; false strips tint shaders globally for low-end WebGL/Android).
        /// </summary>
        public static bool? SubBiomeTintOverride
        {
            get => _subBiomeTintOverride;
            set
            {
                if (_subBiomeTintOverride == value)
                {
                    return;
                }
                _subBiomeTintOverride = value;
                Changed?.Invoke();
            }
        }

        /// <summary>Clears any explicit global <see cref="WorldSeed"/> override so streamed or registry seeds apply.</summary>
        public static void ResetWorldSeed()
        {
            _overrideWorldSeed = 0u;
            _hasWorldSeedOverride = false;
            Apply();
        }

        /// <summary>Clears global quality overrides so each BlockRegistry controls its own surface toggles.</summary>
        public static void ResetQualityOverrides()
        {
            bool didChange = _textureVariationOverride.HasValue || _subBiomeTintOverride.HasValue;
            _textureVariationOverride = null;
            _subBiomeTintOverride = null;
            if (didChange)
            {
                Changed?.Invoke();
            }
        }

        /// <summary>Packs a seed into (noiseOffsetX, noiseOffsetZ, exact16BitSeedHash, priorityWeight) for BlockShader.</summary>
        internal static Vector4 PackSeedVector(uint seed, float priorityWeight)
        {
            uint hash = HashSeed(seed);
            float offsetX = (hash & 0x3FFFu) * 0.137f;
            float offsetZ = ((hash >> 14) & 0x3FFFu) * 0.173f;
            float seedLow = hash & 0xFFFFu;
            return new Vector4(offsetX, offsetZ, seedLow, priorityWeight);
        }

        internal static void SetDefaultWorldSeed(uint seed)
        {
            _defaultWorldSeed = seed;
            _hasDefaultWorldSeed = true;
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
            _overrideWorldSeed = 0u;
            _hasWorldSeedOverride = false;
            _defaultWorldSeed = 0u;
            _hasDefaultWorldSeed = false;
            _textureVariationOverride = null;
            _subBiomeTintOverride = null;
            Apply();
            Changed?.Invoke();
        }

        internal static void Apply()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            if (_hasWorldSeedOverride)
            {
                Shader.SetGlobalVector(WorldSeedPropertyId, PackSeedVector(_overrideWorldSeed, 1f));
            }
            else if (_hasDefaultWorldSeed)
            {
                Shader.SetGlobalVector(WorldSeedPropertyId, PackSeedVector(_defaultWorldSeed, 0.5f));
            }
            else
            {
                Shader.SetGlobalVector(WorldSeedPropertyId, Vector4.zero);
            }
        }

        private static uint HashSeed(uint seed)
        {
            uint hash = seed ^ 0x9E3779B9u;
            hash ^= hash >> 16;
            hash *= 0x85EBCA6Bu;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35u;
            hash ^= hash >> 16;
            return hash;
        }
    }
}
