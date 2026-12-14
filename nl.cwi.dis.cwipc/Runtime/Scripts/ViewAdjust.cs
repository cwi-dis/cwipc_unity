using Cwipc;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR;

using UnityEngine.XR.Interaction.Toolkit.Inputs;

public class ViewAdjust : UnityEngine.XR.Interaction.Toolkit.Locomotion.LocomotionProvider
{
    

    [Tooltip("The object of which the height is adjusted, and that resetting origin will modify")]
    [SerializeField] GameObject cameraOffset;

    [Tooltip("Toplevel object of this player, usually the XROrigin, for resetting origin")]
    [SerializeField] GameObject player;

    [Tooltip("Point cloud pipeline GameObject, for the old point cloud alignment. Deprecated: use pointCloudResetView (cwi-dis/cwipc_unity#116)")]
    [SerializeField] GameObject pointCloudGO;

    [Tooltip("GameObject that follows center of gravity of the captured pointcloud")]
    [SerializeField] Transform pointCloudCenterOfGravityIndicator;

    [Tooltip("Camera used for determining zero position and orientation, for resetting origin")]
    [SerializeField] Camera playerCamera;

    [Tooltip("Teleport to 0,0,0 before adjustment")] [SerializeField]
    private bool teleportToOrigin = false;
    
    [Tooltip("Adjust camera continually during adjustment. May induce motion sickness")]
    [SerializeField] bool adjustCameraContinuous = true;
    
    [Tooltip("How much the camera should be moved forward after adjustment")]
    [SerializeField] float cameraFudgeFactor;

    [Tooltip("How many meters forward the center of gravity of the point cloud should be moved for single camera capturers")]
    [SerializeField] float singleCameraExtraFudgeFactor = 0.05f;

    [Tooltip("Multiplication factor for height adjustment")]
    [SerializeField] float heightFactor = 1;

    [Tooltip("Callback done after view has been adjusted")]
    public UnityEvent viewAdjusted;

    [Tooltip("Reset view with a self point cloud (cwi-dis/cwipc_unity#110). If set and active, a reset view is handed to it " +
        "instead of the old point cloud alignment; wire its 'ended' event to PointCloudResetViewEnded")]
    [SerializeField] PointCloudResetView pointCloudResetView;

    [Tooltip("The Input System Action that will be used to change view height. Must be a Value Vector2 Control of which y is used.")]
    [SerializeField] InputActionProperty m_ViewHeightAction;

    [Tooltip("The Input System Action that will be used to reset view origin.")]
    [SerializeField] InputActionProperty m_resetOriginAction;

    [Tooltip("Start a reset view when the headset is put on (detected from the head device's tracking state)")]
    [SerializeField] bool resetViewWhenHeadsetPutOn = true;


    [Tooltip("Position indicator, visible while adjusting position")]
    [SerializeField] GameObject positionIndicator;

    [Tooltip("Best forward direction indicator, visible while adjusting position")]
    [SerializeField] GameObject forwardIndicator;

    [Tooltip("Forward indicator instructions")]
    [SerializeField] UnityEngine.UI.Text forwardIndicatorInstructions;
    
    [Tooltip("Floor instructions")]
    [SerializeField] UnityEngine.UI.Text floorInstructions;

    [Tooltip("Forward indicator countdown")]
    [SerializeField] UnityEngine.UI.Text forwardIndicatorCountdown;

    [Tooltip("How many seconds is the position indicator visible?")]
    [SerializeField] float positionIndicatorDuration = 5f;

    [SerializeField] bool ViewAdjustInProgress = false;
    [SerializeField] bool ViewAdjustDone = false;

    float positionIndicatorInvisibleAfter = 0;

    [Tooltip("Debug output")]
    [SerializeField] bool debug = false;

    bool warnedAboutOldAlignment = false;

    // Start is called before the first frame update
    void Start()
    {
        optionalHideIndicators();
    }

    private void optionalHideIndicators()
    {
        if (positionIndicator != null && positionIndicator.activeSelf && Time.time > positionIndicatorInvisibleAfter) positionIndicator.SetActive(false);
        if (forwardIndicator != null && forwardIndicator.activeSelf && Time.time > positionIndicatorInvisibleAfter) forwardIndicator.SetActive(false);
    }

    // Update is called once per frame
    void Update()
    {
        optionalHideIndicators();
        Vector2 heightInput = m_ViewHeightAction.action?.ReadValue<Vector2>() ?? Vector2.zero;
        float deltaHeight = heightInput.y * heightFactor;
        if (deltaHeight != 0 && TryStartLocomotionImmediately())
        {
            ShowPositionIndicator();
            cameraOffset.transform.position += new Vector3(0, deltaHeight, 0);
            // Note: we don't save height changes. But if you reset view position
            // afterwards we do also save height changes.
            TryEndLocomotion();
        }
        if (m_resetOriginAction != null)
        {
            bool doResetOrigin = m_resetOriginAction.action.WasPerformedThisFrame();
            if (doResetOrigin)
            {
                ResetOrigin(true, "manual");
            }
        }
        // Headset worn or not. Tested on Quest via Link with OpenXR (2026-11-09, cwi-dis/VR2Gather#393): the head
        // device's tracking state includes Velocity exactly while the headset is on (OpenXR session FOCUSED) and
        // loses it when the headset is taken off. isTracked and userPresence are useless for this: while the
        // headset is off they keep their last value, and isTracked only drops after the headset has gone to
        // standby (about 20-30 s off the head). The first value after enabling only sets the start state.
        int worn = HeadsetWorn() ? 1 : 0;
        int previous = hmdTrackedState;
        hmdTrackedState = worn;
        if (previous == 0 && worn == 1)
        {
            if (debug)
            {
                Debug.Log("ViewAdjust: headset put on.");
            }
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), "hmd_tracking=1");
#endif
            if (resetViewWhenHeadsetPutOn)
            {
                ResetOrigin(false, "hmd");
            }
        }
        else if (previous == 1 && worn == 0)
        {
            if (debug)
            {
                Debug.Log("ViewAdjust: headset taken off.");
            }
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), "hmd_tracking=0");
#endif
        }
    }

    private void ShowPositionIndicator(string stage = null, string instructions = "", string floor = "")
    {
        if (positionIndicator != null)
        {
            positionIndicator.SetActive(true);
        }
        if (forwardIndicator != null && stage != null)
        {
            if (stage == "")
            {
                forwardIndicator.SetActive(false);
            }
            else
            {
                forwardIndicator.SetActive(true);
                forwardIndicatorCountdown.text = stage;
                forwardIndicatorInstructions.text = instructions;
                floorInstructions.text = floor;
            }
        }
        positionIndicatorInvisibleAfter = Time.time + positionIndicatorDuration;
    }

    /// <summary>
    /// The user wants the current head position, (X,Z) only, to be the (0, Y, 0), right above the XROrigin.
    /// </summary>
    /// <param name="canStop">If a reset view is already in progress: true stops it, false ignores this call.</param>
    public void ResetOrigin(bool canStop=true)
    {
        // Kept with this signature for existing callers, including UnityEvents wired in the Inspector.
        ResetOrigin(canStop, "api");
    }

    /// <param name="canStop">If a reset view is already in progress: true stops it, false ignores this call.</param>
    /// <param name="trigger">What started it, for the stats record: "manual" (controller), "hmd" (HMD started tracking) or "api" (anything else, such as a HUD command).</param>
    public void ResetOrigin(bool canStop, string trigger)
    {
        if (pointCloudResetView != null && pointCloudResetView.isActiveAndEnabled)
        {
            ResetViewWithPointCloud(canStop, trigger);
            return;
        }
        if (!ViewAdjustInProgress)
        {
            if (debug)
            {
                Debug.Log("ViewAdjust: ResetOrigin: starting");
            }
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), $"reset_view=started, trigger={trigger}");
#endif
            // If we are not adjusting the view we start adjusting the view
            StartCoroutine(_ResetOrigin());
        }
        else if (canStop)
        {
            if (debug)
            {
                Debug.Log("ViewAdjust: ResetOrigin: stopping");
            }
            // If we are already adjusting the view we might want to stop it.
            ViewAdjustDone = true;
        }
        else
        {
            if (debug)
            {
                Debug.Log("ViewAdjust: ResetOrigin: ignored, already active");
            }
        }
   }

    /// <summary>
    /// Hand the reset view to PointCloudResetView: it guides the participant into the capture and fits the point cloud
    /// to the HMD, so the old alignment (moving the Camera Offset onto the point cloud) must not run as well.
    /// </summary>
    void ResetViewWithPointCloud(bool canStop, string trigger)
    {
        if (trigger == "hmd")
        {
            // The headset was put on: a quick re-fit if there is a calibration, which only falls back to a full reset
            // view if it takes too long (cwi-dis/cwipc_unity#119).
            if (debug) Debug.Log("ViewAdjust: ResetOrigin: headset put on, quick re-fit");
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), $"reset_view=started, trigger={trigger}, method=headset_put_on");
#endif
            pointCloudResetView.HeadsetPutOn();
            return;
        }
        if (!pointCloudResetView.ResetViewRunning)
        {
            if (debug) Debug.Log("ViewAdjust: ResetOrigin: starting PointCloudResetView");
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), $"reset_view=started, trigger={trigger}, method=point_cloud");
#endif
            // Where the participant is now is where they are put back afterwards.
            RememberSeatPlace("reset_view_start");
            pointCloudResetView.BeginResetView();
        }
        else if (canStop)
        {
            if (debug) Debug.Log("ViewAdjust: ResetOrigin: stopping PointCloudResetView");
            pointCloudResetView.ParticipantGivesUp();
        }
        else
        {
            if (debug) Debug.Log("ViewAdjust: ResetOrigin: ignored, PointCloudResetView already active");
        }
    }

    // The seat place (cwi-dis/cwipc_unity#119): where in the scene the seat (PointCloudResetView.TrySeatPose) is put
    // when the view is set. It is where the participant was in the scene when the (full) reset view started, so
    // calibrating puts them back where they were, also after moving or teleporting. In player space (the XR Origin),
    // so later locomotion takes it along; horizontal. Kept for the rest of the run, like the calibration: a quick
    // re-fit after a re-centre, or a new scene, puts the seat at the same place.
    static bool seatPlaceKnown;
    static Vector3 seatPlacePosition;
    static Vector3 seatPlaceForward;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ForgetSeatPlace()
    {
        seatPlaceKnown = false;
    }

    Transform PlayerSpace => player != null ? player.transform : cameraOffset != null ? cameraOffset.transform.parent : null;
    Transform Hmd => playerCamera != null ? playerCamera.transform : pointCloudResetView != null ? pointCloudResetView.hmd : null;

    /// <summary>The participant's place in the scene now becomes the seat place.</summary>
    void RememberSeatPlace(string why)
    {
        Transform hmd = Hmd;
        if (hmd == null) return;
        RememberSeatPlace(hmd.position, hmd.forward, why);
    }

    void RememberSeatPlace(Vector3 worldPosition, Vector3 worldForward, string why)
    {
        Transform space = PlayerSpace;
        if (space == null) return;
        Vector3 position = space.InverseTransformPoint(worldPosition);
        Vector3 forward = space.InverseTransformDirection(worldForward);
        position.y = 0;
        forward.y = 0;
        if (forward.sqrMagnitude < 1e-6f) return;
        seatPlacePosition = position;
        seatPlaceForward = forward.normalized;
        seatPlaceKnown = true;
#if !VRT_WITHOUT_STATS
        Statistics.Output(Name(), $"seat_place=remembered, why={why}, x={Statistics.Num(position.x, 3)}, z={Statistics.Num(position.z, 3)}, " +
            $"yaw={Statistics.Num(Quaternion.LookRotation(seatPlaceForward).eulerAngles.y, 1)}");
#endif
    }

    /// <summary>
    /// Wire PointCloudResetView.ended to this: the reset view (or quick check or quick re-fit) is done. With a
    /// calibration the view is set: the Camera Offset is turned and moved so that the seat (where the participant
    /// should stand in the capture area, facing the way they should face there) is at the seat place: where the
    /// participant was in the scene when the reset view started (cwi-dis/cwipc_unity#119). The point cloud follows the
    /// Camera Offset (PointCloudSelfCalibration).
    /// </summary>
    public void PointCloudResetViewEnded(ResetViewEnding ending)
    {
        if (debug) Debug.Log($"ViewAdjust: PointCloudResetView ended: {ending}");
        bool set = SetViewFromSeat(out float turnDegrees, out Vector3 move);
#if !VRT_WITHOUT_STATS
        string msg = $"reset_view=done, method=point_cloud, ending={ending}, view_set={set}";
        if (set) msg += $", turn_deg={Statistics.Num(turnDegrees, 1)}, move_x={Statistics.Num(move.x, 3)}, move_z={Statistics.Num(move.z, 3)}";
        Statistics.Output(Name(), msg);
#endif
        viewAdjusted.Invoke();
    }

    bool SetViewFromSeat(out float turnDegrees, out Vector3 move)
    {
        turnDegrees = 0;
        move = Vector3.zero;
        Transform space = PlayerSpace;
        if (cameraOffset == null || space == null) return false;
        if (!pointCloudResetView.TrySeatPose(out Vector3 seatPosition, out Vector3 seatForward)) return false;
        // No seat place yet (a reset view that ViewAdjust didn't start, such as the first one when the headset is put
        // on): where the participant was when it began.
        if (!seatPlaceKnown)
        {
            Pose begin = pointCloudResetView.HmdPoseAtResetViewBegin;
            RememberSeatPlace(begin.position, begin.forward, "reset_view_begin");
        }
        if (!seatPlaceKnown) return false;
        Vector3 placePosition = space.TransformPoint(seatPlacePosition);
        Vector3 placeForward = space.TransformDirection(seatPlaceForward);
        placeForward.y = 0;
        if (placeForward.sqrMagnitude < 1e-6f) return false;
        turnDegrees = Vector3.SignedAngle(seatForward, placeForward, Vector3.up);
        cameraOffset.transform.RotateAround(seatPosition, Vector3.up, turnDegrees);
        move = placePosition - seatPosition;
        move.y = 0;
        cameraOffset.transform.position += move;
        if (debug) Debug.Log($"ViewAdjust: view set from the seat: turned {turnDegrees:F1} degrees, moved {move}");
        return true;
    }

    private IEnumerator _ResetOrigin()
    {
        //
        // First determine if we have a pointcloud representation.
        // If not things are easy.
        //
        ViewAdjustInProgress = true;
        ViewAdjustDone = false;
        // To report the view correction: the camera offset relative to the player, before and after.
        Vector3 startOffsetPosition = cameraOffset.transform.localPosition;
        float startOffsetRotationY = cameraOffset.transform.localEulerAngles.y;
        IPointCloudPositionProvider pointCloudPipeline = null;
        if (pointCloudGO != null) pointCloudPipeline = pointCloudGO.GetComponentInChildren<IPointCloudPositionProvider>();
        if (pointCloudPipeline != null && !warnedAboutOldAlignment)
        {
            // Deprecated (cwi-dis/cwipc_unity#116, to be removed once cwi-dis/VR2Gather#482 is done).
            warnedAboutOldAlignment = true;
            Debug.LogWarning($"{Name()}: the old point cloud alignment is deprecated and will be removed: add a PointCloudResetView " +
                "(see the cwipc_avatar_self_xr sample), set ViewAdjust.pointCloudResetView and wire its 'ended' event to " +
                "ViewAdjust.PointCloudResetViewEnded (cwi-dis/cwipc_unity#116)");
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), "deprecated=point_cloud_alignment");
#endif
        }

        if (teleportToOrigin)
        {
            player.transform.position = Vector3.zero;
            player.transform.rotation = Quaternion.identity;
        }
        yield return null;

        if (pointCloudPipeline == null)
        {
            // Nothing more to do.
            ViewAdjustDone = true;
        }
        else
        {
            //
            // We are a pointcloud.
            //
          
            // We start by resetting the cameraOffset to known values.
            cameraOffset.transform.localPosition = Vector3.zero;
            cameraOffset.transform.localRotation = Quaternion.identity;
            //
            // During calibration, we are going to move the camera once, to coincide with the
            // pointcloud center of gravity. We undo this move later, before recording calibration
            // values.
            //
            bool tempCameraMoveDone = false;
            Vector3 tempCameraOffset = Vector3.zero;
            float tempCameraYRotation = 0;

            //
            // Now we want to ensure that a camera Y angle of 0 (note: camera, not cameraOffset)
            // corresponds to t world angle of 0 (note: world, not player).
            // We do this by rotating the player.
            //
            float cameraAngle = playerCamera.transform.rotation.eulerAngles.y;
            float playerAngle = player.transform.rotation.eulerAngles.y;
            //
            // Rotate the whole player so it is facing in the (virtual) world Z axis direction
            //
            cameraOffset.transform.Rotate(0, -cameraAngle - playerAngle, 0);

            // now instruct the user position correctly.
            int lastDistanceCm = -1;
            int lastDistanceSameCount = 0;
            while (!ViewAdjustDone)
            {
                Vector3? _pcPosition = pointCloudPipeline.GetPosition();
                if (_pcPosition == null)
                {
                    if (debug)
                    {
                        Debug.Log("ViewAdjust: Cannot determine point cloud position");
                    }
                    ShowPositionIndicator(stage: "No Point Cloud", instructions:
                        "You are not seen by the cameras. Please move into the capture area"
                        );
                    lastDistanceCm = -1;
                    lastDistanceSameCount = 0;
                    yield return new WaitForSeconds(0.3f);
                    continue;
                }
                //
                // We apparently have captured a pointcloud.
                //

                Vector3 pcLocalPosition = (Vector3)_pcPosition;
                Vector3 pcPosition = pointCloudGO.transform.TransformPoint(pcLocalPosition);
                
                if (pointCloudCenterOfGravityIndicator != null)
                {
                    pointCloudCenterOfGravityIndicator.position = pcPosition;
                }
                // xxxjack the next line depends on PointCloudGO having an identity transform
                tempCameraOffset = pcPosition - playerCamera.transform.position;
                tempCameraYRotation = (player.transform.rotation.eulerAngles.y - playerCamera.transform.rotation.eulerAngles.y);
                tempCameraOffset.y = 0;
                if (!tempCameraMoveDone || adjustCameraContinuous)
                {
                    // We move the camera to the first point cloud position. We do this only 
                    // once otherwise it will induce motion sickness.
                    tempCameraMoveDone = true;
                    cameraOffset.transform.position += tempCameraOffset;
                    cameraOffset.transform.Rotate(0, tempCameraYRotation, 0);
                }
               
                // Finally we tell the user how far and where they should move
                float distance = pcLocalPosition.magnitude;
                int distanceCm = (int)(distance * 100);

                float angle = Vector3.SignedAngle(Vector3.forward, pcLocalPosition, Vector3.up) - 180;
                int dir = (int)(angle / 30);
                if (dir <= 0) dir += 12;

                ShowPositionIndicator(stage: "Adjust Position",
                    instructions:
                    $"First rotate your body until it aligns.\n\nThen move {distanceCm} cm in the {dir} o'clock direction.\n\nFinally look down and align your feet.",
                    floor:
                    $"You are {distanceCm} cm away from where you should be."
                    );
                // Check whether the user has been standing still in a reasonable position for 1 second.
                if (distanceCm == lastDistanceCm && distanceCm < 5)
                {
                    lastDistanceSameCount++;
                    if (lastDistanceSameCount > 10)
                    {
                        ViewAdjustDone = true;
                    }
                }
                else
                {
                    lastDistanceSameCount = 0;
                    lastDistanceCm = distanceCm;
                }
                yield return new WaitForSeconds(0.1f);
            }
            cameraOffset.transform.position -= tempCameraOffset;
            cameraOffset.transform.Rotate(0, -tempCameraYRotation, 0);

        }

        if (TryStartLocomotionImmediately())
        {
            Debug.Log("ViewAdjust: ResetOrigin");
            // Rotation of camera relative to the player
            float cameraToPlayerRotationY = playerCamera.transform.rotation.eulerAngles.y - player.transform.rotation.eulerAngles.y;
            if (debug) Debug.Log($"ViewAdjust: camera rotation={cameraToPlayerRotationY}");
            // Apply the inverse rotation to cameraOffset to make the camera point in the same direction as the player
            cameraOffset.transform.Rotate(0, -cameraToPlayerRotationY, 0);
            // Next set correct position on the camera
            Vector3 moveXZ = playerCamera.transform.position - player.transform.position;
            bool resetHeightWithPosition = XRSettings.enabled && XRSettings.isDeviceActive;
            if (debug)
            {
                Debug.Log($"ViewAdjust: resetHeightWithPosition={resetHeightWithPosition}");
            }
            if (resetHeightWithPosition)
            {
                moveXZ.y = cameraOffset.transform.position.y-player.transform.position.y;
            }
            else
            {
                moveXZ.y = 0;
            }
            cameraOffset.transform.position -= moveXZ;
            if (debug) Debug.Log($"ResetOrigin: moved cameraOffset by {-moveXZ} to worldpos={playerCamera.transform.position}");
            // See how much we have to move the camera forward, so it isn't at the center of the
            // head but at approximately eye position.
            float forwardMove = cameraFudgeFactor;
            if (pointCloudPipeline != null && pointCloudPipeline.GetCameraCount() == 1)
            {
                // For single-camera we add an extra factor (because the center of gravity of the point cloud
                // isn't the center of gravity of the user).
                forwardMove += singleCameraExtraFudgeFactor;
            }
            if (forwardMove != 0)
            {
                Vector3 fudgeVector = playerCamera.transform.forward * forwardMove;
                cameraOffset.transform.position += fudgeVector;
            }
            viewAdjusted.Invoke();
            TryEndLocomotion();
            Vector3 endOffsetPosition = cameraOffset.transform.localPosition;
            Vector3 delta = endOffsetPosition - startOffsetPosition;
            float correctionXZ = new Vector2(delta.x, delta.z).magnitude;
            float correctionRotation = Mathf.DeltaAngle(startOffsetRotationY, cameraOffset.transform.localEulerAngles.y);
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), $"reset_view=done, correction_xz_m={Statistics.Num(correctionXZ, 3)}, correction_y_m={Statistics.Num(delta.y, 3)}, correction_rot_deg={Statistics.Num(correctionRotation, 1)}");
#endif
        }
        else
        {
            Debug.LogWarning($"ViewAdjust: TryStartLocomotionImmediately failed");
#if !VRT_WITHOUT_STATS
            Statistics.Output(Name(), "reset_view=failed");
#endif
        }
        ShowPositionIndicator(stage: "");
        ViewAdjustInProgress = false;
        ViewAdjustDone = false;
    }

    public void HigherView(float deltaHeight = 0.02f)
    {
        ShowPositionIndicator();
        if (deltaHeight == 0)
        {
            return;
        }
        if (TryStartLocomotionImmediately())
        {
            ShowPositionIndicator();
            cameraOffset.transform.position += new Vector3(0, deltaHeight, 0);
            if (debug) Debug.Log($"ViewAdjust: new height={cameraOffset.transform.position.y}");
            viewAdjusted.Invoke();
            TryEndLocomotion();
        }
        else
        {
            Debug.LogWarning($"ViewAdjust: TryStartLocomotionImmediately failed");
        }
    }

    public void LowerView()
    {
        HigherView(-0.02f);
    }

    // HMD tracking state as last seen: -1 unknown (just enabled), 0 not tracking, 1 tracking.
    int hmdTrackedState = -1;

    protected void OnEnable()
    {
        hmdTrackedState = -1;
        m_ViewHeightAction.EnableDirectAction();
        m_resetOriginAction.EnableDirectAction();
    }

    protected void OnDisable()
    {
        m_ViewHeightAction.DisableDirectAction();
        m_resetOriginAction.DisableDirectAction();
    }

    static bool HeadsetWorn()
    {
        var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
        if (!head.isValid) return false;
        if (!head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trackingState, out UnityEngine.XR.InputTrackingState state)) return false;
        return (state & UnityEngine.XR.InputTrackingState.Velocity) != 0;
    }

    string Name()
    {
        return $"{GetType().Name}";
    }
}
