using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// The state of one fact the computer has about the participant during a reset view (#110).
    /// Terms as in the #110 design comment "the reset view as discovery and guidance" of 2026-12-11.
    /// </summary>
    public enum FactState
    {
        /// <summary>Not (yet) seen to hold during this reset view.</summary>
        Unknown,
        /// <summary>Holds, and was confirmed recently.</summary>
        Known,
        /// <summary>Held, but hasn't been confirmed for a while. Not a reason to go back to discovery.</summary>
        Stale,
        /// <summary>Held, but newer observations say it doesn't any more. This is what sends the reset view back to discovery.</summary>
        Contradicted,
    }

    /// <summary>
    /// One fact: whether it holds, and when that was last confirmed.
    /// </summary>
    public struct Fact
    {
        public FactState state;
        /// <summary>Time.time of the last confirmation; meaningless while Unknown.</summary>
        public float lastConfirmedTime;

        /// <summary>Known or Stale: the fact held at some point and nothing contradicted it.</summary>
        public bool HeldAtSomePoint => state == FactState.Known || state == FactState.Stale;

        public void Confirm(float now)
        {
            state = FactState.Known;
            lastConfirmedTime = now;
        }

        public void Contradict()
        {
            state = FactState.Contradicted;
        }

        public void Forget()
        {
            state = FactState.Unknown;
        }

        /// <summary>Known becomes Stale when it hasn't been confirmed for staleAfterSeconds.</summary>
        public void UpdateStaleness(float now, float staleAfterSeconds)
        {
            if (state == FactState.Known && now - lastConfirmedTime > staleAfterSeconds)
            {
                state = FactState.Stale;
            }
        }

        public override string ToString() => state.ToString();
    }

    /// <summary>
    /// What the computer knows about the participant during a reset view (#110): the facts, plus the
    /// derived values guidance needs. Filled in by PointCloudResetView, read by ResetViewRules and by
    /// whatever presents the reset view to the participant.
    ///
    /// All positions and directions are in capture coordinates (the point cloud's own coordinates,
    /// in the samples the local coordinates of the PointCloudRenderer's transform).
    /// </summary>
    public class ResetViewKnowledge
    {
        /// <summary>The HMD is tracked.</summary>
        public Fact hmdTracked;
        /// <summary>The participant's head is detected in the point cloud.</summary>
        public Fact participantSeenInCapture;
        /// <summary>The arms-forward pose is detected, so the body's forward direction is known (#113).</summary>
        public Fact bodyForwardDetected;
        /// <summary>The fit between capture coordinates and player space is agreed (#112). Doesn't go stale (it is a
        /// relation between two coordinate systems, not an observation of the participant); can be contradicted.</summary>
        public Fact calibrationFitAgreed;
        /// <summary>The participant (the HMD) is standing still. Forgotten as soon as they move.</summary>
        public Fact participantStandingStill;
        /// <summary>Time.time at which the participant started standing still; meaningless while not standing still.</summary>

        /// <summary>Where the participant (the HMD) is. Valid only while the fit is usable.</summary>
        public Vector3 participantPositionInCapture;
        /// <summary>Which way the participant faces, horizontal: the body forward if recently detected, else the HMD's. Valid only while the fit is usable.</summary>
        public Vector3 participantFacingInCapture;
        /// <summary>Horizontal distance from the participant to the target. Valid only while the fit is usable.</summary>
        public float horizontalDistanceToTargetMetres;
        /// <summary>Angle between where the participant faces and the direction to the primary camera, 0..180. Valid only while the fit is usable.</summary>
        public float facingErrorDegrees;

        /// <summary>The fit can be used for guidance: agreed now, or agreed earlier and not contradicted since.</summary>
        public bool CalibrationFitUsable => calibrationFitAgreed.HeldAtSomePoint;

        /// <summary>Closest horizontal distance to the target so far (for "no progress"; ResetViewRules.UpdateProgress).</summary>
        public float closestDistanceToTargetMetres = float.PositiveInfinity;
        /// <summary>When the participant last got closer to the target.</summary>
        public float lastProgressTime;
        /// <summary>No progress close to the target: close enough counts as at the target.</summary>
        public bool closeEnoughAccepted;

        /// <summary>The arms hang down beside the body (from HMD and controllers, ArmsPose).</summary>
        public Fact armsLowered;
        /// <summary>Since when armsLowered has been Known.</summary>
        public float armsLoweredSinceTime;
        /// <summary>Samples the fit took in during the current confirmation stage: the participant held the arms forward at the target.</summary>
        public int samplesDuringConfirmation;

        /// <summary>Forget everything about the participant. The fit is not forgotten (it doesn't depend on the reset view).</summary>
        public void ForgetParticipant()
        {
            hmdTracked.Forget();
            participantSeenInCapture.Forget();
            bodyForwardDetected.Forget();
            participantStandingStill.Forget();
            armsLowered.Forget();
            samplesDuringConfirmation = 0;
            closestDistanceToTargetMetres = float.PositiveInfinity;
            lastProgressTime = 0;
            closeEnoughAccepted = false;
        }

        public void UpdateStaleness(float now, float staleAfterSeconds)
        {
            hmdTracked.UpdateStaleness(now, staleAfterSeconds);
            participantSeenInCapture.UpdateStaleness(now, staleAfterSeconds);
            bodyForwardDetected.UpdateStaleness(now, staleAfterSeconds);
            armsLowered.UpdateStaleness(now, staleAfterSeconds);
        }
    }
}
