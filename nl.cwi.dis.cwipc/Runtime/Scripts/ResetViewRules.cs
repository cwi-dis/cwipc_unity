using System;
using UnityEngine;

namespace Cwipc
{
    /// <summary>The three phases of a reset view (#110), plus Ended.</summary>
    public enum ResetViewPhase
    {
        /// <summary>The participant helps the computer find out where they are and how capture relates to the HMD.</summary>
        Discovery,
        /// <summary>The computer guides the participant to a good enough capture position.</summary>
        Guidance,
        /// <summary>Good enough for the computer: the participant checks the result (hands and controllers
        /// line up) and confirms by lowering their arms (#110 addition of 2026-12-11).</summary>
        Confirmation,
        Ended,
    }

    /// <summary>Where in discovery or guidance a reset view is. Derived from the knowledge, every frame.</summary>
    public enum ResetViewStage
    {
        // Discovery
        HmdNotTracked,
        ParticipantNotSeen,
        SeenButNotCalibrated,
        // Guidance
        CalibratedButNotAtTarget,
        AtTargetFacingWrongWay,
        // Confirmation
        GoodEnough,
    }

    /// <summary>How a reset view ended.</summary>
    public enum ResetViewEnding
    {
        /// <summary>Not ended (yet).</summary>
        None,
        /// <summary>The "good enough" criterion was met, and the participant confirmed it.</summary>
        ReachedGoodEnough,
        /// <summary>Way out: no progress towards the target for a while, close to it; the participant confirmed it
        /// (#110 decision of 2026-12-11, replaces the "stood still" way out).</summary>
        ReachedCloseEnough,
        /// <summary>Way out: the participant said "this is as good as I can do".</summary>
        WayOutParticipantAccepted,
        /// <summary>The computer gave up (no progress for a long time). There may be no fit.</summary>
        ComputerGaveUp,
        /// <summary>The participant gave up. There may be no fit.</summary>
        ParticipantGaveUp,
        /// <summary>No reset view: the quick check found the remembered calibration still right (#119).</summary>
        QuickCheckPassed,
        /// <summary>No reset view: the quick re-fit made a new calibration (#119).</summary>
        QuickRefitDone,
    }

    /// <summary>What kind of thing an instruction asks of the participant.</summary>
    public enum InstructionKind
    {
        /// <summary>Discovery: do something so the computer can learn something.</summary>
        HelpComputerLearn,
        /// <summary>Guidance: go somewhere, or turn.</summary>
        MoveParticipant,
        /// <summary>Confirmation: check the result, and say so.</summary>
        ParticipantConfirms,
        Done,
    }

    /// <summary>What the current stage asks of the participant. The wording is up to the presentation.</summary>
    public enum InstructionId
    {
        PutOnHmd,
        StepIntoCaptureArea,
        StandStillWithArmsForward,
        /// <summary>Arms forward, but no forward detected for a while: probably the back is to the camera.</summary>
        KeepArmsForwardAndTurnSlowly,
        WalkToTarget,
        TurnTowardsCamera,
        /// <summary>Confirmation, first step: arms forward at the target, so the fit gets samples from here.</summary>
        HoldArmsForwardAtTarget,
        /// <summary>Confirmation, second step: enough samples from here; check, and lower the arms if happy.</summary>
        CheckHandsThenLowerArms,
        Done,
    }

    public struct Instruction
    {
        public InstructionKind kind;
        public InstructionId id;
        /// <summary>A fact the stage needs has gone stale: the instruction stays, but the computer is waiting
        /// quietly for the participant to come back into view (or for the HMD to be tracked again). Don't nag.</summary>
        public bool waiting;

        public Instruction(InstructionKind kind, InstructionId id)
        {
            this.kind = kind;
            this.id = id;
            waiting = false;
        }

        public override string ToString() => waiting ? $"{kind}/{id}/waiting" : $"{kind}/{id}";
    }

    /// <summary>The capture setup, as far as the reset view needs it. Capture coordinates.</summary>
    [Serializable]
    public struct CaptureSetup
    {
        [Tooltip("Number of cameras. With one camera the participant has to face it")]
        public int cameraCount;
        [Tooltip("Where the participant should stand (capture coordinates, Y ignored)")]
        public Vector3 targetPositionInCapture;
        [Tooltip("Position of the primary camera (capture coordinates, Y ignored): the one the participant faces with one camera")]
        public Vector3 primaryCameraPositionInCapture;
        [Tooltip("Positions of all enabled cameras (capture coordinates), for showing them in the calibration world")]
        public Vector3[] cameraPositionsInCapture;
        [Tooltip("Viewing directions of all enabled cameras (capture coordinates), same order")]
        public Vector3[] cameraForwardsInCapture;
    }

    /// <summary>
    /// The rules of the reset view (#110): which stage the knowledge puts us in, what to ask of the participant,
    /// when the result is good enough, and when the computer gives up. Pure: no scene, no time of its own, so it
    /// can be tested in EditMode. IsGoodEnough and ShouldGiveUp are separate virtual methods so that the
    /// criterion and the give-up rule can be changed on their own.
    /// </summary>
    [Serializable]
    public class ResetViewRules
    {
        [Tooltip("A fact that isn't confirmed for this long becomes stale")]
        public float factStaleAfterSeconds = 1f;
        [Tooltip("At the target when the horizontal distance to it is less than this")]
        public float targetToleranceMetres = 0.15f;
        [Tooltip("Once at the target, the participant only leaves it beyond targetToleranceMetres plus this (no flipping at the edge)")]
        public float targetHysteresisMetres = 0.05f;
        [Tooltip("Facing the camera (one camera only) when off by less than this")]
        public float facingToleranceDegrees = 20f;
        [Tooltip("Once facing the camera, only facing away beyond facingToleranceDegrees plus this counts")]
        public float facingHysteresisDegrees = 10f;
        [Tooltip("In discovery, without a detected body forward for this long, ask the participant to turn slowly")]
        public float turnHintAfterSeconds = 8f;
        [Header("Way out: no progress")]
        [Tooltip("Getting this much closer to the target counts as progress")]
        public float progressMetres = 0.05f;
        [Tooltip("Without progress for this long, close to the target, close enough is accepted (and confirmed by the participant)")]
        public float noProgressSeconds = 15f;
        [Tooltip("Close enough: within this distance of the target")]
        public float closeEnoughMetres = 0.5f;
        [Tooltip("The computer gives up after this long")]
        public float giveUpAfterSeconds = 120f;
        [Tooltip("The participant is offered a way out (\"Good enough\") after this long in the same stage")]
        public float offerWayOutAfterSeconds = 15f;

        [Header("Confirmation: arms lowered")]
        [Tooltip("Both hands at least this far below the HMD")]
        public float armsLoweredMinDropMetres = 0.5f;
        [Tooltip("The plane through HMD and both hands at most this far from vertical")]
        public float armsLoweredMaxPlaneTiltDegrees = 25f;
        [Tooltip("Hands closer together than this give no plane: no decision")]
        public float armsLoweredMinHandDistanceMetres = 0.15f;
        [Tooltip("The arms have to stay lowered this long to confirm")]
        public float confirmArmsLoweredSeconds = 1f;
        [Tooltip("Samples the fit must take in at the target (arms forward) before lowering the arms counts")]
        public int confirmMinSamples = 5;

        public static ResetViewPhase PhaseOf(ResetViewStage stage)
        {
            switch (stage)
            {
                case ResetViewStage.HmdNotTracked:
                case ResetViewStage.ParticipantNotSeen:
                case ResetViewStage.SeenButNotCalibrated:
                    return ResetViewPhase.Discovery;
                case ResetViewStage.GoodEnough:
                    return ResetViewPhase.Confirmation;
                default:
                    return ResetViewPhase.Guidance;
            }
        }

        public ArmsPoseKind ClassifyArms(Vector3 hmd, Vector3 leftHand, Vector3 rightHand) =>
            ArmsPose.Classify(hmd, leftHand, rightHand, armsLoweredMinDropMetres, armsLoweredMaxPlaneTiltDegrees, armsLoweredMinHandDistanceMetres);

        static bool WasAtTarget(ResetViewStage previous) =>
            previous == ResetViewStage.AtTargetFacingWrongWay || previous == ResetViewStage.GoodEnough;

        /// <summary>At the target, or within closeEnoughMetres once close enough has been accepted.</summary>
        bool IsAtTarget(ResetViewKnowledge k, bool wasAtTarget) =>
            k.horizontalDistanceToTargetMetres <= (k.closeEnoughAccepted ? closeEnoughMetres : targetToleranceMetres) +
                (wasAtTarget ? targetHysteresisMetres : 0);

        bool IsFacingRightWay(ResetViewKnowledge k, CaptureSetup s, bool wasFacingRightWay) =>
            s.cameraCount != 1 || k.facingErrorDegrees <= facingToleranceDegrees + (wasFacingRightWay ? facingHysteresisDegrees : 0);

        /// <summary>
        /// The stage, from the knowledge. Stale facts count as known here: losing sight of the participant
        /// doesn't change the stage, it only makes the instruction "waiting". previousStage gives hysteresis:
        /// leaving the target (or the right facing) takes a little more than reaching it.
        /// </summary>
        public ResetViewStage Stage(ResetViewKnowledge k, CaptureSetup s, ResetViewStage previousStage = ResetViewStage.HmdNotTracked)
        {
            if (k.hmdTracked.state == FactState.Unknown) return ResetViewStage.HmdNotTracked;
            if (!k.CalibrationFitUsable)
            {
                if (!k.participantSeenInCapture.HeldAtSomePoint) return ResetViewStage.ParticipantNotSeen;
                return ResetViewStage.SeenButNotCalibrated;
            }
            bool atTarget = IsAtTarget(k, WasAtTarget(previousStage));
            bool facingRightWay = IsFacingRightWay(k, s, previousStage == ResetViewStage.GoodEnough);
            if (atTarget && facingRightWay && IsGoodEnough(k, s)) return ResetViewStage.GoodEnough;
            if (atTarget && !facingRightWay) return ResetViewStage.AtTargetFacingWrongWay;
            return ResetViewStage.CalibratedButNotAtTarget;
        }

        /// <summary>What the stage asks of the participant, marked "waiting" if a fact the stage depends on has gone stale.
        /// now and stageSinceTime (when the current stage began) are for the turning hint.</summary>
        public Instruction InstructionFor(ResetViewStage stage, ResetViewKnowledge k, float now = 0, float stageSinceTime = 0)
        {
            Instruction instruction;
            bool needsSeen = false;
            switch (stage)
            {
                case ResetViewStage.HmdNotTracked:
                    return new Instruction(InstructionKind.HelpComputerLearn, InstructionId.PutOnHmd);
                case ResetViewStage.ParticipantNotSeen:
                    instruction = new Instruction(InstructionKind.HelpComputerLearn, InstructionId.StepIntoCaptureArea);
                    break;
                case ResetViewStage.SeenButNotCalibrated:
                    instruction = new Instruction(InstructionKind.HelpComputerLearn,
                        ShouldHintTurning(k, now, stageSinceTime) ? InstructionId.KeepArmsForwardAndTurnSlowly : InstructionId.StandStillWithArmsForward);
                    needsSeen = true;
                    break;
                case ResetViewStage.CalibratedButNotAtTarget:
                    instruction = new Instruction(InstructionKind.MoveParticipant, InstructionId.WalkToTarget);
                    break;
                case ResetViewStage.AtTargetFacingWrongWay:
                    instruction = new Instruction(InstructionKind.MoveParticipant, InstructionId.TurnTowardsCamera);
                    break;
                case ResetViewStage.GoodEnough:
                    instruction = new Instruction(InstructionKind.ParticipantConfirms,
                        IsReadyToConfirm(k) ? InstructionId.CheckHandsThenLowerArms : InstructionId.HoldArmsForwardAtTarget);
                    break;
                default:
                    return new Instruction(InstructionKind.Done, InstructionId.Done);
            }
            // Every stage after HmdNotTracked needs the HMD. In guidance the participant's position comes from
            // the HMD and the fit, so not being seen in the point cloud doesn't matter there.
            bool stale = k.hmdTracked.state == FactState.Stale ||
                (needsSeen && k.participantSeenInCapture.state == FactState.Stale);
            instruction.waiting = stale;
            return instruction;
        }

        /// <summary>
        /// The turning hint (#110 addition of 2026-12-11): in "seen, not calibrated", no body forward was detected for
        /// turnHintAfterSeconds (since the stage began, or since the last forward). Probably the participant's back is
        /// to the camera; which way to turn can't be said, the orientation is what isn't known yet.
        /// </summary>
        public bool ShouldHintTurning(ResetViewKnowledge k, float now, float stageSinceTime)
        {
            float lastProgress = Mathf.Max(stageSinceTime, k.bodyForwardDetected.lastConfirmedTime);
            return now - lastProgress >= turnHintAfterSeconds;
        }

        /// <summary>
        /// The "good enough" criterion of #110, beyond being at the target and (with one camera) facing it, which
        /// Stage() checks with hysteresis. For now nothing more than a usable fit. The tile balance with several
        /// cameras comes later.
        /// </summary>
        public virtual bool IsGoodEnough(ResetViewKnowledge k, CaptureSetup s)
        {
            return k.CalibrationFitUsable;
        }

        /// <summary>
        /// Offer the participant a way out (#110 addition of 2026-12-13, Jack's idea): after offerWayOutAfterSeconds in
        /// the same stage, without progress. A new stage counts as progress, so the offer disappears again. Not while
        /// the HMD isn't tracked: nobody can see the offer then.
        /// </summary>
        public bool ShouldOfferWayOut(ResetViewStage stage, float now, float stageSinceTime) =>
            stage != ResetViewStage.HmdNotTracked && now - stageSinceTime >= offerWayOutAfterSeconds;

        /// <summary>
        /// Confirmation, after the first step (#110 addition of 2026-12-12, Jack's procedure): at the target the
        /// participant held the arms forward long enough for the fit to take in confirmMinSamples samples from here.
        /// Samples from a second position correct a fit that agreed on samples from one pose only (seen live: 20 degrees
        /// off), and while the participant keeps the arms forward the fit keeps improving.
        /// </summary>
        public bool IsReadyToConfirm(ResetViewKnowledge k) => k.samplesDuringConfirmation >= confirmMinSamples;

        /// <summary>
        /// The participant confirmed: ready to confirm (arms held forward at the target), then the arms lowered and kept
        /// down long enough. Arms down before that don't count: participants usually arrive with their arms down.
        /// </summary>
        public virtual bool IsConfirmed(ResetViewKnowledge k, float now)
        {
            return IsReadyToConfirm(k) &&
                k.armsLowered.state == FactState.Known &&
                now - k.armsLoweredSinceTime >= confirmArmsLoweredSeconds;
        }

        /// <summary>
        /// Keep track of progress towards the target: the closest distance so far, and when it last got progressMetres
        /// closer. Moving away beyond close enough withdraws an accepted close enough (and starts counting again).
        /// Call every frame while the fit is usable.
        /// </summary>
        public void UpdateProgress(ResetViewKnowledge k, float now)
        {
            float d = k.horizontalDistanceToTargetMetres;
            if (k.closeEnoughAccepted && d > closeEnoughMetres + targetHysteresisMetres)
            {
                k.closeEnoughAccepted = false;
                k.closestDistanceToTargetMetres = d;
                k.lastProgressTime = now;
            }
            if (d < k.closestDistanceToTargetMetres - progressMetres)
            {
                k.closestDistanceToTargetMetres = d;
                k.lastProgressTime = now;
            }
        }

        /// <summary>
        /// Way out "no progress": walking to the target, within closeEnoughMetres, without progress for noProgressSeconds.
        /// The caller then sets closeEnoughAccepted, which makes Stage() treat close enough as at the target, so the
        /// participant goes through the confirmation like for good enough.
        /// </summary>
        public virtual bool ShouldAcceptCloseEnough(ResetViewStage stage, ResetViewKnowledge k, float now)
        {
            return stage == ResetViewStage.CalibratedButNotAtTarget && !k.closeEnoughAccepted &&
                k.horizontalDistanceToTargetMetres <= closeEnoughMetres &&
                now - k.lastProgressTime >= noProgressSeconds;
        }

        /// <summary>The ending, after the participant confirmed: good enough, or (outside the normal tolerance) close enough.</summary>
        public ResetViewEnding ConfirmedEnding(ResetViewKnowledge k) =>
            k.closeEnoughAccepted && k.horizontalDistanceToTargetMetres > targetToleranceMetres + targetHysteresisMetres ?
                ResetViewEnding.ReachedCloseEnough : ResetViewEnding.ReachedGoodEnough;

        /// <summary>The reset view ended with a confirmed result (good enough or close enough).</summary>
        public static bool IsConfirmedEnding(ResetViewEnding ending) =>
            ending == ResetViewEnding.ReachedGoodEnough || ending == ResetViewEnding.ReachedCloseEnough;

        /// <summary>When the computer gives up. For now simply after a fixed time.</summary>
        public virtual bool ShouldGiveUp(ResetViewKnowledge k, float resetViewBeginTime, float now)
        {
            return now - resetViewBeginTime >= giveUpAfterSeconds;
        }
    }
}
