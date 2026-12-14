using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR;
#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif

namespace Cwipc
{
    /// <summary>
    /// The reset view (#110): what happens when the HMD is put on or the re-calibrate command is given.
    /// In discovery the participant helps the computer learn where they are and how capture relates to the HMD;
    /// in guidance the computer guides them to a good enough capture position. Terms as in the #110 design comment
    /// "the reset view as discovery and guidance" of 2026-12-11.
    ///
    /// This component fills in the knowledge every frame (from PointCloudSelfCalibration and the HMD), and uses
    /// ResetViewRules for the stage, the instruction and the ending. It doesn't present anything: a presentation
    /// (#111) reads Stage, Instruction, Knowledge and Ending, or listens to the events.
    ///
    /// Put it next to PointCloudSelfCalibration (in the samples: on PointCloudPipeline).
    /// </summary>
    public class PointCloudResetView : MonoBehaviour
    {
        [Tooltip("The self-calibration component; provides the detections, the fit and whether the HMD is still")]
        public PointCloudSelfCalibration selfCalibration;
        [Tooltip("The HMD camera (Main Camera under the XR Origin's Camera Offset)")]
        public Transform hmd;
        [Tooltip("Read the capture setup (cameras) from the capturer's configuration on this GameObject, when it has one")]
        public bool readCaptureSetupFromCapturer = true;
        [Tooltip("The capture setup: read from the capturer if possible, otherwise as set here")]
        public CaptureSetup captureSetup = new CaptureSetup { cameraCount = 4 };
        [Tooltip("The rules and their tolerances")]
        public ResetViewRules rules = new ResetViewRules();
        [Tooltip("Without an XR head device (desktop, simulator) count the HMD as tracked")]
        public bool assumeHmdTrackedWithoutXrDevice = true;
        [Tooltip("Without tracked controllers, lowering the arms can't be seen: confirmation ends as soon as the fit has its samples from the target")]
        public bool confirmWithoutControllers = true;
        [Tooltip("Begin a reset view at Start (until the triggers are wired)")]
        public bool beginResetViewOnStart = false;
        [Tooltip("Write a stats record when a reset view begins, changes stage or ends")]
        public bool writeStats = true;

        [Header("Quick check and quick re-fit (#119)")]
        [Tooltip("The quick check passes if the point cloud head is at most this far (metres, horizontally, median) from the HMD. Measured: under 0.1 when right, 0.7 and more after a re-centre")]
        public float quickCheckMaxDistance = 0.25f;
        [Tooltip("Head detections the quick check takes before it decides")]
        public int quickCheckDetections = 5;
        [Tooltip("Seconds the quick check waits for its detections; without them (the participant isn't in the capture area) the full reset view starts")]
        public float quickCheckTimeoutSeconds = 5f;
        [Tooltip("Seconds the quick re-fit waits for an agreed fit; then the full reset view starts")]
        public float quickRefitTimeoutSeconds = 20f;

        [Tooltip("Called when a reset view begins")]
        public UnityEvent begun;
        [Tooltip("Called with the new stage when the stage changes")]
        public UnityEvent<ResetViewStage> stageChanged;
        [Tooltip("Called with the ending when a reset view ends")]
        public UnityEvent<ResetViewEnding> ended;

        [Header("Introspection (for debugging)")]
        [SerializeField] bool resetViewRunning;
        [SerializeField] ResetViewStage stage;
        [SerializeField] InstructionId instructionId;
        [SerializeField] ResetViewEnding ending;

        float resetViewBeginTime;
        float stageSinceTime;
        bool captureSetupRead;
        float lastProcessedBodyTime = -1;
        ArmsPoseKind armsPose;
        int confirmationSampleBase;
        bool controllersTracked;

        /// <summary>A reset view is in progress.</summary>
        public bool ResetViewRunning => resetViewRunning;
        public ResetViewKnowledge Knowledge { get; } = new ResetViewKnowledge();
        public ResetViewStage Stage => stage;
        public ResetViewPhase Phase => resetViewRunning ? ResetViewRules.PhaseOf(stage) : ResetViewPhase.Ended;
        public Instruction Instruction { get; private set; }
        /// <summary>How the most recent reset view ended; None while one is running.</summary>
        public ResetViewEnding Ending => ending;
        /// <summary>The HMD pose (world coordinates) when the reset view began. For a last-resort calibration after
        /// giving up (the participant stood in the right place when they put on the HMD); only recorded for now.</summary>
        public Pose HmdPoseAtResetViewBegin { get; private set; }

        /// <summary>What runs instead of a full reset view when there is a calibration (#119; terms as in the decided
        /// comment there).</summary>
        public enum QuickState
        {
            None,
            /// <summary>Quick check (new scene, remembered calibration): compares the point cloud head, with the
            /// calibration, with the HMD. Asks nothing of the participant.</summary>
            Check,
            /// <summary>Quick re-fit: a new fit from scratch, the instruction (arms forward) in the normal scene.</summary>
            Refit,
        }

        [SerializeField] QuickState quickState;
        float quickBeginTime;
        readonly System.Collections.Generic.List<float> quickCheckDistances = new System.Collections.Generic.List<float>();
        bool checkWhenHeadsetWorn;

        /// <summary>A quick check or quick re-fit is in progress (#119).</summary>
        public QuickState Quick => quickState;
        /// <summary>A quick re-fit is in progress: a presentation shows Instruction, without the calibration world.</summary>
        public bool QuickRefitRunning => quickState == QuickState.Refit;

        void Start()
        {
            if (beginResetViewOnStart) BeginResetView();
            // A calibration remembered from the previous scene: check it once the headset is on (and set the view).
            else if (selfCalibration != null && selfCalibration.RestoredCalibration) checkWhenHeadsetWorn = true;
        }

        bool HasAgreedCalibration => selfCalibration != null && selfCalibration.Estimate.HasValue && selfCalibration.Estimate.Value.agreed;

        /// <summary>
        /// The headset was put on (#119): with an agreed calibration a quick re-fit, without one a full reset view.
        /// Always a re-fit, never a check: the runtime re-centres the tracking space when the headset is put on (Quest
        /// via Link, LOCAL_FLOOR: the HMD ends up at the origin facing forward), which turns the old fit around the
        /// participant's head, so a head-only check can't see it. Ignored while a reset view or quick re-fit runs.
        /// </summary>
        public void HeadsetPutOn()
        {
            checkWhenHeadsetWorn = false;
            if (resetViewRunning || quickState == QuickState.Refit) return;
            if (HasAgreedCalibration) BeginQuickRefit();
            else BeginResetView();
        }

        /// <summary>
        /// Quick check of a calibration remembered from an earlier scene (#119): the point cloud head against the HMD.
        /// Passes: the view is set (ended, QuickCheckPassed). Fails: quick re-fit. No head seen: full reset view.
        /// </summary>
        void BeginQuickCheck()
        {
            checkWhenHeadsetWorn = false;
            if (resetViewRunning || quickState != QuickState.None) return;
            if (!HasAgreedCalibration)
            {
                BeginResetView();
                return;
            }
            quickState = QuickState.Check;
            quickBeginTime = Time.time;
            quickCheckDistances.Clear();
            lastProcessedBodyTime = selfCalibration.LastBodyTime;
            WriteQuickStats("quick_check=begin");
        }

        void BeginQuickRefit()
        {
            quickState = QuickState.Refit;
            quickBeginTime = Time.time;
            ending = ResetViewEnding.None;
            selfCalibration.ResetFit();
            Instruction = new Instruction(InstructionKind.HelpComputerLearn, InstructionId.StandStillWithArmsForward);
            instructionId = Instruction.id;
            WriteQuickStats("quick_refit=begin");
        }

        /// <summary>A quick check or quick re-fit ended with a calibration: ended is invoked like for a reset view,
        /// so the view is set (ViewAdjust) the same way.</summary>
        void EndQuick(ResetViewEnding how)
        {
            quickState = QuickState.None;
            ending = how;
            ended.Invoke(how);
        }

        void UpdateQuick(float now)
        {
            if (quickState == QuickState.Check)
            {
                if (selfCalibration.LastBodyTime > lastProcessedBodyTime)
                {
                    lastProcessedBodyTime = selfCalibration.LastBodyTime;
                    if (selfCalibration.TryHeadToHmd(out Vector3 d)) quickCheckDistances.Add(new Vector2(d.x, d.z).magnitude);
                }
                if (quickCheckDistances.Count >= quickCheckDetections)
                {
                    float median = Median(quickCheckDistances);
                    if (median <= quickCheckMaxDistance)
                    {
                        WriteQuickStats($"quick_check=passed, distance_m={Num(median, 3)}");
                        EndQuick(ResetViewEnding.QuickCheckPassed);
                    }
                    else
                    {
                        WriteQuickStats($"quick_check=failed, distance_m={Num(median, 3)}");
                        BeginQuickRefit();
                    }
                }
                else if (now - quickBeginTime > quickCheckTimeoutSeconds)
                {
                    WriteQuickStats($"quick_check=no_head, head_detections={quickCheckDistances.Count}");
                    quickState = QuickState.None;
                    BeginResetView();
                }
            }
            else if (quickState == QuickState.Refit)
            {
                if (HasAgreedCalibration)
                {
                    WriteQuickStats("quick_refit=done");
                    EndQuick(ResetViewEnding.QuickRefitDone);
                }
                else if (now - quickBeginTime > quickRefitTimeoutSeconds)
                {
                    WriteQuickStats("quick_refit=timeout");
                    quickState = QuickState.None;
                    BeginResetView();
                }
            }
        }

        /// <summary>
        /// The seat (#119): the spot where the participant should stand (the target) and the direction they should face
        /// there (towards the primary camera), through the calibration, in world coordinates. ViewAdjust puts the
        /// participant's view there at the XR Origin, facing its forward. False without an agreed calibration.
        /// </summary>
        public bool TrySeatPose(out Vector3 position, out Vector3 forward)
        {
            position = forward = Vector3.zero;
            if (!HasAgreedCalibration || selfCalibration.pointCloudTransform == null) return false;
            // After a quick check in a new scene no reset view has read the capture setup yet.
            TryReadCaptureSetup();
            Transform capture = selfCalibration.pointCloudTransform;
            Vector3 target = captureSetup.targetPositionInCapture;
            target.y = 0;
            Vector3 toCamera = captureSetup.primaryCameraPositionInCapture - target;
            toCamera.y = 0;
            if (toCamera.sqrMagnitude < 1e-6f) return false;
            position = capture.TransformPoint(target);
            forward = capture.TransformDirection(toCamera);
            forward.y = 0;
            if (forward.sqrMagnitude < 1e-6f) return false;
            forward.Normalize();
            return true;
        }

        static float Median(System.Collections.Generic.List<float> values)
        {
            var sorted = new System.Collections.Generic.List<float>(values);
            sorted.Sort();
            int n = sorted.Count;
            return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
        }

        /// <summary>
        /// The headset is on the participant's head. The head device's tracking state includes Velocity exactly while
        /// the headset is on (tested on Quest via Link with OpenXR, cwi-dis/VR2Gather#393); isTracked and userPresence
        /// keep their last value while it is off. Without an XR head device: assumeHmdTrackedWithoutXrDevice.
        /// </summary>
        public bool HeadsetWorn()
        {
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!head.isValid) return assumeHmdTrackedWithoutXrDevice && hmd != null;
            if (!head.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state)) return false;
            return (state & InputTrackingState.Velocity) != 0;
        }

        /// <summary>Begin a (full) reset view. Forgets what was known about the participant, keeps the fit. Ends a
        /// quick check or quick re-fit in progress.</summary>
        public void BeginResetView()
        {
            checkWhenHeadsetWorn = false;
            if (quickState != QuickState.None)
            {
                WriteQuickStats("quick=superseded");
                quickState = QuickState.None;
            }
            float now = Time.time;
            Knowledge.ForgetParticipant();
            lastProcessedBodyTime = selfCalibration != null ? selfCalibration.LastBodyTime : -1;
            resetViewBeginTime = now;
            ending = ResetViewEnding.None;
            resetViewRunning = true;
            if (hmd != null) HmdPoseAtResetViewBegin = new Pose(hmd.position, hmd.rotation);
            UpdateKnowledge(now);
            stage = rules.Stage(Knowledge, captureSetup);
            stageSinceTime = now;
            Instruction = rules.InstructionFor(stage, Knowledge, now, stageSinceTime);
            instructionId = Instruction.id;
            WriteStats("begin");
            begun.Invoke();
            stageChanged.Invoke(stage);
        }

        /// <summary>Way out: the participant says "this is as good as I can do". In guidance and confirmation.</summary>
        public void AcceptCurrentPosition()
        {
            if (resetViewRunning && (Phase == ResetViewPhase.Guidance || Phase == ResetViewPhase.Confirmation))
            {
                EndResetView(ResetViewEnding.WayOutParticipantAccepted);
            }
        }

        /// <summary>
        /// The participant says "good enough" (the way-out button of the calibration world): in guidance and
        /// confirmation that accepts the current position; in discovery, where there is nothing to accept yet, it gives up.
        /// </summary>
        public void ParticipantSaysGoodEnough()
        {
            if (!resetViewRunning) return;
            if (Phase == ResetViewPhase.Guidance || Phase == ResetViewPhase.Confirmation) AcceptCurrentPosition();
            else ParticipantGivesUp();
        }

        /// <summary>The participant is offered a way out: no progress for a while (ResetViewRules.ShouldOfferWayOut).</summary>
        public bool OfferWayOut { get; private set; }

        /// <summary>The participant gives up. Possible at any stage.</summary>
        public void ParticipantGivesUp()
        {
            if (resetViewRunning) EndResetView(ResetViewEnding.ParticipantGaveUp);
        }

        void EndResetView(ResetViewEnding how)
        {
            ending = how;
            resetViewRunning = false;
            OfferWayOut = false;
            WriteStats("end");
            ended.Invoke(how);
        }

        void Update()
        {
            if (checkWhenHeadsetWorn && HeadsetWorn()) BeginQuickCheck();
            if (quickState != QuickState.None)
            {
                UpdateQuick(Time.time);
                return;
            }
            if (!resetViewRunning) return;
            float now = Time.time;
            UpdateKnowledge(now);
            if (Knowledge.CalibrationFitUsable)
            {
                rules.UpdateProgress(Knowledge, now);
                if (rules.ShouldAcceptCloseEnough(stage, Knowledge, now)) Knowledge.closeEnoughAccepted = true;
            }
            ResetViewStage newStage = rules.Stage(Knowledge, captureSetup, stage);
            if (newStage != stage) stageSinceTime = now;
            // Confirmation counts the samples the fit takes in from here (arms forward at the target), anew for every
            // confirmation stage.
            int usedSamples = selfCalibration != null ? selfCalibration.UsedSampleCount : 0;
            if (newStage == ResetViewStage.GoodEnough && stage != ResetViewStage.GoodEnough) confirmationSampleBase = usedSamples;
            Knowledge.samplesDuringConfirmation = newStage == ResetViewStage.GoodEnough ? usedSamples - confirmationSampleBase : 0;
            InstructionId previousInstruction = instructionId;
            Instruction = rules.InstructionFor(newStage, Knowledge, now, stageSinceTime);
            instructionId = Instruction.id;
            if (newStage != stage)
            {
                stage = newStage;
                WriteStats("stage");
                stageChanged.Invoke(stage);
            }
            else if (instructionId != previousInstruction)
            {
                // The instruction can change within a stage (the turning hint).
                WriteStats("instruction");
            }
            bool offer = rules.ShouldOfferWayOut(stage, now, stageSinceTime);
            if (offer && !OfferWayOut) WriteStats("way_out_offered");
            OfferWayOut = offer;
            if (stage == ResetViewStage.GoodEnough &&
                (rules.IsConfirmed(Knowledge, now) ||
                 (confirmWithoutControllers && !controllersTracked && rules.IsReadyToConfirm(Knowledge))))
            {
                EndResetView(rules.ConfirmedEnding(Knowledge));
            }
            else if (rules.ShouldGiveUp(Knowledge, resetViewBeginTime, now)) EndResetView(ResetViewEnding.ComputerGaveUp);
        }

        /// <summary>The capture setup was read from the capturer (rather than set by hand).</summary>
        public bool CaptureSetupFromCapturer => captureSetupRead;

        void TryReadCaptureSetup()
        {
            if (captureSetupRead || !readCaptureSetupFromCapturer) return;
            var provider = GetComponent<IPointCloudPositionProvider>();
            CaptureSetup? setup = CaptureConfig.FromJson(provider?.GetCaptureConfig());
            if (!setup.HasValue) return;
            captureSetup = setup.Value;
            captureSetupRead = true;
#if !VRT_WITHOUT_STATS
            if (writeStats)
            {
                Vector3 c = captureSetup.primaryCameraPositionInCapture;
                Statistics.Output(nameof(PointCloudResetView), $"capture_setup=read, camera_count={captureSetup.cameraCount}, " +
                    $"camera_x={Statistics.Num(c.x, 3)}, camera_y={Statistics.Num(c.y, 3)}, camera_z={Statistics.Num(c.z, 3)}");
            }
#endif
        }

        void UpdateKnowledge(float now)
        {
            TryReadCaptureSetup();
            ResetViewKnowledge k = Knowledge;
            if (IsHmdTracked()) k.hmdTracked.Confirm(now);

            if (selfCalibration != null)
            {
                // A new detection confirms (or not) that the participant is seen and the body forward detected.
                if (selfCalibration.LastBodyTime > lastProcessedBodyTime && selfCalibration.LastBody.HasValue)
                {
                    lastProcessedBodyTime = selfCalibration.LastBodyTime;
                    DetectedBody body = selfCalibration.LastBody.Value;
                    if (body.head.confidence >= selfCalibration.minHeadConfidence) k.participantSeenInCapture.Confirm(now);
                    if (body.forwardConfidence > 0) k.bodyForwardDetected.Confirm(now);
                }
                // The fit: agreed confirms; an agreed fit that stops being agreed is contradicted.
                CalibrationEstimate? estimate = selfCalibration.Estimate;
                if (!estimate.HasValue) k.calibrationFitAgreed.Forget();
                else if (estimate.Value.agreed) k.calibrationFitAgreed.Confirm(now);
                else if (k.calibrationFitAgreed.HeldAtSomePoint) k.calibrationFitAgreed.Contradict();

                if (selfCalibration.HmdStill)
                {
                    k.participantStandingStill.Confirm(now);
                }
                else
                {
                    k.participantStandingStill.Forget();
                }
            }
            armsPose = MeasureArms();
            if (armsPose == ArmsPoseKind.Lowered)
            {
                if (k.armsLowered.state != FactState.Known) k.armsLoweredSinceTime = now;
                k.armsLowered.Confirm(now);
            }
            else if (armsPose == ArmsPoseKind.NotLowered)
            {
                k.armsLowered.Forget();
            }
            k.UpdateStaleness(now, rules.factStaleAfterSeconds);

            if (k.CalibrationFitUsable) UpdateGuidanceValues(k);
        }

        /// <summary>The arms, from the HMD and both controllers (all in tracking space). Unknown if one isn't tracked.</summary>
        ArmsPoseKind MeasureArms()
        {
            controllersTracked = TryTrackedPosition(XRNode.LeftHand, out Vector3 left) &
                TryTrackedPosition(XRNode.RightHand, out Vector3 right);
            if (!controllersTracked || !TryTrackedPosition(XRNode.Head, out Vector3 head)) return ArmsPoseKind.Unknown;
            return rules.ClassifyArms(head, left, right);
        }

        static bool TryTrackedPosition(XRNode node, out Vector3 position)
        {
            position = Vector3.zero;
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid) return false;
            if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) return false;
            return device.TryGetFeatureValue(CommonUsages.devicePosition, out position);
        }

        bool IsHmdTracked()
        {
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!head.isValid) return assumeHmdTrackedWithoutXrDevice && hmd != null;
            return head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
        }

        /// <summary>Where the participant is and which way they face, in capture coordinates, through the fit
        /// (which PointCloudSelfCalibration has put into the transforms).</summary>
        void UpdateGuidanceValues(ResetViewKnowledge k)
        {
            if (hmd == null || selfCalibration == null || selfCalibration.pointCloudTransform == null) return;
            Transform capture = selfCalibration.pointCloudTransform;
            Vector3 position = capture.InverseTransformPoint(hmd.position);
            Vector3 facing;
            if (k.bodyForwardDetected.state == FactState.Known && selfCalibration.LastBody.HasValue)
            {
                facing = selfCalibration.LastBody.Value.forward;
            }
            else
            {
                facing = capture.InverseTransformDirection(hmd.forward);
            }
            facing.y = 0;
            k.participantPositionInCapture = position;
            k.participantFacingInCapture = facing.normalized;

            Vector3 toTarget = captureSetup.targetPositionInCapture - position;
            toTarget.y = 0;
            k.horizontalDistanceToTargetMetres = toTarget.magnitude;

            Vector3 toCamera = captureSetup.primaryCameraPositionInCapture - position;
            toCamera.y = 0;
            k.facingErrorDegrees = Vector3.Angle(facing, toCamera);
        }

        void WriteStats(string reason)
        {
#if !VRT_WITHOUT_STATS
            if (!writeStats) return;
            ResetViewKnowledge k = Knowledge;
            string msg = $"reset_view={reason}, phase={Phase}, stage={stage}, instruction={Instruction.id}, waiting={Instruction.waiting}, ending={ending}, " +
                $"hmd_tracked={k.hmdTracked}, seen={k.participantSeenInCapture}, body_forward={k.bodyForwardDetected}, " +
                $"fit={k.calibrationFitAgreed}, still={k.participantStandingStill}, arms_lowered={k.armsLowered}, confirm_samples={k.samplesDuringConfirmation}, close_enough={k.closeEnoughAccepted}, " +
                $"seconds={Statistics.Num(Time.time - resetViewBeginTime, 1)}";
            if (k.CalibrationFitUsable)
            {
                msg += $", distance_m={Statistics.Num(k.horizontalDistanceToTargetMetres, 3)}, facing_error_deg={Statistics.Num(k.facingErrorDegrees, 1)}";
            }
            Statistics.Output(nameof(PointCloudResetView), msg);
#endif
        }

        void WriteQuickStats(string what)
        {
#if !VRT_WITHOUT_STATS
            if (!writeStats) return;
            Statistics.Output(nameof(PointCloudResetView), $"{what}, seconds={Statistics.Num(Time.time - quickBeginTime, 1)}");
#endif
        }

        static string Num(float value, int decimals)
        {
#if !VRT_WITHOUT_STATS
            return Statistics.Num(value, decimals);
#else
            return value.ToString("F" + decimals, System.Globalization.CultureInfo.InvariantCulture);
#endif
        }
    }
}
