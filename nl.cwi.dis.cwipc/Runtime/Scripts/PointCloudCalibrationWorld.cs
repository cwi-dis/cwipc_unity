using System.Collections.Generic;
using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// The calibration world of the reset view (#111, design in #110): while a reset view runs, the HMD camera shows
    /// only the calibration layer, which holds the participant's own point cloud and the calibration world's objects
    /// (for now a floor with distance rings; later the target footprints, the path and the capture camera).
    /// Everything else disappears: the scene, other participants, dialogs, the HUD.
    ///
    /// Put it on the point cloud GameObject (in the samples: PointCloudPipeline, next to PointCloudResetView) and wire
    /// PointCloudResetView.begun to EnterCalibrationWorld() and PointCloudResetView.ended to LeaveCalibrationWorld().
    /// The calibration world's objects are children of this GameObject, so they are in capture coordinates and follow
    /// the fit: the floor at capture y=0 ends up at the fitted floor height.
    ///
    /// The layer is found by name, because layer numbers differ between projects; every project that uses this needs
    /// a layer with that name (a package can't define layers). Without it the calibration world is switched off.
    /// </summary>
    public class PointCloudCalibrationWorld : MonoBehaviour
    {
        [Tooltip("The HMD camera, whose culling mask is switched")]
        public Camera hmdCamera;
        [Tooltip("Name of the layer for the calibration world (must exist in the project's Tags and Layers)")]
        public string calibrationLayerName = "Calibration";
        [Tooltip("Parent of the calibration world's objects, active only in the calibration world. Empty: created under this GameObject")]
        public Transform calibrationWorldRoot;
        [Tooltip("Radius of the floor (metres)")]
        public float floorRadiusMetres = 2f;
        [Tooltip("Distance between the floor's rings (metres), so the participant can judge distances")]
        public float floorRingSpacingMetres = 0.5f;
        [Tooltip("Width of the floor's lines (metres)")]
        public float floorLineWidthMetres = 0.01f;
        [Tooltip("Colour of the floor's lines")]
        public Color floorColor = new Color(0.6f, 0.8f, 1f, 0.8f);

        /// <summary>The calibration layer's number, or -1 if the project doesn't have it. Valid before Awake too
        /// (other components may ask in their own Awake or OnEnable).</summary>
        public int CalibrationLayer => LayerMask.NameToLayer(calibrationLayerName);
        /// <summary>The calibration world is showing.</summary>
        public bool InCalibrationWorld { get; private set; }

        int savedCullingMask;
        readonly Dictionary<GameObject, int> savedLayers = new Dictionary<GameObject, int>();
        Material lineMaterial;

        void Awake()
        {
            if (CalibrationLayer < 0)
            {
                Debug.LogWarning($"{name}: PointCloudCalibrationWorld: no layer named \"{calibrationLayerName}\" in this project: no calibration world");
                return;
            }
            if (calibrationWorldRoot == null)
            {
                var go = new GameObject("CalibrationWorld");
                go.transform.SetParent(transform, false);
                calibrationWorldRoot = go.transform;
            }
            BuildFloor();
            SetLayerRecursively(calibrationWorldRoot.gameObject, CalibrationLayer);
            calibrationWorldRoot.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (lineMaterial != null) Destroy(lineMaterial);
        }

        /// <summary>Show only the calibration world. Normally called from PointCloudResetView.begun.</summary>
        public void EnterCalibrationWorld()
        {
            if (CalibrationLayer < 0 || InCalibrationWorld || hmdCamera == null) return;
            savedCullingMask = hmdCamera.cullingMask;
            hmdCamera.cullingMask = 1 << CalibrationLayer;
            // The renderers are looked up now: VR2Gather adds them at runtime.
            savedLayers.Clear();
            foreach (var r in GetComponentsInChildren<PointCloudRenderer>(true))
            {
                savedLayers[r.gameObject] = r.gameObject.layer;
                r.gameObject.layer = CalibrationLayer;
            }
            calibrationWorldRoot.gameObject.SetActive(true);
            InCalibrationWorld = true;
        }

        /// <summary>Back to the normal world. Normally called from PointCloudResetView.ended.</summary>
        public void LeaveCalibrationWorld()
        {
            if (!InCalibrationWorld) return;
            hmdCamera.cullingMask = savedCullingMask;
            foreach (var kv in savedLayers)
            {
                if (kv.Key != null) kv.Key.layer = kv.Value;
            }
            savedLayers.Clear();
            calibrationWorldRoot.gameObject.SetActive(false);
            InCalibrationWorld = false;
        }

        void BuildFloor()
        {
            lineMaterial = new Material(Shader.Find("Sprites/Default"));
            var floor = new GameObject("Floor");
            floor.transform.SetParent(calibrationWorldRoot, false);
            const int segments = 72;
            for (float radius = floorRingSpacingMetres; radius <= floorRadiusMetres + 0.001f; radius += floorRingSpacingMetres)
            {
                var points = new Vector3[segments];
                for (int i = 0; i < segments; i++)
                {
                    float a = 2 * Mathf.PI * i / segments;
                    points[i] = new Vector3(Mathf.Cos(a) * radius, 0, Mathf.Sin(a) * radius);
                }
                AddLine(floor.transform, $"Ring {radius:F1}", points, true);
            }
            // A cross through x=z=0 of capture coordinates, the centre of the capture area.
            AddLine(floor.transform, "X axis", new[] { new Vector3(-floorRadiusMetres, 0, 0), new Vector3(floorRadiusMetres, 0, 0) }, false);
            AddLine(floor.transform, "Z axis", new[] { new Vector3(0, 0, -floorRadiusMetres), new Vector3(0, 0, floorRadiusMetres) }, false);
        }

        void AddLine(Transform parent, string lineName, Vector3[] points, bool loop)
        {
            var go = new GameObject(lineName);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = loop;
            line.positionCount = points.Length;
            line.widthMultiplier = floorLineWidthMetres;
            line.material = lineMaterial;
            line.startColor = line.endColor = floorColor;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.alignment = LineAlignment.TransformZ;
            // TransformZ alignment faces the line along the transform's Z; rotate so the lines lie flat on the floor.
            go.transform.localRotation = Quaternion.Euler(90, 0, 0);
            // The rotation also turns the points: give them in the rotated frame (x stays, capture z becomes local y).
            var flat = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) flat[i] = new Vector3(points[i].x, points[i].z, 0);
            line.SetPositions(flat);
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }
    }
}
