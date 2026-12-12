using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// A capture camera in the calibration world (the cwipc_capture_camera prefab). Its origin is the centre of the
    /// lens, looking along +Z; PointCloudCalibrationWorld places one per camera of the capture setup and sets its
    /// number. The look is the prefab's.
    /// </summary>
    public class CaptureCameraMarker : MonoBehaviour
    {
        [Tooltip("Shows the camera's number: 1 for the first camera of the capture setup (the primary camera), and so on")]
        public TextMesh number;

        /// <summary>Show this camera's number, counted from 1.</summary>
        public void SetNumber(int n)
        {
            if (number != null) number.text = n.ToString();
        }
    }
}
