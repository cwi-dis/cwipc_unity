using Cwipc;
using UnityEngine;

/// <summary>
/// Debug display of the automatic self-calibration (cwi-dis/cwipc_unity#112), readable in VR: a few lines of
/// 3D text in front of the HMD with the head and pose detection, whether the HMD is still, and the fit.
/// Not meant for participants (that is cwi-dis/cwipc_unity#110 and #111). Disable the component to hide it.
/// </summary>
public class CalibrationStatusDisplay : MonoBehaviour
{
    [Tooltip("The calibration component (on PointCloudPipeline)")]
    public PointCloudSelfCalibration calibration;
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
        string s;
        DetectedBody? body = calibration.LastBody;
        if (body.HasValue)
        {
            var b = body.Value;
            // Any facing direction is fine for the fit, so only the pose part of the guidance matters:
            // ask for "Ok" in whatever direction the arms or body point.
            Vector3 desired = b.forwardConfidence > 0 ? b.forward : b.armDirection;
            PoseGuidance guidance = BodyDetection.Guidance(b, desired);
            s = $"head {b.head.confidence:F2}  forward {b.forwardConfidence:F2}  pose {guidance}\n";
        }
        else
        {
            s = "no detection yet (is HeadDetector enabled and wired?)\n";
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
}
