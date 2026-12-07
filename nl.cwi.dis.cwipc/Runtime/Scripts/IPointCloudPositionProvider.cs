using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Cwipc
{
    using Timestamp = System.Int64;

    /// <summary>
    /// The head found in a point cloud by IPointCloudPositionProvider.DetectHead() (#106).
    /// Positions are in local Unity coordinates of the point cloud GameObject: cwipc coordinates
    /// (right-handed) mirrored in X to Unity's left-handed coordinates, like GetPosition().
    /// Use the point cloud GameObject's transform.TransformPoint() to get world coordinates.
    /// </summary>
    public struct DetectedHead
    {
        /// <summary>Timestamp of the point cloud the head was found in.</summary>
        public Timestamp timestamp;
        /// <summary>
        /// Heuristic score 0..1, not a probability: 1 means the head slab looks like exactly one head,
        /// 0 that it isn't a head. Callers choose their own threshold.
        /// </summary>
        public float confidence;
        /// <summary>Top of the head.</summary>
        public Vector3 top;
        /// <summary>Centroid of the head slab (the points within a short distance below the top).</summary>
        public Vector3 centroid;
        /// <summary>
        /// Diagnostic name=value fields (spread, point counts) for stats records only, so the
        /// confidence calculation can be checked afterwards. Don't base decisions on it: that's what
        /// confidence is for.
        /// </summary>
        public string diagnostics;
    }

    public interface IPointCloudPositionProvider
    {
        Vector3? GetPosition();
        int GetCameraCount();
        /// <summary>
        /// Find the head in the most recent point cloud (#106).
        /// Returns null if there is nothing to measure (no point cloud yet, or an empty one).
        /// May be called from any thread. octreeVoxelization: see HeadDetection.Detect().
        /// The default implementation (always null) is a stopgap until the pass-through methods
        /// in the pipelines are replaced (#107).
        /// </summary>
        DetectedHead? DetectHead(bool octreeVoxelization = false) => null;
    }
}
