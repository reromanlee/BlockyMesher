using System.Text;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;
using UnityEngine.Serialization;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// On-screen runtime metrics readout for profiling builds (including WebGL).
    /// Reuses a single StringBuilder across refresh intervals and skips all IMGUI work while hidden.
    /// </summary>
    [AddComponentMenu("BlockyMesher/Landscape Metrics Overlay")]
    public sealed class LandscapeMetricsOverlay : MonoBehaviour
    {
        [Tooltip("Target landscape to profile. Auto-discovers the first Landscape in the scene when empty.")]
        [SerializeField] private Landscape landscape;

        [FormerlySerializedAs("visible")]
        [SerializeField] private bool isVisible = true;

        [Tooltip("Seconds between overlay text refreshes.")]
        [FormerlySerializedAs("interval")]
        [SerializeField, Min(0.1f)] private float refreshIntervalSeconds = 0.25f;

        private readonly StringBuilder _textBuilder = new StringBuilder(512);
        private readonly GUIContent _content = new GUIContent();
        private GUIStyle _boxStyle;
        private float _nextRefreshTimeSeconds;
        private float _smoothedFrameSeconds = 1f / 60f;

        public bool IsVisible
        {
            get => isVisible;
            set => isVisible = value;
        }

        public float RefreshIntervalSeconds
        {
            get => refreshIntervalSeconds;
            set => refreshIntervalSeconds = Mathf.Max(0.1f, value);
        }

        private void Update()
        {
            _smoothedFrameSeconds = Mathf.Lerp(_smoothedFrameSeconds, Time.unscaledDeltaTime, 0.1f);
            if (!isVisible || Time.unscaledTime < _nextRefreshTimeSeconds)
            {
                return;
            }
            _nextRefreshTimeSeconds = Time.unscaledTime + refreshIntervalSeconds;

            if (landscape == null)
            {
                landscape = FindAnyObjectByType<Landscape>();
            }

            _textBuilder.Clear();
            float framesPerSecond = _smoothedFrameSeconds > 0.0001f ? 1f / _smoothedFrameSeconds : 0f;
            _textBuilder.AppendFormat("{0:0} fps, {1:0.0} ms/frame\n", framesPerSecond, _smoothedFrameSeconds * 1000f);
            if (landscape != null)
            {
                LandscapeMetrics metrics = landscape.GetMetrics();
                metrics.FormatTo(_textBuilder);
            }
            else
            {
                _textBuilder.Append("No landscape in the scene.");
            }
            _content.text = _textBuilder.ToString();
        }

        private void OnGUI()
        {
            if (!isVisible)
            {
                return;
            }
            if (_boxStyle == null)
            {
                _boxStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 13,
                    padding = new RectOffset(10, 10, 8, 8),
                };
            }
            Vector2 size = _boxStyle.CalcSize(_content);
            GUI.Box(new Rect(10f, 10f, size.x, size.y), _content, _boxStyle);
        }
    }
}
