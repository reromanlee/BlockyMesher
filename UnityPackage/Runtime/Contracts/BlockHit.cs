using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Result of a grid-space DDA voxel raycast.</summary>
    public struct BlockHit
    {
        public Vector3Int BlockPosition;

        /// <summary>Outward face normal at entry; zero when the ray originated inside the hit block.</summary>
        public Vector3Int FaceNormal;

        public ushort BlockId;

        /// <summary>Intersection point in world space.</summary>
        public Vector3 WorldPoint;

        /// <summary>Distance from ray origin to WorldPoint in world units.</summary>
        public float DistanceMeters;

        /// <summary>Coordinate of the empty block adjacent to the hit face.</summary>
        public Vector3Int AdjacentPosition => BlockPosition + FaceNormal;
    }
}
