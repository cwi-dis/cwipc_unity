using Cwipc;
using UnityEngine;

/// <summary>
/// Debug display of the automatic self-calibration (cwi-dis/cwipc_unity#112) and the reset view
/// (cwi-dis/cwipc_unity#110), readable in VR: a few lines of 3D text in front of the HMD with the reset view's
/// stage, instruction and knowledge, the head and pose detection, whether the HMD is still, and the fit.
/// Also the first, "geeky", presentation of the reset view: it reads only what a real presentation
/// (cwi-dis/cwipc_unity#111) would read. Disable the component to hide it.
/// </summary>
public class CalibrationStatusDisplay : MonoBehaviour
{
    [Tooltip("The calibration component (on PointCloudPipeline)")]
    public PointCloudSelfCalibration calibration;
    [Tooltip("The reset view component (on PointCloudPipeline). Empty: only the calibration is shown")]
    public PointCloudResetView resetView;
    [Tooltip("The calibration world (on PointCloudPipeline). The text is put on its layer, so it shows in both worlds. Empty: Default layer")]
    public PointCloudCalibrationWorld calibrationWorld;
    [Tooltip("The HMD camera; the text is placed in front of it")]
    public Transform hmd;
    [Tooltip("Position of the text relative to the HMD (metres): a bit below eye level so it doesn't hide the hands")]
    public Vector3 textOffset = new Vector3(0, -0.15f, 1.0f);
    [Tooltip("Text size")]
    public float characterSize = 0.01f;

    TextMesh text;

    void OnEnable()
    {
        if (text == null && hmd != null)
        {
            var go = new GameObject("CalibrationStatusText");
            go.transform.SetParent(hmd, false);
            go.transform.localPosition = textOffset;
            text = go.AddComponent<TextMesh>();
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Left;
            text.fontSize = 48;
            text.characterSize = characterSize;
            text.color = Color.white;
            // Always on top: a point cloud being calibrated is always exactly between the eyes and the text.
            // The legacy text shader takes its depth test from this property. Unity warns that the shader doesn't
            // declare it, but it works (checked 2026-12-11: set to LessEqual, the point cloud hides the text).
            if (calibrationWorld != null && calibrationWorld.CalibrationLayer >= 0) go.layer = calibrationWorld.CalibrationLayer;
            go.GetComponent<MeshRenderer>().material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        }
        if (text != null) text.gameObject.SetActive(true);
    }

    void OnDisable()
    {
        if (text != null) text.gameObject.SetActive(false);
    }

    void Update()
    {
        if (text == null || calibration == null) return;
        text.text = StatusText();
    }

    string StatusText()
    {
        string s = resetView != null ? ResetViewText() + "\n" : "";
        DetectedBody? body = calibration.LastBody;
        if (body.HasValue)
        {
            var b = body.Value;
            // Any facing direction is fine for the fit, so only the pose part of the guidance matters:
            // ask for "Ok" in whatever direction the arms or body point.
            Vector3 desired = b.forwardConfidence > 0 ? b.forward : b.armDirection;
            PoseGuidance guidance = BodyDetection.Guidance(b, desired);
            s += $"head {b.head.confidence:F2}  forward {b.forwardConfidence:F2}  pose {guidance}\n";
        }
        else
        {
            s += "no detection yet (is HeadDetector enabled and wired?)\n";
        }
        s += $"hmd {(calibration.HmdStill ? "still" : "moving")}  sample {calibration.LastStatus}\n";
        if (calibration.Estimate.HasValue)
        {
            var e = calibration.Estimate.Value;
            s += $"fit {e.inliers}/{e.samples}  yaw {e.yaw:F0}  offset {e.offset.x:F2},{e.offset.y:F2},{e.offset.z:F2}\n";
            s += $"residual {e.residualDistance * 100:F0} cm {e.residualAngle:F1} deg  height {e.residualHeight * 100:F0} cm  {(e.agreed ? "AGREED" : "not agreed")}";
        }
        else
        {
            s += "fit: no samples (stand still, both arms forward)";
        }
        return s;
    }

    string ResetViewText()
    {
        if (!resetView.ResetViewRunning)
        {
            return resetView.Ending == ResetViewEnding.None ? "reset view: not running\n" : $"reset view: ended, {resetView.Ending}\n";
        }
        string s = $"RESET VIEW {resetView.Phase}: {resetView.Stage}\n";
        s += $"> {InstructionText(resetView.Instruction.id)}  [{resetView.Instruction.kind}]\n";
        ResetViewKnowledge k = resetView.Knowledge;
        s += $"hmd {k.hmdTracked}  seen {k.participantSeenInCapture}  forward {k.bodyForwardDetected}  fit {k.calibrationFitAgreed}  still {k.participantStandingStill}\n";
        if (k.CalibrationFitUsable)
        {
            s += $"to target {k.horizontalDistanceToTargetMetres * 100:F0} cm  facing off by {k.facingErrorDegrees:F0} deg\n";
        }
        return s;
    }

    static string InstructionText(InstructionId id)
    {
        switch (id)
        {
            case InstructionId.PutOnHmd: return "Put on the headset";
            case InstructionId.StepIntoCaptureArea: return "Step in front of the camera(s)";
            case InstructionId.StandStillWithArmsForward: return "Stand still, both arms forward";
            case InstructionId.WalkToTarget: return "Walk to the target";
            case InstructionId.TurnTowardsCamera: return "Turn towards the camera";
            case InstructionId.WaitingForParticipant: return "(waiting)";
            case InstructionId.Done: return "Done";
            default: return id.ToString();
        }
    }
}
