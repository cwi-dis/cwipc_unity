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
        /// <summary>Way out: the participant stood still for a while during guidance.</summary>
        WayOutStoodStill,
        /// <summary>Way out: the participant said "this is as good as I can do".</summary>
        WayOutParticipantAccepted,
        /// <summary>The computer gave up (no progress for a long time). There may be no fit.</summary>
        ComputerGaveUp,
        /// <summary>The participant gave up. There may be no fit.</summary>
        ParticipantGaveUp,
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
        WalkToTarget,
        TurnTowardsCamera,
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
        [Tooltip("Facing the camera (one camera only) when off by less than this")]
        public float facingToleranceDegrees = 20f;
        // To revisit (Jack, 2026-12-11): in the old calibration (ViewAdjust) "stand still for 5 seconds" was already
        // excruciatingly difficult for participants. Both this way out and ending as soon as GoodEnough is reached
        // (no hold time) need another look once we have live experience.
        [Tooltip("Way out: standing still this long during guidance ends the reset view")]
        public float wayOutAfterStandingStillSeconds = 10f;
        [Tooltip("The computer gives up after this long")]
        public float giveUpAfterSeconds = 120f;

        [Header("Confirmation: arms lowered")]
        [Tooltip("Both hands at least this far below the HMD")]
        public float armsLoweredMinDropMetres = 0.5f;
        [Tooltip("The plane through HMD and both hands at most this far from vertical")]
        public float armsLoweredMaxPlaneTiltDegrees = 25f;
        [Tooltip("Hands closer together than this give no plane: no decision")]
        public float armsLoweredMinHandDistanceMetres = 0.15f;
        [Tooltip("The arms have to stay lowered this long to confirm")]
        public float confirmArmsLoweredSeconds = 1f;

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

        bool IsAtTarget(ResetViewKnowledge k) => k.horizontalDistanceToTargetMetres <= targetToleranceMetres;

        bool IsFacingRightWay(ResetViewKnowledge k, CaptureSetup s) =>
            s.cameraCount != 1 || k.facingErrorDegrees <= facingToleranceDegrees;

        /// <summary>
        /// The stage, from the knowledge. Stale facts count as known here: losing sight of the participant
        /// doesn't change the stage, it only makes the instruction "waiting".
        /// </summary>
        public ResetViewStage Stage(ResetViewKnowledge k, CaptureSetup s)
        {
            if (k.hmdTracked.state == FactState.Unknown) return ResetViewStage.HmdNotTracked;
            if (!k.CalibrationFitUsable)
            {
                if (!k.participantSeenInCapture.HeldAtSomePoint) return ResetViewStage.ParticipantNotSeen;
                return ResetViewStage.SeenButNotCalibrated;
            }
            if (IsGoodEnough(k, s)) return ResetViewStage.GoodEnough;
            if (IsAtTarget(k) && !IsFacingRightWay(k, s)) return ResetViewStage.AtTargetFacingWrongWay;
            return ResetViewStage.CalibratedButNotAtTarget;
        }

        /// <summary>What the stage asks of the participant, marked "waiting" if a fact the stage depends on has gone stale.</summary>
        public Instruction InstructionFor(ResetViewStage stage, ResetViewKnowledge k)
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
                    instruction = new Instruction(InstructionKind.HelpComputerLearn, InstructionId.StandStillWithArmsForward);
                    needsSeen = true;
                    break;
                case ResetViewStage.CalibratedButNotAtTarget:
                    instruction = new Instruction(InstructionKind.MoveParticipant, InstructionId.WalkToTarget);
                    break;
                case ResetViewStage.AtTargetFacingWrongWay:
                    instruction = new Instruction(InstructionKind.MoveParticipant, InstructionId.TurnTowardsCamera);
                    break;
                case ResetViewStage.GoodEnough:
                    instruction = new Instruction(InstructionKind.ParticipantConfirms, InstructionId.CheckHandsThenLowerArms);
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
        /// The "good enough" criterion of #110. For now: at the target, and with one camera facing it.
        /// The tile balance with several cameras comes later.
        /// </summary>
        public virtual bool IsGoodEnough(ResetViewKnowledge k, CaptureSetup s)
        {
            return k.CalibrationFitUsable && IsAtTarget(k) && IsFacingRightWay(k, s);
        }

        /// <summary>
        /// The participant confirmed: in the confirmation stage they first had their arms not lowered (to look at their
        /// hands), then lowered them and kept them down long enough. Raising first matters: participants usually
        /// arrive with their arms down, and that shouldn't count as a confirmation.
        /// </summary>
        public virtual bool IsConfirmed(ResetViewKnowledge k, float now)
        {
            return k.armsRaisedDuringConfirmation &&
                k.armsLowered.state == FactState.Known &&
                now - k.armsLoweredSinceTime >= confirmArmsLoweredSeconds;
        }

        /// <summary>Way out: in guidance, the participant has been standing still long enough.</summary>
        public virtual bool IsWayOutStoodStill(ResetViewStage stage, ResetViewKnowledge k, float now)
        {
            return PhaseOf(stage) == ResetViewPhase.Guidance &&
                k.participantStandingStill.state == FactState.Known &&
                now - k.participantStandingStillSinceTime >= wayOutAfterStandingStillSeconds;
        }

        /// <summary>When the computer gives up. For now simply after a fixed time.</summary>
        public virtual bool ShouldGiveUp(ResetViewKnowledge k, float resetViewBeginTime, float now)
        {
            return now - resetViewBeginTime >= giveUpAfterSeconds;
        }
    }
}
