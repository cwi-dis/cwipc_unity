using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// Shows a detected head (#106): three circles along the major axes, coloured by confidence
    /// (red 0, yellow 0.5, green 1). Visible in the Scene view and the Game view, also in a build.
    /// Wire HeadDetector.headDetected to Show() in the Inspector.
    /// </summary>
    public class HeadIndicator : MonoBehaviour
    {
        [Tooltip("Radius of the circles, in meters")]
        public float radius = 0.12f;
        [Tooltip("Line width, in meters")]
        public float lineWidth = 0.005f;
        [Tooltip("Hide the indicator if no head was reported for this many seconds")]
        public float hideAfter = 1.0f;
        const int segments = 48;

        LineRenderer[] circles;
        Material material;
        float lastShown = float.MinValue;

        void Awake()
        {
            // Sprites/Default works in both the built-in render pipeline and URP.
            material = new Material(Shader.Find("Sprites/Default"));
            circles = new LineRenderer[3];
            for (int c = 0; c < 3; c++)
            {
                var go = new GameObject($"Circle{c}");
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.positionCount = segments;
                lr.sharedMaterial = material;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                circles[c] = lr;
            }
            UpdateGeometry();
            SetVisible(false);
        }

        void UpdateGeometry()
        {
            for (int c = 0; c < 3; c++)
            {
                var lr = circles[c];
                lr.startWidth = lr.endWidth = lineWidth;
                for (int i = 0; i < segments; i++)
                {
                    float a = 2 * Mathf.PI * i / segments;
                    float u = radius * Mathf.Cos(a);
                    float v = radius * Mathf.Sin(a);
                    Vector3 p = c == 0 ? new Vector3(u, v, 0) : c == 1 ? new Vector3(u, 0, v) : new Vector3(0, u, v);
                    lr.SetPosition(i, p);
                }
            }
        }

        void SetVisible(bool visible)
        {
            foreach (var lr in circles) lr.enabled = visible;
        }

        /// <summary>
        /// Show the indicator at a world position, coloured by confidence (0..1).
        /// Signature matches HeadDetector.headDetected.
        /// </summary>
        public void Show(Vector3 position, float confidence)
        {
            // Not before Awake(): an inactive indicator (as in cwipc_avatar_self_xr) still gets the event.
            if (circles == null) return;
            transform.position = position;
            // Hue 0 (red) to 1/3 (green): yellow halfway, easier to read than a red-green blend.
            Color color = Color.HSVToRGB(Mathf.Clamp01(confidence) / 3f, 1f, 1f);
            foreach (var lr in circles)
            {
                lr.startColor = lr.endColor = color;
            }
            SetVisible(true);
            lastShown = Time.time;
        }

        void Update()
        {
            if (hideAfter > 0 && Time.time - lastShown > hideAfter && circles[0].enabled)
            {
                SetVisible(false);
            }
        }

        void OnValidate()
        {
            // Only once Awake() has made the circles: in edit mode circles can be an empty or stale array.
            if (Application.isPlaying && circles != null && circles.Length == 3 && circles[0] != null) UpdateGeometry();
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
