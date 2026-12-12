namespace Cwipc
{
    /// <summary>
    /// What the participant is told during a reset view (#110, #111): the wording of the instructions and the
    /// happiness level the calibration world shows. Presentation only: the rules (ResetViewRules) don't depend on it.
    /// </summary>
    public static class ResetViewWording
    {
        /// <summary>Number of happiness levels: not seen, seen, calibrated, at the target, good enough.</summary>
        public const int HappinessLevels = 5;

        /// <summary>The instruction, in words for the participant.</summary>
        public static string InstructionText(InstructionId id)
        {
            switch (id)
            {
                case InstructionId.PutOnHmd: return "Put on the headset";
                case InstructionId.StepIntoCaptureArea: return "Step in front of the camera";
                case InstructionId.StandStillWithArmsForward: return "Stand still,\nhold both arms forward";
                case InstructionId.KeepArmsForwardAndTurnSlowly: return "Keep your arms forward\nand turn slowly";
                case InstructionId.WalkToTarget: return "Walk to the centre\nof the circles";
                case InstructionId.TurnTowardsCamera: return "Turn towards the camera";
                case InstructionId.HoldArmsForwardAtTarget: return "Hold both arms forward";
                case InstructionId.CheckHandsThenLowerArms:
                    return "Controllers in your\npoint cloud hands?\n<size=32>Yes: lower your arms.\nNo: keep holding them forward.</size>";
                case InstructionId.Done: return "Done!";
                default: return id.ToString();
            }
        }

        /// <summary>The small line shown under an instruction that is waiting (Instruction.waiting).</summary>
        public const string WaitingText = "(waiting for you to come back into view)";

        /// <summary>
        /// How happy the computer is, 0 .. HappinessLevels-1, from the stage (#111 addition of 2026-12-11).
        /// A reset view that ended with ReachedGoodEnough counts as the happiest level.
        /// </summary>
        public static int Happiness(ResetViewStage stage, bool resetViewRunning, ResetViewEnding ending)
        {
            if (!resetViewRunning) return ResetViewRules.IsConfirmedEnding(ending) ? 4 : 0;
            switch (stage)
            {
                case ResetViewStage.HmdNotTracked:
                case ResetViewStage.ParticipantNotSeen:
                    return 0;
                case ResetViewStage.SeenButNotCalibrated:
                    return 1;
                case ResetViewStage.CalibratedButNotAtTarget:
                    return 2;
                case ResetViewStage.AtTargetFacingWrongWay:
                    return 3;
                default:
                    return 4;
            }
        }
    }
}
