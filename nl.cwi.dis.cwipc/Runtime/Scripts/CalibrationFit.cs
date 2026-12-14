using System.Collections.Generic;
using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// One sample for CalibrationFit (#112): what the point cloud and the HMD see of the participant at the same moment.
    /// </summary>
    public struct CalibrationSample
    {
        /// <summary>Eye position found in the point cloud, in capture coordinates (local coordinates of the point cloud GameObject).</summary>
        public Vector3 eye;
        /// <summary>Body forward found in the point cloud, in capture coordinates. Horizontal unit vector.</summary>
        public Vector3 forward;
        /// <summary>HMD position in player space (the parent of the point cloud GameObject, normally the XR Origin).</summary>
        public Vector3 hmdPosition;
        /// <summary>HMD forward in player space, horizontal unit vector.</summary>
        public Vector3 hmdForward;
        /// <summary>Weight, for example head confidence times forward confidence. Samples with weight 0 are ignored.</summary>
        public float weight;
    }

    /// <summary>
    /// Result of CalibrationFit.Estimate(): the calibration transform (yaw around Y, then an offset) from
    /// capture coordinates to player space, and how well the samples agree with it.
    /// </summary>
    public struct CalibrationEstimate
    {
        /// <summary>Rotation around Y in degrees, as in Quaternion.Euler(0, yaw, 0).</summary>
        public float yaw;
        /// <summary>Translation after the rotation. Y corrects the difference between the two floors (capture and HMD tracking).</summary>
        public Vector3 offset;
        /// <summary>Samples in the window.</summary>
        public int samples;
        /// <summary>Samples used for the estimate (not dropped as outliers).</summary>
        public int inliers;
        /// <summary>Mean X/Z distance between HMD and the transformed eye position over the inliers, in metres.</summary>
        public float residualDistance;
        /// <summary>Mean angle between HMD forward and the transformed body forward over the inliers, in degrees.</summary>
        public float residualAngle;
        /// <summary>Mean height difference between HMD and the transformed eye position over the inliers, in metres. Reported only, not part of agreed.</summary>
        public float residualHeight;
        /// <summary>Enough inliers, and residualDistance and residualAngle are within the agreement tolerances.</summary>
        public bool agreed;

        public Quaternion rotation => Quaternion.Euler(0, yaw, 0);

        /// <summary>Capture coordinates to player space.</summary>
        public Vector3 Apply(Vector3 p)
        {
            return rotation * p + offset;
        }
    }

    /// <summary>
    /// Fits the calibration transform between capture coordinates and player space (#112), from samples that each
    /// pair the body found in the point cloud with the HMD (terms as in the #112 design comment of 2026-12-10).
    ///
    /// A single sample gives the whole transform: yaw is the angle from the point cloud forward to the HMD forward,
    /// the offset is the HMD position minus the rotated eye position. Several samples are combined with their
    /// weights (a circular mean for yaw). Samples far from the first estimate are dropped as outliers and the
    /// estimate is computed again from the rest. Only the most recent samples are kept (a sliding window), so the
    /// estimate follows a changed rig (for example a reset view moving the Camera Offset).
    ///
    /// Pure computation, so it can be tested with synthetic samples. Choosing the samples (pose, stillness) is the
    /// caller's job.
    /// </summary>
    [System.Serializable]
    public class CalibrationFit
    {
        /// <summary>Samples kept.</summary>
        public int windowSize = 20;
        /// <summary>A sample whose own yaw differs more than this (degrees) from the first estimate is an outlier.</summary>
        public float outlierAngle = 20;
        /// <summary>A sample whose offset (at the first estimate's yaw) is further than this (metres) from the first estimate is an outlier.</summary>
        public float outlierDistance = 0.25f;
        /// <summary>Inliers needed before the fit can be agreed.</summary>
        public int minInliers = 3;
        /// <summary>Agreement tolerance for residualDistance, metres.</summary>
        public float agreedDistance = 0.05f;
        /// <summary>Agreement tolerance for residualAngle, degrees.</summary>
        public float agreedAngle = 5;
        /// <summary>Once agreed, the fit stays agreed up to this residualDistance (metres): hysteresis, so that borderline
        /// samples don't contradict a good fit (#112 decision of 2026-12-11).</summary>
        public float keepAgreedDistance = 0.10f;
        /// <summary>Once agreed, the fit stays agreed up to this residualAngle (degrees).</summary>
        public float keepAgreedAngle = 10;

        /// <summary>Distance from the head centroid to the eyes along the body forward (metres), for EyePosition().</summary>
        public const float eyeForwardOffset = 0.08f;
        /// <summary>Distance from the top of the head down to the eyes (metres), for EyePosition().</summary>
        public const float eyeBelowTop = 0.12f;

        readonly List<CalibrationSample> samples = new List<CalibrationSample>();

        public int Count => samples.Count;

        public void Clear()
        {
            samples.Clear();
        }

        /// <summary>A copy of the samples, oldest first: to restore the fit later with SetSamples() (#119).</summary>
        public CalibrationSample[] GetSamples()
        {
            return samples.ToArray();
        }

        /// <summary>Replace the samples by a copy of these (from GetSamples()).</summary>
        public void SetSamples(CalibrationSample[] restored)
        {
            samples.Clear();
            if (restored != null) foreach (var s in restored) Add(s);
        }

        public void Add(CalibrationSample sample)
        {
            if (!(sample.weight > 0)) return;
            samples.Add(sample);
            while (samples.Count > windowSize) samples.RemoveAt(0);
        }

        /// <summary>
        /// Eye position from a detected body: horizontally the head centroid moved forward by forwardOffset, vertically
        /// belowTop under the top of the head. The point cloud head centroid is in the middle of the head (and its height
        /// depends on how much of the head the slab contains), the HMD camera at the eyes.
        /// </summary>
        public static Vector3 EyePosition(DetectedBody body, float forwardOffset = eyeForwardOffset, float belowTop = eyeBelowTop)
        {
            Vector3 eye = body.head.centroid + body.forward * forwardOffset;
            eye.y = body.head.top.y - belowTop;
            return eye;
        }

        /// <summary>Yaw (degrees) that turns the point cloud forward of a sample into its HMD forward.</summary>
        public static float SampleYaw(CalibrationSample s)
        {
            return Vector3.SignedAngle(Flat(s.forward), Flat(s.hmdForward), Vector3.up);
        }

        /// <summary>Offset for a sample at a given yaw: HMD position minus the rotated eye position.</summary>
        public static Vector3 SampleOffset(CalibrationSample s, float yaw)
        {
            return s.hmdPosition - Quaternion.Euler(0, yaw, 0) * s.eye;
        }

        /// <summary>The current estimate, or null if there are no samples. wasAgreed: the previous estimate was agreed,
        /// so the wider keepAgreed tolerances apply.</summary>
        public CalibrationEstimate? Estimate(bool wasAgreed = false)
        {
            if (samples.Count == 0) return null;
            bool[] use = new bool[samples.Count];
            for (int i = 0; i < use.Length; i++) use[i] = true;
            Combine(use, out float yaw, out Vector3 offset);
            // Drop outliers against the first estimate, then combine again.
            int inliers = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i];
                bool ok = Mathf.Abs(Mathf.DeltaAngle(yaw, SampleYaw(s))) <= outlierAngle
                    && (SampleOffset(s, yaw) - offset).magnitude <= outlierDistance;
                use[i] = ok;
                if (ok) inliers++;
            }
            if (inliers == 0)
            {
                // Nothing agrees with anything: keep the first estimate, which can't be agreed.
                for (int i = 0; i < use.Length; i++) use[i] = true;
            }
            else
            {
                Combine(use, out yaw, out offset);
            }
            var rv = new CalibrationEstimate { yaw = yaw, offset = offset, samples = samples.Count, inliers = inliers };
            float distanceSum = 0, angleSum = 0, heightSum = 0;
            int n = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (!use[i]) continue;
                var s = samples[i];
                Vector3 d = s.hmdPosition - rv.Apply(s.eye);
                heightSum += Mathf.Abs(d.y);
                distanceSum += Flat(d).magnitude;
                angleSum += Mathf.Abs(Mathf.DeltaAngle(yaw, SampleYaw(s)));
                n++;
            }
            rv.residualDistance = distanceSum / n;
            rv.residualAngle = angleSum / n;
            rv.residualHeight = heightSum / n;
            float maxDistance = wasAgreed ? keepAgreedDistance : agreedDistance;
            float maxAngle = wasAgreed ? keepAgreedAngle : agreedAngle;
            rv.agreed = inliers >= minInliers && rv.residualDistance <= maxDistance && rv.residualAngle <= maxAngle;
            return rv;
        }

        void Combine(bool[] use, out float yaw, out Vector3 offset)
        {
            float sin = 0, cos = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (!use[i]) continue;
                float a = SampleYaw(samples[i]) * Mathf.Deg2Rad;
                sin += samples[i].weight * Mathf.Sin(a);
                cos += samples[i].weight * Mathf.Cos(a);
            }
            yaw = Mathf.Atan2(sin, cos) * Mathf.Rad2Deg;
            // With the yaw fixed, the weighted mean of the per-sample offsets is the least-squares offset.
            Vector3 sum = Vector3.zero;
            float weight = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (!use[i]) continue;
                sum += samples[i].weight * SampleOffset(samples[i], yaw);
                weight += samples[i].weight;
            }
            offset = sum / weight;
        }

        static Vector3 Flat(Vector3 v)
        {
            return new Vector3(v.x, 0, v.z);
        }
    }
}
