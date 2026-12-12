using System.Collections.Generic;
using UnityEngine;
#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif

namespace Cwipc
{
    /// <summary>
    /// Automatic self-calibration (#112, #109): fits the calibration transform between capture coordinates and
    /// player space from the bodies found by HeadDetector and the HMD, and writes it into the local transform of
    /// this GameObject (the point cloud GameObject; its parent is player space, normally the XR Origin).
    ///
    /// Put it on the point cloud GameObject (in the samples: PointCloudPipeline) and wire
    /// HeadDetector.bodyDetected to AddDetection(). A detection becomes a CalibrationFit sample only if the head
    /// and the arms-forward pose were found (#113), the HMD is still (so capture latency doesn't matter), and the
    /// HMD isn't looking (nearly) straight up or down (its horizontal forward then stands for the body forward).
    /// Terms as in the #112 design comment of 2026-12-10.
    /// </summary>
    public class PointCloudSelfCalibration : MonoBehaviour
    {
        /// <summary>Why the most recent detection was or wasn't used.</summary>
        public enum SampleStatus { None, Used, NoHead, NoForward, PoseUnstable, Moving, NotLevel, NoHmd }

        [Tooltip("The HMD camera (Main Camera under the XR Origin's Camera Offset)")]
        public Transform hmd;
        [Tooltip("Transform the detections are local to (the PointCloudRenderer's). Empty: the renderer found under this GameObject")]
        public Transform pointCloudTransform;
        [Tooltip("Write the estimate into this GameObject's local transform. Off: only fit and report")]
        public bool applyEstimate = true;
        [Tooltip("Minimum head confidence for a sample")]
        public float minHeadConfidence = 0.5f;
        [Tooltip("The HMD counts as still if it moved less than this (metres) during stillTime")]
        public float stillDistance = 0.03f;
        [Tooltip("The HMD counts as still if it turned less than this (degrees) during stillTime")]
        public float stillAngle = 3f;
        [Tooltip("Seconds the HMD has to be still")]
        public float stillTime = 0.5f;
        [Tooltip("The body forward counts as stable if it turned less than this (degrees) during forwardStableTime. Excludes detections while the arms are still being raised or lowered")]
        public float forwardStableAngle = 10f;
        [Tooltip("Seconds the body forward has to be stable (over consecutive detections with a forward direction)")]
        public float forwardStableTime = 0.5f;
        [Tooltip("Maximum HMD pitch (degrees, up or down) for its horizontal forward to count as the body forward. Tilting the head down to look at the hands doesn't change the horizontal forward")]
        public float maxPitch = 60f;
        [Tooltip("Write a stats record for every detection")]
        public bool writeStats = true;
        [Tooltip("The fit and its tolerances")]
        public CalibrationFit fit = new CalibrationFit();

        [Header("Introspection (for debugging)")]
        [SerializeField] SampleStatus lastStatus;
        [SerializeField] bool hmdStill;
        [SerializeField] float estimateYaw;
        [SerializeField] Vector3 estimateOffset;
        [SerializeField] int estimateInliers;
        [SerializeField] float residualDistance;
        [SerializeField] float residualAngle;
        [SerializeField] bool agreed;

        struct HmdPose
        {
            public float time;
            public Vector3 position;
            public Vector3 forward;
        }
        readonly List<HmdPose> history = new List<HmdPose>();

        readonly BodyForwardStability forwardStability = new BodyForwardStability();
        bool forwardStable;

        /// <summary>The most recent detection, as received.</summary>
        public DetectedBody? LastBody { get; private set; }
        /// <summary>Time.time at which the most recent detection was received.</summary>
        public float LastBodyTime { get; private set; }
        /// <summary>Why the most recent detection was or wasn't used.</summary>
        public SampleStatus LastStatus => lastStatus;
        /// <summary>The HMD has been still for stillTime.</summary>
        public bool HmdStill => hmdStill;
        /// <summary>The current estimate, null before the first sample.</summary>
        public CalibrationEstimate? Estimate { get; private set; }
        /// <summary>How many samples the fit has taken in so far (status Used). The reset view counts the new ones during confirmation.</summary>
        public int UsedSampleCount { get; private set; }

        /// <summary>Forget all samples and put the transform back to identity.</summary>
        public void ResetFit()
        {
            fit.Clear();
            Estimate = null;
            agreed = false;
            estimateInliers = 0;
            if (applyEstimate)
            {
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
            }
        }

        void Start()
        {
            if (pointCloudTransform == null)
            {
                PointCloudRenderer renderer = GetComponentInChildren<PointCloudRenderer>();
                pointCloudTransform = renderer != null ? renderer.transform : transform;
            }
        }

        void Update()
        {
            if (hmd == null || transform.parent == null) return;
            float now = Time.time;
            history.Add(new HmdPose
            {
                time = now,
                position = transform.parent.InverseTransformPoint(hmd.position),
                forward = transform.parent.InverseTransformDirection(hmd.forward),
            });
            while (history.Count > 0 && history[0].time < now - stillTime - 0.5f) history.RemoveAt(0);
            hmdStill = IsStill(now);
        }

        bool IsStill(float now)
        {
            if (history.Count == 0 || history[0].time > now - stillTime) return false;
            HmdPose current = history[history.Count - 1];
            foreach (var p in history)
            {
                if (p.time < now - stillTime) continue;
                if ((p.position - current.position).magnitude > stillDistance) return false;
                if (Vector3.Angle(p.forward, current.forward) > stillAngle) return false;
            }
            return true;
        }

        /// <summary>Called with every detection, normally from HeadDetector.bodyDetected.</summary>
        public void AddDetection(DetectedBody body)
        {
            LastBody = body;
            LastBodyTime = Time.time;
            forwardStable = forwardStability.Add(body, LastBodyTime, forwardStableAngle, forwardStableTime);
            CalibrationSample sample = default;
            lastStatus = Classify(body, ref sample);
            if (lastStatus == SampleStatus.Used)
            {
                UsedSampleCount++;
                fit.Add(sample);
                Estimate = fit.Estimate(agreed);
                if (Estimate.HasValue)
                {
                    var e = Estimate.Value;
                    estimateYaw = e.yaw;
                    estimateOffset = e.offset;
                    estimateInliers = e.inliers;
                    residualDistance = e.residualDistance;
                    residualAngle = e.residualAngle;
                    agreed = e.agreed;
                    if (applyEstimate && e.inliers >= fit.minInliers)
                    {
                        transform.localRotation = e.rotation;
                        transform.localPosition = e.offset;
                    }
                }
            }
            WriteStats(body, sample);
        }

        SampleStatus Classify(DetectedBody body, ref CalibrationSample sample)
        {
            if (hmd == null || transform.parent == null || history.Count == 0) return SampleStatus.NoHmd;
            if (body.head.confidence < minHeadConfidence) return SampleStatus.NoHead;
            if (!(body.forwardConfidence > 0)) return SampleStatus.NoForward;
            if (!forwardStable) return SampleStatus.PoseUnstable;
            if (!hmdStill) return SampleStatus.Moving;
            HmdPose current = history[history.Count - 1];
            float pitch = Mathf.Asin(Mathf.Clamp(current.forward.normalized.y, -1, 1)) * Mathf.Rad2Deg;
            if (Mathf.Abs(pitch) > maxPitch) return SampleStatus.NotLevel;
            // Detections are local to the renderer; the fit wants this GameObject's local coordinates
            // (identical unless the renderer has its own transform).
            Matrix4x4 toLocal = transform.worldToLocalMatrix * pointCloudTransform.localToWorldMatrix;
            Vector3 hmdForward = current.forward;
            hmdForward.y = 0;
            sample = new CalibrationSample
            {
                eye = toLocal.MultiplyPoint3x4(CalibrationFit.EyePosition(body)),
                forward = toLocal.MultiplyVector(body.forward),
                hmdPosition = current.position,
                hmdForward = hmdForward.normalized,
                weight = body.head.confidence * body.forwardConfidence,
            };
            return SampleStatus.Used;
        }

        void WriteStats(DetectedBody body, CalibrationSample sample)
        {
#if !VRT_WITHOUT_STATS
            if (!writeStats) return;
            string msg = $"pc_ts={body.head.timestamp}, status={lastStatus}, hmd_still={hmdStill}, forward_stable={forwardStable}";
            if (lastStatus == SampleStatus.Used)
            {
                msg += $", eye_x={Statistics.Num(sample.eye.x, 3)}, eye_y={Statistics.Num(sample.eye.y, 3)}, eye_z={Statistics.Num(sample.eye.z, 3)}, " +
                    $"hmd_x={Statistics.Num(sample.hmdPosition.x, 3)}, hmd_y={Statistics.Num(sample.hmdPosition.y, 3)}, hmd_z={Statistics.Num(sample.hmdPosition.z, 3)}, " +
                    $"sample_yaw={Statistics.Num(CalibrationFit.SampleYaw(sample), 1)}, weight={Statistics.Num(sample.weight, 2)}";
            }
            if (Estimate.HasValue)
            {
                var e = Estimate.Value;
                msg += $", yaw={Statistics.Num(e.yaw, 1)}, offset_x={Statistics.Num(e.offset.x, 3)}, offset_y={Statistics.Num(e.offset.y, 3)}, offset_z={Statistics.Num(e.offset.z, 3)}, " +
                    $"samples={e.samples}, inliers={e.inliers}, residual_m={Statistics.Num(e.residualDistance, 3)}, " +
                    $"residual_deg={Statistics.Num(e.residualAngle, 1)}, residual_height_m={Statistics.Num(e.residualHeight, 3)}, agreed={e.agreed}";
            }
            Statistics.Output(nameof(PointCloudSelfCalibration), msg);
#endif
        }
    }

    /// <summary>
    /// Whether the body forward has been stable over consecutive detections (#112): detections while the arms are
    /// still being raised or lowered give a forward that is tens of degrees off (live test 2026-12-11), so a sample
    /// is only taken once the forward has stayed within an angle for a while. A detection without a forward
    /// direction starts over.
    /// </summary>
    public class BodyForwardStability
    {
        struct Observation
        {
            public float time;
            public Vector3 forward;
        }
        readonly List<Observation> history = new List<Observation>();

        /// <summary>Add a detection; returns whether the forward has stayed within maxAngle degrees for minTime seconds.</summary>
        public bool Add(DetectedBody body, float now, float maxAngle, float minTime)
        {
            if (!(body.forwardConfidence > 0))
            {
                history.Clear();
                return false;
            }
            Vector3 forward = body.forward;
            forward.y = 0;
            history.Add(new Observation { time = now, forward = forward });
            // Keep the newest observation that is at least minTime old, and everything after it.
            while (history.Count > 1 && history[1].time <= now - minTime) history.RemoveAt(0);
            if (history[0].time > now - minTime) return false;
            foreach (var o in history)
            {
                if (Vector3.Angle(o.forward, forward) > maxAngle) return false;
            }
            return true;
        }
    }
}
