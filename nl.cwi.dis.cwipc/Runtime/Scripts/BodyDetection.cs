using System.Globalization;
using Unity.Collections;
using UnityEngine;

namespace Cwipc
{
    using Timestamp = System.Int64;

    /// <summary>BodyDetection.Guidance(): what the user should do to get into the arms-forward pose.</summary>
    public enum PoseGuidance
    {
        /// <summary>No body found in the point cloud.</summary>
        NoBody,
        /// <summary>In the pose, facing the desired direction: the forward can be used.</summary>
        Ok,
        /// <summary>No arms found: arms down, or facing away (indistinguishable). "Face the camera and stretch both arms forward."</summary>
        ArmsForward,
        /// <summary>Only one arm forward, or the arms aren't clearly in front.</summary>
        BothArms,
        /// <summary>Turned to their right: turn left.</summary>
        TurnLeft,
        /// <summary>Turned to their left: turn right.</summary>
        TurnRight,
    }

    /// <summary>
    /// Finds the head and the body's forward direction in a point cloud (#113). Pure computation on the
    /// points, independent of where they come from, so it can be tested with synthetic points.
    ///
    /// The head comes from HeadDetection (#106). The forward direction is only given for one pose: standing
    /// with both arms stretched forward (terms as in the #113 decision comment):
    /// - Torso shell: the torso slab (a horizontal slab of the body below the head, near the head
    ///   horizontally) is wider along the shoulders than it is deep. Its main axis in X/Z (PCA) is the
    ///   shoulder axis; the torso normal is perpendicular to it, with its sign open.
    /// - Arm points: points at arm height, further from the head than the torso. Their mean direction
    ///   from the head is the arm direction.
    /// - Arms-forward check: enough arm points in front of the head (along the torso normal, signed towards
    ///   the arms), almost all arm points there, and some on both sides of the body's midline. Then forward
    ///   is the signed torso normal (or the mean direction of the front arm points if there is no usable
    ///   shoulder axis), with a confidence above 0. Otherwise forward is zero, with confidence 0.
    ///
    /// Why only this pose: with one camera only the surface nearest to it is captured, and the shape of the
    /// torso alone can't tell a front from a back or a side, and underestimates turns (measured on the
    /// cwipc_test poses/single recording). Arms forward can be seen: turned away they are hidden, turned
    /// sideways only one arm is visible, off to one side. Callers that want the user in this pose can use
    /// Guidance() to tell which way to turn.
    /// </summary>
    public static class BodyDetection
    {
        /// <summary>Top of the torso slab, in meters below the top of the head.</summary>
        public const float torsoSlabTop = 0.40f;
        /// <summary>Bottom of the torso slab, in meters below the top of the head.</summary>
        public const float torsoSlabBottom = 0.65f;
        /// <summary>Horizontal distance (meters) from the head centroid within which points belong to the torso.</summary>
        public const float torsoRadius = 0.28f;
        /// <summary>Fewer torso slab points means no shoulder axis.</summary>
        public const int minTorsoPoints = 100;
        /// <summary>Torso slab elongation (ratio of the standard deviations along and across the shoulder axis) at which shell confidence is 0.</summary>
        public const float elongationZeroConfidence = 1.2f;
        /// <summary>Torso slab elongation from which shell confidence is 1.</summary>
        public const float elongationFullConfidence = 1.7f;
        /// <summary>Shell confidence from which the torso normal gives the forward direction (else the arms do).</summary>
        public const float shellUsableConfidence = 0.3f;

        /// <summary>Top of the arm slab, in meters below the top of the head.</summary>
        public const float armSlabTop = 0.20f;
        /// <summary>Bottom of the arm slab, in meters below the top of the head.</summary>
        public const float armSlabBottom = 0.60f;
        /// <summary>Horizontal distance (meters) from the head centroid from which arm slab points are arm points.</summary>
        public const float armMinDistance = 0.35f;
        /// <summary>Horizontal distance (meters) from the head centroid up to which arm slab points are arm points.</summary>
        public const float armMaxDistance = 0.90f;
        /// <summary>Fewer arm points means no arms (and no arm direction); for the arms-forward check, fewer front arm points means not arms forward. Twice as many gives full confidence.</summary>
        public const int minArmPoints = 20;
        /// <summary>Arm points at least this far (meters) in front of the head centroid, along the forward candidate, are front arm points.</summary>
        public const float armFrontDistance = 0.25f;
        /// <summary>Fraction of the arm points that must be front arm points.</summary>
        public const float minFrontFraction = 0.8f;
        /// <summary>Front arm points more than this far (meters) from the midline are on its left or right side.</summary>
        public const float armSideOffset = 0.05f;
        /// <summary>Front arm points needed on each side of the midline: both arms.</summary>
        public const int minArmPointsPerSide = 5;
        /// <summary>Confidence factor for a forward from the arms alone (no usable shoulder axis): less precise.</summary>
        public const float armsOnlyFactor = 0.5f;

        /// <summary>Guidance(): largest angle (degrees) between forward and the desired direction that is Ok.</summary>
        public const float guidanceTolerance = 20f;
        /// <summary>Guidance(): if the arms-forward check fails, an arm direction further than this (degrees) from the desired direction means the user is turned, else that only one arm is forward.</summary>
        public const float guidanceTurnedArms = 40f;

        /// <summary>
        /// Detect head and forward in points given in cwipc coordinates (right-handed, Y up). The result
        /// is in Unity coordinates (X mirrored). Returns null for an empty point cloud.
        /// </summary>
        public static DetectedBody? Detect(NativeArray<cwipc.point> points, Timestamp timestamp)
        {
            DetectedHead? maybeHead = HeadDetection.Detect(points, timestamp);
            if (maybeHead == null) return null;
            DetectedHead head = maybeHead.Value;
            // Back to cwipc coordinates: HeadDetection mirrors X for Unity.
            Vector2 center = new Vector2(-head.centroid.x, head.centroid.z);
            float topY = head.top.y;
            int n = points.Length;
            //
            // Torso slab: centroid and covariance in X/Z.
            //
            float torsoHigh = topY - torsoSlabTop;
            float torsoLow = topY - torsoSlabBottom;
            double sx = 0, sz = 0;
            int nTorso = 0;
            for (int i = 0; i < n; i++)
            {
                cwipc.point p = points[i];
                if (p.y < torsoLow || p.y > torsoHigh) continue;
                float dx = p.x - center.x, dz = p.z - center.y;
                if (dx * dx + dz * dz > torsoRadius * torsoRadius) continue;
                sx += p.x;
                sz += p.z;
                nTorso++;
            }
            float shellConfidence = 0;
            float elongation = 0;
            Vector2 axisNormal = Vector2.zero; // perpendicular to the shoulder axis, sign open
            if (nTorso >= minTorsoPoints)
            {
                double mx = sx / nTorso, mz = sz / nTorso;
                double cxx = 0, cxz = 0, czz = 0;
                for (int i = 0; i < n; i++)
                {
                    cwipc.point p = points[i];
                    if (p.y < torsoLow || p.y > torsoHigh) continue;
                    float dx = p.x - center.x, dz = p.z - center.y;
                    if (dx * dx + dz * dz > torsoRadius * torsoRadius) continue;
                    double ex = p.x - mx, ez = p.z - mz;
                    cxx += ex * ex;
                    cxz += ex * ez;
                    czz += ez * ez;
                }
                cxx /= nTorso; cxz /= nTorso; czz /= nTorso;
                // Eigenvalues of the symmetric 2x2 covariance matrix.
                double tr = cxx + czz;
                double disc = System.Math.Sqrt((cxx - czz) * (cxx - czz) / 4 + cxz * cxz);
                double l1 = tr / 2 + disc;
                double l2 = tr / 2 - disc;
                // Main (shoulder) axis: angle of the eigenvector of l1.
                double angle = 0.5 * System.Math.Atan2(2 * cxz, cxx - czz);
                Vector2 axis = new Vector2((float)System.Math.Cos(angle), (float)System.Math.Sin(angle));
                axisNormal = new Vector2(-axis.y, axis.x);
                elongation = l2 > 1e-12 ? (float)System.Math.Sqrt(l1 / l2) : float.PositiveInfinity;
                shellConfidence = Mathf.InverseLerp(elongationZeroConfidence, elongationFullConfidence, elongation);
            }
            //
            // Arm points: their mean direction from the head centroid.
            //
            float armHigh = topY - armSlabTop;
            float armLow = topY - armSlabBottom;
            Vector2 armSum = Vector2.zero;
            int nArm = 0;
            for (int i = 0; i < n; i++)
            {
                cwipc.point p = points[i];
                if (p.y < armLow || p.y > armHigh) continue;
                Vector2 d = new Vector2(p.x - center.x, p.z - center.y);
                float dist = d.magnitude;
                if (dist < armMinDistance || dist > armMaxDistance) continue;
                armSum += d / dist;
                nArm++;
            }
            Vector2 armDirection = nArm >= minArmPoints ? armSum.normalized : Vector2.zero;
            //
            // Arms-forward check, along the forward candidate: the torso normal signed towards the arms,
            // or the arm direction itself without a usable shoulder axis.
            //
            bool useShell = shellConfidence >= shellUsableConfidence;
            Vector2 candidate = Vector2.zero;
            if (armDirection != Vector2.zero)
            {
                candidate = useShell ? (Vector2.Dot(axisNormal, armDirection) >= 0 ? axisNormal : -axisNormal) : armDirection;
            }
            int nFront = 0, nLeft = 0, nRight = 0;
            Vector2 frontSum = Vector2.zero;
            if (candidate != Vector2.zero)
            {
                for (int i = 0; i < n; i++)
                {
                    cwipc.point p = points[i];
                    if (p.y < armLow || p.y > armHigh) continue;
                    Vector2 d = new Vector2(p.x - center.x, p.z - center.y);
                    float dist = d.magnitude;
                    if (dist < armMinDistance || dist > armMaxDistance) continue;
                    float along = Vector2.Dot(d, candidate);
                    if (along < armFrontDistance) continue;
                    nFront++;
                    frontSum += d / dist;
                    float lateral = d.x * candidate.y - d.y * candidate.x;
                    if (lateral > armSideOffset) nLeft++;
                    else if (lateral < -armSideOffset) nRight++;
                }
            }
            float frontFraction = nArm > 0 ? (float)nFront / nArm : 0;
            bool bothSides = nLeft >= minArmPointsPerSide && nRight >= minArmPointsPerSide;
            string method;
            Vector2 forward = Vector2.zero;
            float forwardConfidence = 0;
            if (armDirection == Vector2.zero)
            {
                method = "no_arms";
            }
            else if (nFront >= minArmPoints && frontFraction >= minFrontFraction && bothSides)
            {
                float armsConfidence = Mathf.InverseLerp(minArmPoints, 2 * minArmPoints, nFront);
                if (useShell)
                {
                    method = "arms_forward";
                    forward = candidate;
                    forwardConfidence = shellConfidence * armsConfidence;
                }
                else
                {
                    method = "arms_forward_no_shell";
                    forward = frontSum.normalized;
                    forwardConfidence = armsOnlyFactor * armsConfidence;
                }
            }
            else
            {
                method = "arms_not_forward";
            }
            string diagnostics = head.diagnostics + string.Format(CultureInfo.InvariantCulture,
                ", forward_method={0}, torso_points={1}, elongation={2:F2}, shell_confidence={3:F2}, arm_points={4}, front_arm_points={5}, front_fraction={6:F2}, arm_points_left={7}, arm_points_right={8}",
                method, nTorso, elongation, shellConfidence, nArm, nFront, frontFraction, nLeft, nRight);
            return new DetectedBody
            {
                head = head,
                // cwipc is right-handed, Unity left-handed: mirror X, like HeadDetection.
                forward = new Vector3(-forward.x, 0, forward.y),
                forwardConfidence = forwardConfidence,
                armDirection = new Vector3(-armDirection.x, 0, armDirection.y),
                armsOnBothSides = bothSides,
                diagnostics = diagnostics,
            };
        }

        /// <summary>
        /// What the user should do to get into the pose Detect() needs (standing, both arms stretched
        /// forward) facing desiredForward: a horizontal direction in the same coordinates as body (for one
        /// camera, usually towards the camera). Left and right are the user's own.
        /// </summary>
        public static PoseGuidance Guidance(DetectedBody? body, Vector3 desiredForward)
        {
            if (body == null) return PoseGuidance.NoBody;
            DetectedBody b = body.Value;
            desiredForward.y = 0;
            if (b.forwardConfidence > 0)
            {
                float angle = Vector3.SignedAngle(desiredForward, b.forward, Vector3.up);
                if (Mathf.Abs(angle) <= guidanceTolerance) return PoseGuidance.Ok;
                // Unity: a positive angle around up is clockwise seen from above, so the user is turned
                // to their right and should turn left.
                return angle > 0 ? PoseGuidance.TurnLeft : PoseGuidance.TurnRight;
            }
            if (b.armDirection == Vector3.zero) return PoseGuidance.ArmsForward;
            float armAngle = Vector3.SignedAngle(desiredForward, b.armDirection, Vector3.up);
            if (Mathf.Abs(armAngle) > guidanceTurnedArms) return armAngle > 0 ? PoseGuidance.TurnLeft : PoseGuidance.TurnRight;
            return PoseGuidance.BothArms;
        }

        /// <summary>
        /// Detect head and forward in a cwipc point cloud, voxelized first like HeadDetection.Detect().
        /// Copies the points; doesn't free pc.
        /// </summary>
        public static DetectedBody? Detect(cwipc.pointcloud pc, bool octreeVoxelization = false)
        {
            return HeadDetection.WithVoxelizedPoints<DetectedBody>(pc, octreeVoxelization, (points, nOriginal) =>
            {
                DetectedBody? rv = Detect(points, pc.timestamp());
                if (rv == null) return null;
                DetectedBody b = rv.Value;
                string extra = string.Format(CultureInfo.InvariantCulture, ", original_points={0}", nOriginal);
                b.head.diagnostics += extra;
                b.diagnostics += extra;
                return b;
            });
        }
    }
}
