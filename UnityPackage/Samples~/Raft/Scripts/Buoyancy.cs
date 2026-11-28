using System.Collections.Generic;
using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Floats a landscape on a Rigidbody. Every submerged block of its box colliders receives
    /// upward buoyant force proportional to displaced volume, naturally righting the raft.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class Buoyancy : MonoBehaviour
    {
        [SerializeField] private Water water;

        [Tooltip("Block density relative to water. Values below 1 float.")]
        [SerializeField, Range(0.05f, 2f)] private float density = 0.25f;

        [Tooltip("Damping applied while the raft is fully submerged.")]
        [SerializeField, Min(0f)] private float waterDrag = 3f;

        private Rigidbody _body;
        private readonly List<BoxCollider> _boxes = new List<BoxCollider>();

        public Water Water
        {
            get => water;
            set => water = value;
        }

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
        }

        private void FixedUpdate()
        {
            if (water == null || _body == null)
            {
                return;
            }

            GetComponentsInChildren(false, _boxes);
            float totalVolume = 0f;
            float submergedVolume = 0f;
            for (int boxIndex = 0; boxIndex < _boxes.Count; boxIndex++)
            {
                BoxCollider box = _boxes[boxIndex];
                if (!box.enabled)
                {
                    continue;
                }

                // Split merged box colliders back into unit blocks for per-block buoyant forces.
                Vector3Int blockCount = Vector3Int.Max(Vector3Int.RoundToInt(box.size), Vector3Int.one);
                Vector3 blockSize = new Vector3(box.size.x / blockCount.x, box.size.y / blockCount.y, box.size.z / blockCount.z);
                Vector3 scaledSize = Vector3.Scale(blockSize, box.transform.lossyScale);
                float blockVolume = scaledSize.x * scaledSize.y * scaledSize.z;
                Vector3 firstCenter = box.center - (box.size - blockSize) * 0.5f;
                totalVolume += blockVolume * blockCount.x * blockCount.y * blockCount.z;

                for (int y = 0; y < blockCount.y; y++)
                {
                    for (int z = 0; z < blockCount.z; z++)
                    {
                        for (int x = 0; x < blockCount.x; x++)
                        {
                            Vector3 worldCenter = box.transform.TransformPoint(firstCenter + Vector3.Scale(new Vector3(x, y, z), blockSize));
                            float submergedFraction = Mathf.Clamp01((water.SurfaceHeight - worldCenter.y) / scaledSize.y + 0.5f);
                            if (submergedFraction <= 0f)
                            {
                                continue;
                            }
                            submergedVolume += blockVolume * submergedFraction;
                            _body.AddForceAtPosition(-Physics.gravity * (blockVolume * submergedFraction), worldCenter);
                        }
                    }
                }
            }

            if (totalVolume <= 0f)
            {
                return;
            }

            // Mass follows block volume so edited rafts float higher or lower.
            _body.mass = totalVolume * density;
            float submergedRatio = submergedVolume / totalVolume;
            float damping = waterDrag * submergedRatio;
#if UNITY_6000_0_OR_NEWER
            _body.linearDamping = damping;
            _body.angularDamping = damping;
#else
            _body.drag = damping;
            _body.angularDrag = damping;
#endif
        }
    }
}
