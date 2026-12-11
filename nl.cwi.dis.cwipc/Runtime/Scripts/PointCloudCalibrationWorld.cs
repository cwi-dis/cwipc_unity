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
    /// computer is (ResetViewWording.Happiness). Everything else disappears: the scene, other participants, dialogs,
    /// the HUD. Later: the target footprints, the path and the capture cameras.
    ///
    /// Put it on the point cloud GameObject (in the samples: PointCloudPipeline, next to PointCloudResetView) and wire
    /// PointCloudResetView.begun to EnterCalibrationWorld() and PointCloudResetView.ended to LeaveCalibrationWorld().
    /// The calibration world's objects are children of this GameObject, so they are in capture coordinates and follow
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
        [Tooltip("Parent of the calibration world's objects, active only in the calibration world. Empty: created under this GameObject")]
        public Transform calibrationWorldRoot;
        [Tooltip("Objects whose renderers are also shown in the calibration world, for example the controllers (with their ray lines)")]
        public Transform[] alsoShowInCalibrationWorld = new Transform[0];

        [Header("World")]
        [Tooltip("Radius of the calibration world: where the calibration wall stands (metres)")]
        public float worldRadiusMetres = 3f;
        [Tooltip("Height of the calibration wall (metres); low, so the participant doesn't feel locked in")]
        public float wallHeightMetres = 1.1f;
        [Tooltip("Radius of the outermost floor ring (metres)")]
        public float floorRadiusMetres = 2.5f;
        [Tooltip("Distance between the floor's rings (metres), so the participant can judge distances")]
        public float floorRingSpacingMetres = 0.5f;
        [Tooltip("Width of the floor's lines (metres)")]
        public float floorLineWidthMetres = 0.01f;

        [Tooltip("Length of the lines that show a capture camera's viewing direction (metres)")]
        public float cameraViewLineMetres = 0.6f;

        [Header("Instruction panel")]
        [Tooltip("Minimum size of the instruction panel (metres); it grows with the text")]
        public Vector2 panelSizeMetres = new Vector2(1.6f, 0.45f);
        [Tooltip("Margin around the text on the instruction panel (metres)")]
        public float panelMarginMetres = 0.1f;
        [Tooltip("Height of the centre of the instruction panel above the floor (metres)")]
        public float panelHeightMetres = 0.8f;
        [Tooltip("Text size on the instruction panel")]
        public float panelCharacterSize = 0.03f;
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
        readonly List<LineRenderer> floorLines = new List<LineRenderer>();
        readonly List<Material> materials = new List<Material>();
        Material lineMaterial, wallMaterial, panelMaterial, cameraMaterial;
        Transform camerasRoot, floorRoot;
        int shownCameraSetupKey = -1;
        Transform panel;
        Transform panelBackground;
        TextMesh panelText;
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
            if (calibrationWorldRoot == null)
            {
                var go = new GameObject("CalibrationWorld");
                go.transform.SetParent(transform, false);
                calibrationWorldRoot = go.transform;
            }
            lineMaterial = NewMaterial();
            wallMaterial = NewMaterial();
            panelMaterial = NewMaterial();
            cameraMaterial = NewMaterial();
            cameraMaterial.color = new Color(0.15f, 0.15f, 0.15f);
            camerasRoot = new GameObject("CaptureCameras").transform;
            camerasRoot.SetParent(calibrationWorldRoot, false);
            BuildFloor();
            BuildWall();
            BuildPanel();
            SetLayerRecursively(calibrationWorldRoot.gameObject, CalibrationLayer);
            calibrationWorldRoot.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            foreach (var m in materials) if (m != null) Destroy(m);
        }

        /// <summary>Show only the calibration world. Normally called from PointCloudResetView.begun.</summary>
        public void EnterCalibrationWorld()
        {
            if (leaving != null)
            {
                // A new reset view during the "done" moment of the previous one: stay.
                StopCoroutine(leaving);
                leaving = null;
            }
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
            bool good = resetView != null && resetView.Ending == ResetViewEnding.ReachedGoodEnough;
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
            if (InCalibrationWorld) UpdatePresentation(Time.deltaTime);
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
            if (floorRoot != null && floorRoot.gameObject.activeSelf != placed) floorRoot.gameObject.SetActive(placed);
            if (camerasRoot != null && camerasRoot.gameObject.activeSelf != placed) camerasRoot.gameObject.SetActive(placed);
            UpdatePanelText();
            UpdatePanelPosition(deltaTime);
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
            Color lines = c; lines.a = 0.9f;
            foreach (var l in floorLines) l.startColor = l.endColor = lines;
            Color wall = c; wall.a = 0.35f;
            wallMaterial.color = wall;
            // The panel stays dark behind light text, for contrast; both take on a tint of the happiness colour.
            Color.RGBToHSV(c, out float h, out float s, out float v);
            Color back = Color.HSVToRGB(h, s * 0.8f, 0.18f); back.a = 0.9f;
            panelMaterial.color = back;
            if (panelText != null) panelText.color = Color.HSVToRGB(h, s * 0.3f, 1f);
        }

        // ── Instruction panel ───────────────────────────────────────────────────────

        void UpdatePanelText()
        {
            if (panelText == null || resetView == null) return;
            string s;
            if (resetView.ResetViewRunning)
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
                s = resetView.Ending == ResetViewEnding.ReachedGoodEnough ? ResetViewWording.InstructionText(InstructionId.Done) : "";
            }
            if (panelText.text == s) return;
            panelText.text = s;
            // Size the background to the text (in the panel's own coordinates: the text has no scale or rotation).
            Vector3 textSize = panelText.GetComponent<MeshRenderer>().localBounds.size;
            panelBackground.localScale = new Vector3(
                Mathf.Max(panelSizeMetres.x, textSize.x + 2 * panelMarginMetres),
                Mathf.Max(panelSizeMetres.y, textSize.y + 2 * panelMarginMetres), 1);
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
            float r = worldRadiusMetres - 0.05f;
            Vector2 spot;
            float pd = Vector2.Dot(p, d);
            float disc = pd * pd - (p.sqrMagnitude - r * r);
            if (p.magnitude < r && disc >= 0)
            {
                spot = p + d * (-pd + Mathf.Sqrt(disc));
            }
            else
            {
                spot = p + d * panelFallbackDistanceMetres;
            }
            panel.localPosition = new Vector3(spot.x, panelHeightMetres, spot.y);
            // Face the participant (horizontally).
            Vector3 toHmd = new Vector3(p.x - spot.x, 0, p.y - spot.y);
            if (toHmd.sqrMagnitude > 1e-6f) panel.localRotation = Quaternion.LookRotation(-toHmd, Vector3.up);
        }

        // ── Capture cameras ─────────────────────────────────────────────────────────

        /// <summary>Show the capture cameras of the reset view's capture setup; rebuilt when the setup changes
        /// (it is read from the capturer, which may only be running some time after the reset view began).</summary>
        void UpdateCameraMarkers()
        {
            if (resetView == null || camerasRoot == null) return;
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
                float inside = worldRadiusMetres - 0.2f;
                if (xz.magnitude > inside) xz = xz.normalized * inside;
                BuildCameraMarker(i, new Vector3(xz.x, position.y, xz.y), forward);
            }
            SetLayerRecursively(camerasRoot.gameObject, CalibrationLayer);
        }

        void BuildCameraMarker(int index, Vector3 position, Vector3 forward)
        {
            var marker = new GameObject($"Camera {index}").transform;
            marker.SetParent(camerasRoot, false);
            marker.localPosition = position;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            Vector3 up = Mathf.Abs(Vector3.Dot(forward.normalized, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
            marker.localRotation = Quaternion.LookRotation(forward, up);

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(marker, false);
            body.transform.localScale = new Vector3(0.12f, 0.05f, 0.07f);
            var mr = body.GetComponent<MeshRenderer>();
            mr.sharedMaterial = cameraMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // Four lines along the edges of the field of view (about 75 x 60 degrees), in the marker's coordinates.
            float l = cameraViewLineMetres;
            float hx = Mathf.Tan(37.5f * Mathf.Deg2Rad) * l, hy = Mathf.Tan(30f * Mathf.Deg2Rad) * l;
            var corners = new[] { new Vector3(-hx, -hy, l), new Vector3(hx, -hy, l), new Vector3(hx, hy, l), new Vector3(-hx, hy, l) };
            for (int c = 0; c < 4; c++)
            {
                var go = new GameObject($"View {c}");
                go.transform.SetParent(marker, false);
                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.SetPositions(new[] { Vector3.zero, corners[c] });
                line.widthMultiplier = 0.005f;
                line.material = lineMaterial;
                line.startColor = new Color(1, 1, 1, 0.8f);
                line.endColor = new Color(1, 1, 1, 0.1f);
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
            }
        }

        // ── Building ────────────────────────────────────────────────────────────────

        Material NewMaterial()
        {
            // Sprites/Default: unlit, transparent, both sides, vertex colours; works in URP and the built-in pipeline.
            var m = new Material(Shader.Find("Sprites/Default"));
            materials.Add(m);
            return m;
        }

        void BuildFloor()
        {
            var floor = new GameObject("Floor");
            floor.transform.SetParent(calibrationWorldRoot, false);
            floorRoot = floor.transform;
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
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.alignment = LineAlignment.TransformZ;
            // TransformZ alignment faces the line along the transform's Z; rotate so the lines lie flat on the floor.
            go.transform.localRotation = Quaternion.Euler(90, 0, 0);
            // The rotation also turns the points: give them in the rotated frame (x stays, capture z becomes local y).
            var flat = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) flat[i] = new Vector3(points[i].x, points[i].z, 0);
            line.SetPositions(flat);
            floorLines.Add(line);
        }

        void BuildWall()
        {
            const int segments = 96;
            var vertices = new Vector3[(segments + 1) * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = 2 * Mathf.PI * i / segments;
                var p = new Vector3(Mathf.Sin(a) * worldRadiusMetres, 0, Mathf.Cos(a) * worldRadiusMetres);
                vertices[2 * i] = p;
                vertices[2 * i + 1] = p + Vector3.up * wallHeightMetres;
                if (i < segments)
                {
                    int t = 6 * i, v = 2 * i;
                    triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                    triangles[t + 3] = v + 2; triangles[t + 4] = v + 1; triangles[t + 5] = v + 3;
                }
            }
            var mesh = new Mesh { name = "CalibrationWall", vertices = vertices, triangles = triangles };
            mesh.RecalculateBounds();
            var go = new GameObject("CalibrationWall");
            go.transform.SetParent(calibrationWorldRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = wallMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        void BuildPanel()
        {
            var go = new GameObject("InstructionPanel");
            go.transform.SetParent(calibrationWorldRoot, false);
            panel = go.transform;

            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            back.name = "Background";
            Destroy(back.GetComponent<Collider>());
            back.transform.SetParent(panel, false);
            back.transform.localScale = new Vector3(panelSizeMetres.x, panelSizeMetres.y, 1);
            panelBackground = back.transform;
            var mr = back.GetComponent<MeshRenderer>();
            mr.sharedMaterial = panelMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(panel, false);
            // The panel's front faces -Z (towards the participant); the text sits just in front of the background.
            textGo.transform.localPosition = new Vector3(0, 0, -0.01f);
            panelText = textGo.AddComponent<TextMesh>();
            panelText.anchor = TextAnchor.MiddleCenter;
            panelText.alignment = TextAlignment.Center;
            panelText.fontSize = 64;
            panelText.characterSize = panelCharacterSize;
            panelText.richText = true;
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }
    }
}
