using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// ResetViewRules and Fact (#110): the stage, the instruction and the endings from hand-made knowledge.
    /// </summary>
    public class ResetViewRulesTests
    {
        const float Now = 100f;
        static readonly CaptureSetup FourCameras = new CaptureSetup { cameraCount = 4 };
        static readonly CaptureSetup OneCamera = new CaptureSetup
        {
            cameraCount = 1,
            targetPositionInCapture = Vector3.zero,
            primaryCameraPositionInCapture = new Vector3(0, 1.5f, 2f),
        };

        static ResetViewKnowledge Knowledge(bool hmd = true, bool seen = false, bool fit = false,
            float distanceMetres = 1f, float facingErrorDegrees = 0f)
        {
            var k = new ResetViewKnowledge();
            if (hmd) k.hmdTracked.Confirm(Now);
            if (seen) k.participantSeenInCapture.Confirm(Now);
            if (fit) k.calibrationFitAgreed.Confirm(Now);
            k.horizontalDistanceToTargetMetres = distanceMetres;
            k.facingErrorDegrees = facingErrorDegrees;
            return k;
        }

        [Test]
        public void FactGoesStaleWhenNotConfirmed()
        {
            var f = new Fact();
            Assert.AreEqual(FactState.Unknown, f.state);
            f.Confirm(10);
            f.UpdateStaleness(10.5f, 1f);
            Assert.AreEqual(FactState.Known, f.state);
            f.UpdateStaleness(11.5f, 1f);
            Assert.AreEqual(FactState.Stale, f.state);
            Assert.IsTrue(f.HeldAtSomePoint);
            f.Confirm(12);
            Assert.AreEqual(FactState.Known, f.state);
        }

        [Test]
        public void DiscoveryStagesInOrder()
        {
            var rules = new ResetViewRules();
            Assert.AreEqual(ResetViewStage.HmdNotTracked, rules.Stage(Knowledge(hmd: false), FourCameras));
            Assert.AreEqual(ResetViewStage.ParticipantNotSeen, rules.Stage(Knowledge(), FourCameras));
            Assert.AreEqual(ResetViewStage.SeenButNotCalibrated, rules.Stage(Knowledge(seen: true), FourCameras));
            Assert.AreEqual(ResetViewPhase.Discovery, ResetViewRules.PhaseOf(ResetViewStage.SeenButNotCalibrated));
        }

        [Test]
        public void FitStartsGuidanceEvenWhenNotSeen()
        {
            // A fit from before the reset view (or a stored one) is enough for guidance.
            var rules = new ResetViewRules();
            ResetViewStage stage = rules.Stage(Knowledge(fit: true), FourCameras);
            Assert.AreEqual(ResetViewStage.CalibratedButNotAtTarget, stage);
            Assert.AreEqual(ResetViewPhase.Guidance, ResetViewRules.PhaseOf(stage));
        }

        [Test]
        public void SeveralCamerasDontCareAboutFacing()
        {
            var rules = new ResetViewRules();
            var k = Knowledge(seen: true, fit: true, distanceMetres: 0.05f, facingErrorDegrees: 170f);
            Assert.AreEqual(ResetViewStage.GoodEnough, rules.Stage(k, FourCameras));
        }

        [Test]
        public void OneCameraNeedsFacingIt()
        {
            var rules = new ResetViewRules();
            var k = Knowledge(seen: true, fit: true, distanceMetres: 0.05f, facingErrorDegrees: 90f);
            Assert.AreEqual(ResetViewStage.AtTargetFacingWrongWay, rules.Stage(k, OneCamera));
            Assert.AreEqual(InstructionId.TurnTowardsCamera, rules.InstructionFor(ResetViewStage.AtTargetFacingWrongWay, k).id);
            k.facingErrorDegrees = 10f;
            Assert.AreEqual(ResetViewStage.GoodEnough, rules.Stage(k, OneCamera));
        }

        [Test]
        public void ContradictedFitGoesBackToDiscovery()
        {
            var rules = new ResetViewRules();
            var k = Knowledge(seen: true, fit: true);
            k.calibrationFitAgreed.Contradict();
            Assert.AreEqual(ResetViewStage.SeenButNotCalibrated, rules.Stage(k, FourCameras));
        }

        [Test]
        public void StaleFactsMeanWaitingNotAnotherStage()
        {
            var rules = new ResetViewRules();
            // Discovery: the participant was seen, then not any more.
            var k = Knowledge(seen: true);
            k.participantSeenInCapture.UpdateStaleness(Now + 5, rules.factStaleAfterSeconds);
            ResetViewStage stage = rules.Stage(k, FourCameras);
            Assert.AreEqual(ResetViewStage.SeenButNotCalibrated, stage);
            Instruction instruction = rules.InstructionFor(stage, k);
            Assert.AreEqual(InstructionId.StandStillWithArmsForward, instruction.id);
            Assert.IsTrue(instruction.waiting);
            Assert.AreEqual(InstructionKind.HelpComputerLearn, instruction.kind);
        }

        [Test]
        public void NotSeenDoesntMatterDuringGuidance()
        {
            // During guidance the position comes from the HMD and the fit: walking out of the cameras' view is fine.
            var rules = new ResetViewRules();
            var k = Knowledge(seen: true, fit: true);
            k.participantSeenInCapture.UpdateStaleness(Now + 5, rules.factStaleAfterSeconds);
            ResetViewStage stage = rules.Stage(k, FourCameras);
            Assert.AreEqual(ResetViewStage.CalibratedButNotAtTarget, stage);
            Instruction instruction = rules.InstructionFor(stage, k);
            Assert.AreEqual(InstructionId.WalkToTarget, instruction.id);
            Assert.IsFalse(instruction.waiting);
        }

        [Test]
        public void LostHmdTrackingMeansWaitingDuringGuidance()
        {
            var rules = new ResetViewRules();
            var k = Knowledge(seen: true, fit: true);
            k.hmdTracked.UpdateStaleness(Now + 5, rules.factStaleAfterSeconds);
            ResetViewStage stage = rules.Stage(k, FourCameras);
            Assert.AreEqual(ResetViewStage.CalibratedButNotAtTarget, stage);
            Instruction waitingInstruction = rules.InstructionFor(stage, k);
            Assert.AreEqual(InstructionId.WalkToTarget, waitingInstruction.id);
            Assert.IsTrue(waitingInstruction.waiting);
        }

        [Test]
        public void NoProgressCloseToTheTargetAcceptsCloseEnough()
        {
            var rules = new ResetViewRules { progressMetres = 0.05f, noProgressSeconds = 15f, closeEnoughMetres = 0.5f };
            var k = Knowledge(fit: true, distanceMetres: 0.4f);
            rules.UpdateProgress(k, 100f);
            // Shuffling a little without getting 5 cm closer isn't progress.
            k.horizontalDistanceToTargetMetres = 0.37f;
            rules.UpdateProgress(k, 110f);
            Assert.IsFalse(rules.ShouldAcceptCloseEnough(ResetViewStage.CalibratedButNotAtTarget, k, 114f));
            Assert.IsTrue(rules.ShouldAcceptCloseEnough(ResetViewStage.CalibratedButNotAtTarget, k, 115f));
            // Not in other stages.
            Assert.IsFalse(rules.ShouldAcceptCloseEnough(ResetViewStage.AtTargetFacingWrongWay, k, 115f));
            // Accepted: close enough is at the target, so on to the confirmation, ending "close enough".
            k.closeEnoughAccepted = true;
            Assert.AreEqual(ResetViewStage.GoodEnough, rules.Stage(k, FourCameras, ResetViewStage.CalibratedButNotAtTarget));
            Assert.AreEqual(ResetViewEnding.ReachedCloseEnough, rules.ConfirmedEnding(k));
            k.horizontalDistanceToTargetMetres = 0.1f;
            Assert.AreEqual(ResetViewEnding.ReachedGoodEnough, rules.ConfirmedEnding(k));
        }

        [Test]
        public void ProgressOrFarAwayIsNotCloseEnough()
        {
            var rules = new ResetViewRules { progressMetres = 0.05f, noProgressSeconds = 15f, closeEnoughMetres = 0.5f };
            var k = Knowledge(fit: true, distanceMetres: 0.45f);
            rules.UpdateProgress(k, 100f);
            k.horizontalDistanceToTargetMetres = 0.35f;
            rules.UpdateProgress(k, 110f);
            Assert.IsFalse(rules.ShouldAcceptCloseEnough(ResetViewStage.CalibratedButNotAtTarget, k, 120f));
            Assert.IsTrue(rules.ShouldAcceptCloseEnough(ResetViewStage.CalibratedButNotAtTarget, k, 125f));
            // Far from the target: never.
            var far = Knowledge(fit: true, distanceMetres: 1.2f);
            rules.UpdateProgress(far, 100f);
            Assert.IsFalse(rules.ShouldAcceptCloseEnough(ResetViewStage.CalibratedButNotAtTarget, far, 200f));
            // Walking away after acceptance withdraws it.
            k.closeEnoughAccepted = true;
            k.horizontalDistanceToTargetMetres = 0.8f;
            rules.UpdateProgress(k, 130f);
            Assert.IsFalse(k.closeEnoughAccepted);
        }

        [Test]
        public void ComputerGivesUpAfterTime()
        {
            var rules = new ResetViewRules();
            var k = Knowledge();
            Assert.IsFalse(rules.ShouldGiveUp(k, Now, Now + rules.giveUpAfterSeconds - 1));
            Assert.IsTrue(rules.ShouldGiveUp(k, Now, Now + rules.giveUpAfterSeconds));
        }

        [Test]
        public void GoodEnoughIsConfirmation()
        {
            Assert.AreEqual(ResetViewPhase.Confirmation, ResetViewRules.PhaseOf(ResetViewStage.GoodEnough));
            var rules = new ResetViewRules();
            Instruction i = rules.InstructionFor(ResetViewStage.GoodEnough, Knowledge(fit: true));
            Assert.AreEqual(InstructionKind.ParticipantConfirms, i.kind);
        }

        [Test]
        public void WayOutIsOfferedAfterAWhileInTheSameStage()
        {
            var rules = new ResetViewRules { offerWayOutAfterSeconds = 15f };
            Assert.IsFalse(rules.ShouldOfferWayOut(ResetViewStage.CalibratedButNotAtTarget, 24f, 10f));
            Assert.IsTrue(rules.ShouldOfferWayOut(ResetViewStage.CalibratedButNotAtTarget, 25f, 10f));
            // A new stage is progress: the offer goes away again.
            Assert.IsFalse(rules.ShouldOfferWayOut(ResetViewStage.GoodEnough, 25f, 24.5f));
            // Not without a tracked HMD: nobody would see it.
            Assert.IsFalse(rules.ShouldOfferWayOut(ResetViewStage.HmdNotTracked, 100f, 10f));
        }

        [Test]
        public void ConfirmationFirstAsksForArmsForwardUntilEnoughSamples()
        {
            var rules = new ResetViewRules { confirmMinSamples = 5 };
            var k = Knowledge(fit: true);
            Assert.AreEqual(InstructionId.HoldArmsForwardAtTarget, rules.InstructionFor(ResetViewStage.GoodEnough, k).id);
            k.samplesDuringConfirmation = 4;
            Assert.AreEqual(InstructionId.HoldArmsForwardAtTarget, rules.InstructionFor(ResetViewStage.GoodEnough, k).id);
            k.samplesDuringConfirmation = 5;
            Assert.AreEqual(InstructionId.CheckHandsThenLowerArms, rules.InstructionFor(ResetViewStage.GoodEnough, k).id);
        }

        [Test]
        public void ConfirmationNeedsSamplesFirstThenArmsLoweredLongEnough()
        {
            var rules = new ResetViewRules { confirmArmsLoweredSeconds = 1f, confirmMinSamples = 5 };
            var k = Knowledge(fit: true);
            // Arms down all the time at the target, so no samples: not a confirmation, however long.
            k.armsLowered.Confirm(10f);
            k.armsLoweredSinceTime = 2f;
            Assert.IsFalse(rules.IsConfirmed(k, 10f));
            // Held the arms forward long enough for the samples, then lowered them: only after the hold time.
            k.samplesDuringConfirmation = 5;
            k.armsLoweredSinceTime = 9.5f;
            Assert.IsFalse(rules.IsConfirmed(k, 10f));
            Assert.IsTrue(rules.IsConfirmed(k, 10.6f));
            k.armsLowered.Forget();
            Assert.IsFalse(rules.IsConfirmed(k, 11f));
        }

        [Test]
        public void TargetHasHysteresis()
        {
            var rules = new ResetViewRules { targetToleranceMetres = 0.15f, targetHysteresisMetres = 0.05f };
            var k = Knowledge(fit: true, distanceMetres: 0.17f);
            // Not reached yet at 17 cm, but once there it takes more than 20 cm to leave.
            Assert.AreEqual(ResetViewStage.CalibratedButNotAtTarget, rules.Stage(k, FourCameras, ResetViewStage.CalibratedButNotAtTarget));
            Assert.AreEqual(ResetViewStage.GoodEnough, rules.Stage(k, FourCameras, ResetViewStage.GoodEnough));
            k.horizontalDistanceToTargetMetres = 0.21f;
            Assert.AreEqual(ResetViewStage.CalibratedButNotAtTarget, rules.Stage(k, FourCameras, ResetViewStage.GoodEnough));
        }

        [Test]
        public void FacingHasHysteresis()
        {
            var rules = new ResetViewRules { facingToleranceDegrees = 20f, facingHysteresisDegrees = 10f };
            var k = Knowledge(fit: true, distanceMetres: 0.05f, facingErrorDegrees: 25f);
            Assert.AreEqual(ResetViewStage.AtTargetFacingWrongWay, rules.Stage(k, OneCamera, ResetViewStage.AtTargetFacingWrongWay));
            Assert.AreEqual(ResetViewStage.GoodEnough, rules.Stage(k, OneCamera, ResetViewStage.GoodEnough));
            k.facingErrorDegrees = 31f;
            Assert.AreEqual(ResetViewStage.AtTargetFacingWrongWay, rules.Stage(k, OneCamera, ResetViewStage.GoodEnough));
        }

        [Test]
        public void TurningHintAfterAWhileWithoutForward()
        {
            var rules = new ResetViewRules { turnHintAfterSeconds = 8f };
            var k = Knowledge(seen: true);
            const float stageBegan = 100f;
            Assert.AreEqual(InstructionId.StandStillWithArmsForward,
                rules.InstructionFor(ResetViewStage.SeenButNotCalibrated, k, stageBegan + 7f, stageBegan).id);
            Assert.AreEqual(InstructionId.KeepArmsForwardAndTurnSlowly,
                rules.InstructionFor(ResetViewStage.SeenButNotCalibrated, k, stageBegan + 8f, stageBegan).id);
            // A forward seen recently: back to standing still.
            k.bodyForwardDetected.Confirm(stageBegan + 7.5f);
            Assert.AreEqual(InstructionId.StandStillWithArmsForward,
                rules.InstructionFor(ResetViewStage.SeenButNotCalibrated, k, stageBegan + 9f, stageBegan).id);
        }
    }
}
