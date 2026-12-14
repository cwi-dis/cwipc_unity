using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// The calibration world of the reset view (#111, designs in #110 and #111): while a reset view runs, the HMD
    /// camera shows only the calibration layer, which holds the participant's own point cloud and the calibration
    /// world: a round floor with distance rings, a low calibration wall, and the instruction panel on the wall, which
    /// follows the participant's viewing direction lazily. Floor, wall and panel change colour with how happy the
    /// computer is (ResetViewWording.Happiness), and the capture cameras are shown where they stand. Everything else
    /// disappears: the scene, other participants, dialogs.
    ///
    /// The look is in two prefabs, wired in the Inspector: the calibration world (cwipc_calibration_world, with
    /// CalibrationWorldParts on its root) and one capture camera (cwipc_capture_camera), copied once per camera of
    /// the capture setup. This component only switches the world on and off, colours it, fills in and places the
    /// panel, and places the cameras.
    ///
    /// Put it on the point cloud GameObject (in the samples: PointCloudPipeline, next to PointCloudResetView) and wire
    /// PointCloudResetView.begun to EnterCalibrationWorld() and PointCloudResetView.ended to LeaveCalibrationWorld().
    /// The calibration world is instantiated as a child of this GameObject, so it is in capture coordinates and follows
    /// the fit: the floor at capture y=0 ends up at the fitted floor height, centred on x=z=0.
    ///
    /// The layer is found by name, because layer numbers differ between projects; every project that uses this needs
    /// a layer with that name (a package can't define layers). Without it the calibration world is switched off.
    /// </summary>
    public class PointCloudCalibrationWorld : MonoBehaviour
    {
        [Tooltip("The HMD camera, whose culling mask is switched")]
        public Camera hmdCamera;
        [Tooltip("The reset view whose instruction and stage are shown")]
        public PointCloudResetView resetView;
        [Tooltip("Name of the layer for the calibration world (must exist in the project's Tags and Layers)")]
        public string calibrationLayerName = "Calibration";
        [Tooltip("The calibration world prefab (cwipc_calibration_world): wall, floor, instruction panel. Instantiated under this GameObject")]
        public CalibrationWorldParts calibrationWorldPrefab;
        [Tooltip("One capture camera (cwipc_capture_camera): copied for each camera of the capture setup; its origin is the lens, looking along +Z")]
        public GameObject captureCameraPrefab;
        [Tooltip("Objects whose renderers are also shown in the calibration world, for example the controllers (with their ray lines)")]
        public Transform[] alsoShowInCalibrationWorld = new Transform[0];

        [Header("Instruction panel")]
        [Tooltip("Margin around the text on the instruction panel (metres)")]
        public float panelMarginMetres = 0.1f;
        [Tooltip("Height of the centre of the instruction panel above the floor (metres)")]
        public float panelHeightMetres = 0.8f;
        [Tooltip("Lazy follow: the panel moves when the viewing direction has been more than this far from it (degrees)...")]
        public float followAngleDegrees = 30f;
        [Tooltip("...for this long (seconds)")]
        public float followDelaySeconds = 1f;
        [Tooltip("How fast the panel glides to the new direction (degrees per second)")]
        public float followSpeedDegreesPerSecond = 120f;
        [Tooltip("Distance of the panel in front of the participant when they stand outside the calibration wall (metres)")]
        public float panelFallbackDistanceMetres = 2.5f;

        [Header("Happiness")]
        [Tooltip("Colour when the computer knows nothing yet (cool and dim)")]
        public Color unhappyColor = new Color(0.25f, 0.35f, 0.6f);
        [Tooltip("Colour when the result is good enough (warm and bright)")]
        public Color happyColor = new Color(1f, 0.8f, 0.3f);
        [Tooltip("Seconds over which the colour glides to a new happiness level")]
        public float colorChangeSeconds = 0.5f;
        [Tooltip("Seconds the calibration world stays in the happiest colour after the reset view ended good enough")]
        public float doneMomentSeconds = 2f;

        /// <summary>The calibration layer's number, or -1 if the project doesn't have it. Valid before Awake too
        /// (other components may ask in their own Awake or OnEnable).</summary>
        public int CalibrationLayer => LayerMask.NameToLayer(calibrationLayerName);
        /// <summary>The calibration world is showing.</summary>
        public bool InCalibrationWorld { get; private set; }

        int savedCullingMask;
        readonly Dictionary<GameObject, int> savedLayers = new Dictionary<GameObject, int>();
        CalibrationWorldParts parts;
        Transform calibrationWorldRoot;
        LineRenderer[] floorLines = new LineRenderer[0];
        Vector2[] floorLineAlphas = new Vector2[0];   // the prefab's start and end alpha of each floor line
        Material wallMaterial, panelMaterial;
        float wallAlpha, panelAlpha;
        Vector2 panelMinimumSize;
        Transform wayOutCanvas;   // the way-out button's canvas, kept just under the panel's background
        float wayOutGap;          // distance between the background's lower edge and the canvas's centre
        int shownCameraSetupKey = -1;
        float panelYawDegrees;
        float followTargetYawDegrees;
        float awayFromPanelSince = -1;
        float happiness;          // 0 .. HappinessLevels-1, glides
        Coroutine leaving;

        void Awake()
        {
            if (CalibrationLayer < 0)
            {
                Debug.LogWarning($"{name}: PointCloudCalibrationWorld: no layer named \"{calibrationLayerName}\" in this project: no calibration world");
                return;
            }
            if (calibrationWorldPrefab == null)
            {
                Debug.LogWarning($"{name}: PointCloudCalibrationWorld: no calibrationWorldPrefab: no calibration world");
                return;
            }
            parts = Instantiate(calibrationWorldPrefab, transform, false);
            parts.name = "CalibrationWorld";
            calibrationWorldRoot = parts.transform;
            // Colours change at runtime: on copies of the materials, so the prefab's assets stay as they are. The alpha
            // of the prefab's colours is kept (how transparent the wall is, for example).
            if (parts.wall != null) { wallMaterial = parts.wall.material; wallAlpha = wallMaterial.color.a; }
            if (parts.panelBackground != null)
            {
                panelMaterial = parts.panelBackground.material;
                panelAlpha = panelMaterial.color.a;
                panelMinimumSize = parts.panelBackground.transform.localScale;
            }
            if (parts.wayOutButton != null)
            {
                // The button is part of a prefab instantiated at runtime, so it can't be wired to the reset view in the
                // Inspector: done here.
                parts.wayOutButton.onClick.AddListener(() => { if (resetView != null) resetView.ParticipantSaysGoodEnough(); });
                var canvas = parts.wayOutButton.GetComponentInParent<Canvas>(true);
                wayOutCanvas = canvas != null ? canvas.transform : parts.wayOutButton.transform;
                wayOutGap = -wayOutCanvas.localPosition.y - panelMinimumSize.y / 2;
                parts.wayOutButton.gameObject.SetActive(false);
            }
            if (parts.floor != null) floorLines = parts.floor.GetComponentsInChildren<LineRenderer>(true);
            floorLineAlphas = new Vector2[floorLines.Length];
            for (int i = 0; i < floorLines.Length; i++) floorLineAlphas[i] = new Vector2(floorLines[i].startColor.a, floorLines[i].endColor.a);
            // Layer numbers differ between projects, so the prefab can't carry it: set it here, by name.
            SetLayerRecursively(calibrationWorldRoot.gameObject, CalibrationLayer);
            calibrationWorldRoot.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (wallMaterial != null) Destroy(wallMaterial);
            if (panelMaterial != null) Destroy(panelMaterial);
        }

        /// <summary>Only the instruction panel is showing, in the normal scene: during a quick re-fit (#119).</summary>
        public bool ShowingPanelOnly { get; private set; }

        [Header("Panel only (quick re-fit, #119)")]
        [Tooltip("During a quick re-fit: distance of the instruction panel in front of the participant (metres)")]
        public float panelOnlyDistanceMetres = 1.5f;
        [Tooltip("During a quick re-fit: height of the instruction panel below the HMD (metres)")]
        public float panelOnlyBelowHmdMetres = 0.25f;

        /// <summary>The instruction panel alone, on top of the normal scene: the quick re-fit's instruction. Followed
        /// from PointCloudResetView.QuickRefitRunning in Update, so it needs no wiring.</summary>
        void EnterPanelOnly()
        {
            if (CalibrationLayer < 0 || calibrationWorldRoot == null || hmdCamera == null || parts.panel == null) return;
            savedCullingMask = hmdCamera.cullingMask;
            hmdCamera.cullingMask |= 1 << CalibrationLayer;
            calibrationWorldRoot.gameObject.SetActive(true);
            if (parts.wall != null) parts.wall.gameObject.SetActive(false);
            if (parts.floor != null) parts.floor.gameObject.SetActive(false);
            if (parts.captureCameras != null) parts.captureCameras.gameObject.SetActive(false);
            if (parts.wayOutButton != null) parts.wayOutButton.gameObject.SetActive(false);
            ShowingPanelOnly = true;
            ApplyColors(0);
            panelYawDegrees = followTargetYawDegrees = HmdYawDegrees();
            awayFromPanelSince = -1;
            UpdatePanelText();
            UpdatePanelPosition(0);
        }

        void LeavePanelOnly()
        {
            if (!ShowingPanelOnly) return;
            hmdCamera.cullingMask = savedCullingMask;
            if (parts.wall != null) parts.wall.gameObject.SetActive(true);
            calibrationWorldRoot.gameObject.SetActive(false);
            ShowingPanelOnly = false;
        }

        /// <summary>Show only the calibration world. Normally called from PointCloudResetView.begun.</summary>
        public void EnterCalibrationWorld()
        {
            // A quick re-fit that turned into a full reset view.
            LeavePanelOnly();
            if (leaving != null)
            {
                // A new reset view during the "done" moment of the previous one: stay.
                StopCoroutine(leaving);
                leaving = null;
            }
            if (CalibrationLayer < 0 || calibrationWorldRoot == null || InCalibrationWorld || hmdCamera == null) return;
            savedCullingMask = hmdCamera.cullingMask;
            hmdCamera.cullingMask = 1 << CalibrationLayer;
            // The renderers are looked up now: VR2Gather adds them at runtime.
            savedLayers.Clear();
            foreach (var r in GetComponentsInChildren<PointCloudRenderer>(true))
            {
                savedLayers[r.gameObject] = r.gameObject.layer;
                r.gameObject.layer = CalibrationLayer;
            }
            // Also the renderers under alsoShowInCalibrationWorld (the controllers), looked up now as well:
            // controller models may be spawned at runtime.
            foreach (var t in alsoShowInCalibrationWorld)
            {
                if (t == null) continue;
                foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    if (savedLayers.ContainsKey(r.gameObject)) continue;
                    savedLayers[r.gameObject] = r.gameObject.layer;
                    r.gameObject.layer = CalibrationLayer;
                }
            }
            calibrationWorldRoot.gameObject.SetActive(true);
            InCalibrationWorld = true;
            happiness = TargetHappiness();
            panelYawDegrees = followTargetYawDegrees = HmdYawDegrees();
            awayFromPanelSince = -1;
            UpdatePresentation(0);
        }

        /// <summary>Back to the normal world. Normally called from PointCloudResetView.ended. After a reset view that
        /// ended good enough, the calibration world first stays for doneMomentSeconds in the happiest colour.</summary>
        public void LeaveCalibrationWorld()
        {
            if (!InCalibrationWorld || leaving != null) return;
            bool good = resetView != null && ResetViewRules.IsConfirmedEnding(resetView.Ending);
            if (good && doneMomentSeconds > 0) leaving = StartCoroutine(LeaveAfterDoneMoment());
            else LeaveNow();
        }

        IEnumerator LeaveAfterDoneMoment()
        {
            yield return new WaitForSeconds(doneMomentSeconds);
            leaving = null;
            LeaveNow();
        }

        void LeaveNow()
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

        void Update()
        {
            if (InCalibrationWorld)
            {
                UpdatePresentation(Time.deltaTime);
                return;
            }
            bool panelOnly = resetView != null && resetView.QuickRefitRunning;
            if (panelOnly && !ShowingPanelOnly) EnterPanelOnly();
            else if (!panelOnly && ShowingPanelOnly) LeavePanelOnly();
            if (ShowingPanelOnly)
            {
                UpdatePanelText();
                UpdatePanelPosition(Time.deltaTime);
            }
        }

        void UpdatePresentation(float deltaTime)
        {
            // Happiness: glide towards the level of the current stage.
            float target = TargetHappiness();
            float step = colorChangeSeconds > 0 ? deltaTime / colorChangeSeconds : 1;
            happiness = deltaTime > 0 ? Mathf.MoveTowards(happiness, target, step * Mathf.Max(1, Mathf.Abs(target - happiness))) : target;
            ApplyColors(happiness / (ResetViewWording.HappinessLevels - 1));
            UpdateCameraMarkers();
            // The floor circles (around the target) and the cameras are in capture coordinates: only once the fit is
            // usable do they stand where they really are. Before that they would mislead, so they aren't shown.
            bool placed = resetView == null || resetView.Knowledge.CalibrationFitUsable;
            if (parts.floor != null && parts.floor.gameObject.activeSelf != placed) parts.floor.gameObject.SetActive(placed);
            if (parts.captureCameras != null && parts.captureCameras.gameObject.activeSelf != placed) parts.captureCameras.gameObject.SetActive(placed);
            UpdatePanelText();
            UpdatePanelPosition(deltaTime);
            if (parts.wayOutButton != null)
            {
                bool offer = resetView != null && resetView.ResetViewRunning && resetView.OfferWayOut;
                if (parts.wayOutButton.gameObject.activeSelf != offer) parts.wayOutButton.gameObject.SetActive(offer);
            }
        }

        float TargetHappiness()
        {
            if (resetView == null) return 0;
            return ResetViewWording.Happiness(resetView.Stage, resetView.ResetViewRunning, resetView.Ending);
        }

        // ── Colours ─────────────────────────────────────────────────────────────────

        /// <summary>The colour for a happiness fraction 0..1: hue, saturation and brightness all change, so the
        /// difference doesn't depend on colour vision alone.</summary>
        Color HappinessColor(float fraction)
        {
            Color.RGBToHSV(unhappyColor, out float h0, out float s0, out float v0);
            Color.RGBToHSV(happyColor, out float h1, out float s1, out float v1);
            return Color.HSVToRGB(Mathf.Lerp(h0, h1, fraction), Mathf.Lerp(s0, s1, fraction), Mathf.Lerp(v0, v1, fraction));
        }

        void ApplyColors(float fraction)
        {
            Color c = HappinessColor(fraction);
            for (int i = 0; i < floorLines.Length; i++)
            {
                Color start = c, end = c;
                start.a = floorLineAlphas[i].x; end.a = floorLineAlphas[i].y;
                floorLines[i].startColor = start; floorLines[i].endColor = end;
            }
            if (wallMaterial != null) { Color wall = c; wall.a = wallAlpha; wallMaterial.color = wall; }
            // The panel stays dark behind light text, for contrast; both take on a tint of the happiness colour.
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (panelMaterial != null) { Color back = Color.HSVToRGB(h, s * 0.8f, 0.18f); back.a = panelAlpha; panelMaterial.color = back; }
            if (parts.panelText != null) parts.panelText.color = Color.HSVToRGB(h, s * 0.3f, 1f);
        }

        // ── Instruction panel ───────────────────────────────────────────────────────

        void UpdatePanelText()
        {
            TextMesh panelText = parts.panelText;
            if (panelText == null || resetView == null) return;
            string s;
            if (resetView.QuickRefitRunning)
            {
                s = ResetViewWording.InstructionText(resetView.Instruction.id);
            }
            else if (resetView.ResetViewRunning)
            {
                s = ResetViewWording.InstructionText(resetView.Instruction.id);
                ResetViewKnowledge k = resetView.Knowledge;
                if (resetView.Instruction.waiting)
                {
                    s += $"\n<size=32>{ResetViewWording.WaitingText}</size>";
                }
                else if (resetView.Stage == ResetViewStage.CalibratedButNotAtTarget && k.CalibrationFitUsable)
                {
                    s += $"\n<size=32>{k.horizontalDistanceToTargetMetres:F1} m to go</size>";
                }
            }
            else
            {
                s = ResetViewRules.IsConfirmedEnding(resetView.Ending) ? ResetViewWording.InstructionText(InstructionId.Done) : "";
            }
            if (panelText.text == s) return;
            panelText.text = s;
            // Size the background to the text (in the panel's own coordinates: the text has no scale or rotation).
            if (parts.panelBackground == null) return;
            Vector3 textSize = panelText.GetComponent<MeshRenderer>().localBounds.size;
            parts.panelBackground.transform.localScale = new Vector3(
                Mathf.Max(panelMinimumSize.x, textSize.x + 2 * panelMarginMetres),
                Mathf.Max(panelMinimumSize.y, textSize.y + 2 * panelMarginMetres), 1);
            if (wayOutCanvas != null)
            {
                Vector3 p = wayOutCanvas.localPosition;
                wayOutCanvas.localPosition = new Vector3(p.x, -(parts.panelBackground.transform.localScale.y / 2 + wayOutGap), p.z);
            }
        }

        /// <summary>The HMD's horizontal viewing direction, as a yaw in the calibration world's coordinates.</summary>
        float HmdYawDegrees()
        {
            if (hmdCamera == null) return 0;
            Vector3 f = calibrationWorldRoot.InverseTransformDirection(hmdCamera.transform.forward);
            if (new Vector2(f.x, f.z).sqrMagnitude < 1e-6f) return panelYawDegrees;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        void UpdatePanelPosition(float deltaTime)
        {
            Transform panel = parts.panel;
            if (panel == null || hmdCamera == null) return;
            // Lazy follow: only after the viewing direction has been far from the panel for a while.
            float now = Time.time;
            float yaw = HmdYawDegrees();
            if (Mathf.Abs(Mathf.DeltaAngle(yaw, panelYawDegrees)) > followAngleDegrees)
            {
                if (awayFromPanelSince < 0) awayFromPanelSince = now;
                if (now - awayFromPanelSince >= followDelaySeconds) followTargetYawDegrees = yaw;
            }
            else
            {
                awayFromPanelSince = -1;
            }
            panelYawDegrees = deltaTime > 0 ?
                Mathf.MoveTowardsAngle(panelYawDegrees, followTargetYawDegrees, followSpeedDegreesPerSecond * deltaTime) :
                followTargetYawDegrees;

            // Where the line from the participant in that direction meets the wall; in front of them if they're outside it.
            Vector3 hmdLocal = calibrationWorldRoot.InverseTransformPoint(hmdCamera.transform.position);
            Vector2 p = new Vector2(hmdLocal.x, hmdLocal.z);
            float a = panelYawDegrees * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            float r = parts.wallRadiusMetres - 0.05f;
            Vector2 spot;
            float height = panelHeightMetres;
            float pd = Vector2.Dot(p, d);
            float disc = pd * pd - (p.sqrMagnitude - r * r);
            if (ShowingPanelOnly)
            {
                // No wall: in front of the participant, a little below eye height. (During a quick re-fit the fit has
                // been reset, so the wall's circle wouldn't be anywhere meaningful.)
                spot = p + d * panelOnlyDistanceMetres;
                height = hmdLocal.y - panelOnlyBelowHmdMetres;
            }
            else if (p.magnitude < r && disc >= 0)
            {
                spot = p + d * (-pd + Mathf.Sqrt(disc));
            }
            else
            {
                spot = p + d * panelFallbackDistanceMetres;
            }
            panel.localPosition = new Vector3(spot.x, height, spot.y);
            // Face the participant (horizontally).
            Vector3 toHmd = new Vector3(p.x - spot.x, 0, p.y - spot.y);
            if (toHmd.sqrMagnitude > 1e-6f) panel.localRotation = Quaternion.LookRotation(-toHmd, Vector3.up);
        }

        // ── Capture cameras ─────────────────────────────────────────────────────────

        /// <summary>Show the capture cameras of the reset view's capture setup, one copy of captureCameraPrefab each;
        /// rebuilt when the setup changes (it is read from the capturer, which may only be running some time after the
        /// reset view began).</summary>
        void UpdateCameraMarkers()
        {
            Transform camerasRoot = parts.captureCameras;
            if (resetView == null || camerasRoot == null || captureCameraPrefab == null) return;
            CaptureSetup setup = resetView.captureSetup;
            int n = setup.cameraPositionsInCapture?.Length ?? 0;
            int key = n * 2 + (resetView.CaptureSetupFromCapturer ? 1 : 0);
            if (key == shownCameraSetupKey) return;
            shownCameraSetupKey = key;
            foreach (Transform child in camerasRoot) Destroy(child.gameObject);
            for (int i = 0; i < n; i++)
            {
                Vector3 position = setup.cameraPositionsInCapture[i];
                Vector3 forward = setup.cameraForwardsInCapture != null && i < setup.cameraForwardsInCapture.Length ?
                    setup.cameraForwardsInCapture[i] : -new Vector3(position.x, 0, position.z);
                // A camera outside the calibration wall is shown on the inside of the wall, in the same direction.
                Vector2 xz = new Vector2(position.x, position.z);
                float inside = parts.wallRadiusMetres - 0.2f;
                if (xz.magnitude > inside) xz = xz.normalized * inside;
                if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                Vector3 up = Mathf.Abs(Vector3.Dot(forward.normalized, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
                GameObject marker = Instantiate(captureCameraPrefab, camerasRoot, false);
                marker.name = $"Camera {i}";
                marker.transform.localPosition = new Vector3(xz.x, position.y, xz.y);
                marker.transform.localRotation = Quaternion.LookRotation(forward, up);
                if (marker.TryGetComponent(out CaptureCameraMarker m)) m.SetNumber(i + 1);
            }
            SetLayerRecursively(camerasRoot.gameObject, CalibrationLayer);
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }
    }
}
