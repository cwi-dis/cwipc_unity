using UnityEngine;
using UnityEngine.Events;
#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif

namespace Cwipc
{
    using Timestamp = System.Int64;

    /// <summary>
    /// Head detector (#106): periodically finds the head and the body's forward direction (#113) in the
    /// captured point cloud (through IPointCloudPositionProvider.DetectBody()), converts them to world
    /// coordinates and writes them as stats records, optionally together with the position of another Transform (for example the
    /// player camera) so the two can be compared without aligning separate files.
    ///
    /// Enable or disable the component to switch detection on or off. The detection itself runs on a
    /// worker thread, one at a time; the results are applied on the main thread.
    /// </summary>
    public class HeadDetector : MonoBehaviour
    {
        [Tooltip("GameObject with the point cloud pipeline (an IPointCloudPositionProvider). Empty: this GameObject and its children")]
        public GameObject pointCloudPipeline;
        [Tooltip("Transform of the rendered point cloud (the GameObject of its PointCloudRenderer). Empty: the renderer found under the pipeline")]
        public Transform pointCloudTransform;
        [Tooltip("Optional: Transform whose world position goes into the same record, for example the player camera")]
        public Transform compareWith;
        [Tooltip("Seconds between detections")]
        public float detectionInterval = 0.2f;
        [Tooltip("Voxelize with an octree split first (cwipc_downsample with a positive voxel size). Off: a single VoxelGrid, faster for one person, but it can overflow on large captures")]
        public bool octreeVoxelization = false;
        [Tooltip("Write a stats record for every detection")]
        public bool writeStats = true;
        [Tooltip("Emitted after every detection: world position of the detected head (centroid) and confidence. For example HeadIndicator.Show")]
        public UnityEvent<Vector3, float> headDetected;
        [Tooltip("Emitted after every detection: the DetectedBody in local coordinates of the point cloud (pointCloudTransform), as DetectBody() returned it. For example PointCloudSelfCalibration.AddDetection")]
        public UnityEvent<DetectedBody> bodyDetected;

        [Header("Introspection (for debugging)")]
        [SerializeField] Vector3 worldCentroid;
        [SerializeField] Vector3 worldTop;
        [SerializeField] float confidence;
        [SerializeField] Vector3 worldForward;
        [SerializeField] float forwardConfidence;
        [SerializeField] Timestamp timestamp;
        [SerializeField] string diagnostics;
        [SerializeField] float detectionDurationMs;

        IPointCloudPositionProvider provider;
        System.Threading.Tasks.Task<(DetectedBody?, float)> pending;
        Matrix4x4 pendingMatrix;
        Vector3? pendingCompare;
        Vector3? compareAtStart;
        bool warnedAboutException = false;
        float nextDetectionTime;
        bool haveDetection = false;
        static int instanceCounter = 0;
        int instanceNumber = instanceCounter++;

        public string Name()
        {
            return $"{GetType().Name}#{instanceNumber}";
        }

        void Update()
        {
            if (pending != null)
            {
                if (!pending.IsCompleted) return;
                Apply();
            }
            if (Time.time < nextDetectionTime) return;
            nextDetectionTime = Time.time + detectionInterval;
            if (provider == null && !FindProvider()) return;
            // Sampled now, on the main thread, as close as possible to the point cloud the detection
            // takes (the capturer's most recent one).
            pendingMatrix = pointCloudTransform.localToWorldMatrix;
            pendingCompare = compareWith != null ? compareWith.position : (Vector3?)null;
            var p = provider;
            bool octree = octreeVoxelization;
            // Off the main thread: voxelizing takes several milliseconds, a large part of a VR frame (#106).
            pending = System.Threading.Tasks.Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                DetectedBody? rv = p.DetectBody(octree);
                return (rv, (float)sw.Elapsed.TotalMilliseconds);
            });
        }

        void Apply()
        {
            var task = pending;
            pending = null;
            if (task.IsFaulted)
            {
                if (!warnedAboutException)
                {
                    Debug.LogError($"{Name()}: DetectBody() failed: {task.Exception?.InnerException}");
                    warnedAboutException = true;
                }
                return;
            }
            var (result, durationMs) = task.Result;
            detectionDurationMs = durationMs;
            if (result == null) return;
            DetectedBody body = result.Value;
            DetectedHead head = body.head;
            // The capturer may be slower than detectionInterval: report each point cloud once.
            if (haveDetection && head.timestamp == timestamp) return;
            haveDetection = true;
            timestamp = head.timestamp;
            confidence = head.confidence;
            diagnostics = body.diagnostics;
            forwardConfidence = body.forwardConfidence;
            worldForward = pendingMatrix.MultiplyVector(body.forward);
            worldForward.y = 0;
            worldForward = worldForward.normalized;
            worldCentroid = pendingMatrix.MultiplyPoint3x4(head.centroid);
            worldTop = pendingMatrix.MultiplyPoint3x4(head.top);
            compareAtStart = pendingCompare;
#if !VRT_WITHOUT_STATS
            if (writeStats)
            {
                string msg = $"pc_ts={head.timestamp}, confidence={Statistics.Num(confidence, 2)}, " +
                    $"head_x={Statistics.Num(worldCentroid.x, 3)}, head_y={Statistics.Num(worldCentroid.y, 3)}, head_z={Statistics.Num(worldCentroid.z, 3)}, " +
                    $"top_y={Statistics.Num(worldTop.y, 3)}, " +
                    $"forward_confidence={Statistics.Num(forwardConfidence, 2)}, forward_x={Statistics.Num(worldForward.x, 3)}, forward_z={Statistics.Num(worldForward.z, 3)}";
                if (pendingCompare.HasValue)
                {
                    Vector3 c = pendingCompare.Value;
                    msg += $", compare_x={Statistics.Num(c.x, 3)}, compare_y={Statistics.Num(c.y, 3)}, compare_z={Statistics.Num(c.z, 3)}";
                }
                msg += $", {body.diagnostics}, detection_ms={Statistics.Num(detectionDurationMs, 1)}";
                Statistics.Output(Name(), msg);
            }
#endif
            headDetected?.Invoke(worldCentroid, confidence);
            bodyDetected?.Invoke(body);
        }

        bool FindProvider()
        {
            GameObject go = pointCloudPipeline != null ? pointCloudPipeline : gameObject;
            provider = go.GetComponentInChildren<IPointCloudPositionProvider>();
            if (provider == null) return false;
            if (pointCloudTransform == null)
            {
                PointCloudRenderer renderer = go.GetComponentInChildren<PointCloudRenderer>();
                pointCloudTransform = renderer != null ? renderer.transform : go.transform;
            }
            return true;
        }

        void OnDrawGizmos()
        {
            if (!haveDetection) return;
            Gizmos.color = Color.HSVToRGB(Mathf.Clamp01(confidence) / 3f, 1f, 1f); // red, yellow, green, like HeadIndicator
            Gizmos.DrawWireSphere(worldCentroid, 0.12f); // same as HeadIndicator.radius
            Gizmos.DrawLine(worldCentroid, worldTop);
            if (worldForward != Vector3.zero)
            {
                // Forward arrow at chest height, coloured by its own confidence.
                Gizmos.color = Color.HSVToRGB(Mathf.Clamp01(forwardConfidence) / 3f, 1f, 1f);
                Vector3 chest = worldCentroid + Vector3.down * 0.4f;
                Vector3 tip = chest + worldForward * 0.5f;
                Gizmos.DrawLine(chest, tip);
                Vector3 side = Vector3.Cross(Vector3.up, worldForward) * 0.08f;
                Gizmos.DrawLine(tip, tip - worldForward * 0.1f + side);
                Gizmos.DrawLine(tip, tip - worldForward * 0.1f - side);
            }
            if (compareAtStart.HasValue)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(worldCentroid, compareAtStart.Value);
            }
        }
    }
}
