using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// The parts of a calibration world prefab (cwipc_calibration_world), wired in the Inspector, so
    /// PointCloudCalibrationWorld can colour them, fill in the panel and place the capture cameras. The look (wall,
    /// floor circles, panel, fonts, materials) is the prefab's: change it there, not in code.
    /// </summary>
    public class CalibrationWorldParts : MonoBehaviour
    {
        [Tooltip("Radius of the calibration wall (metres): the panel stands just inside it, and capture cameras outside it are shown just inside it")]
        public float wallRadiusMetres = 3f;
        [Tooltip("The calibration wall; its material takes on the happiness colour")]
        public Renderer wall;
        [Tooltip("Parent of the floor's lines (LineRenderers, which take on the happiness colour). Hidden until the fit is usable")]
        public Transform floor;
        [Tooltip("Parent of the capture camera markers. Hidden until the fit is usable")]
        public Transform captureCameras;
        [Tooltip("The instruction panel: placed and turned towards the participant")]
        public Transform panel;
        [Tooltip("The panel's background; it grows with the text, never smaller than its size in the prefab")]
        public Renderer panelBackground;
        [Tooltip("The panel's text")]
        public TextMesh panelText;
        [Tooltip("The way-out button (\"Good enough\"), shown under the panel when the participant makes no progress for a while. Needs an EventSystem with XRUIInputModule in the scene")]
        public UnityEngine.UI.Button wayOutButton;
    }
}
