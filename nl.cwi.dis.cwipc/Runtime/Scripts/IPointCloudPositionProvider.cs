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

    /// <summary>
    /// The head and the body's forward direction found in a point cloud by
    /// IPointCloudPositionProvider.DetectBody() (#113). Same coordinates as DetectedHead.
    /// </summary>
    public struct DetectedBody
    {
        /// <summary>The head, as DetectHead() would return it (timestamp, confidence, positions).</summary>
        public DetectedHead head;
        /// <summary>
        /// Horizontal unit vector: the direction the body (not the head) faces. Zero if nothing was found.
        /// Only meaningful with forwardConfidence above 0.
        /// </summary>
        public Vector3 forward;
        /// <summary>
        /// Heuristic score 0..1 for forward, not a probability. Callers choose their own threshold.
        /// Above 0 only if the user stands with both arms stretched forward (see BodyDetection).
        /// </summary>
        public float forwardConfidence;
        /// <summary>
        /// Horizontal unit vector: mean direction of the arm points from the head, also when the arms aren't
        /// forward. Zero if too few arm points were found. Used by BodyDetection.Guidance().
        /// </summary>
        public Vector3 armDirection;
        /// <summary>True if arm points in front of the body were found on both sides of its midline (both arms).</summary>
        public bool armsOnBothSides;
        /// <summary>
        /// Diagnostic name=value fields for head and forward (including the method used for forward),
        /// for stats records only. Don't base decisions on it: that's what the confidences are for.
        /// </summary>
        public string diagnostics;
    }

    public interface IPointCloudPositionProvider
    {
        Vector3? GetPosition();
        int GetCameraCount();
        /// <summary>
        /// The capturer's JSON configuration (the cameraconfig), or null if there is none (not a camera capturer).
        /// Used for the capture setup of the reset view (#111): camera count and camera positions.
        /// The default implementation (always null) keeps other implementers (VR2Gather) compiling.
        /// </summary>
        string GetCaptureConfig() => null;
        /// <summary>
        /// Find the head in the most recent point cloud (#106).
        /// Returns null if there is nothing to measure (no point cloud yet, or an empty one).
        /// May be called from any thread. octreeVoxelization: see HeadDetection.Detect().
        /// The default implementation (always null) is a stopgap until the pass-through methods
        /// in the pipelines are replaced (#107).
        /// </summary>
        DetectedHead? DetectHead(bool octreeVoxelization = false) => null;
        /// <summary>
        /// Find the head and the body's forward direction in the most recent point cloud (#113).
        /// Returns null if there is nothing to measure. May be called from any thread.
        /// The default implementation wraps DetectHead() with forwardConfidence 0, so providers that only
        /// implement DetectHead() (VR2Gather's PointCloudPipelineSelf, for now) still work with HeadDetector.
        /// </summary>
        DetectedBody? DetectBody(bool octreeVoxelization = false)
        {
            DetectedHead? head = DetectHead(octreeVoxelization);
            if (head == null) return null;
            return new DetectedBody { head = head.Value, forwardConfidence = 0, diagnostics = head.Value.diagnostics + ", forward_method=unsupported" };
        }
    }
}
