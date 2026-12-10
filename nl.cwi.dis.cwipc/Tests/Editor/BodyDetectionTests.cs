using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// BodyDetection on synthetic point clouds (#113). The body is built from surfaces (rings and
    /// ellipses with an outward normal) in cwipc coordinates, facing angle theta around Y (0 = facing +Z,
    /// positive = turned to the body's own left), then voxelized to 1 cm like the real pipeline.
    /// "Front-only" keeps only the surface points whose normal faces the single camera, like a capture with
    /// one camera, but without occlusion: hidden arms are checked against the cwipc_test poses/single
    /// recording instead.
    /// </summary>
    public class BodyDetectionTests
    {
        const float headTop = 1.75f;
        static readonly Vector3 cameraAtFront = new Vector3(0, 0.3f, 1).normalized; // camera at +Z, a bit higher

        struct SurfacePoint
        {
            public Vector3 position;
            public Vector3 normal;
        }

        class Body
        {
            public List<SurfacePoint> points = new List<SurfacePoint>();
            readonly Vector3 forward;
            readonly Vector3 right;

            public Body(float thetaDegrees)
            {
                float t = thetaDegrees * Mathf.Deg2Rad;
                forward = new Vector3(Mathf.Sin(t), 0, Mathf.Cos(t));
                right = new Vector3(forward.z, 0, -forward.x);
            }

            /// <summary>A horizontal ellipse at height y, centred at (along right, along forward).</summary>
            void Ellipse(float y, float atRight, float atForward, float halfRight, float halfForward)
            {
                int n = 400;
                for (int i = 0; i < n; i++)
                {
                    float a = 2 * Mathf.PI * i / n;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    Vector3 pos = right * (atRight + halfRight * c) + forward * (atForward + halfForward * s);
                    pos.y = y;
                    Vector3 normal = (right * (c / halfRight) + forward * (s / halfForward)).normalized;
                    points.Add(new SurfacePoint { position = pos, normal = normal });
                }
            }

            public Body Standing()
            {
                for (float y = 0; y <= headTop + 0.0001f; y += 0.01f)
                {
                    if (y > headTop - 0.23f) Ellipse(y, 0, 0, 0.08f, 0.10f);            // head
                    else if (y > headTop - 0.28f) Ellipse(y, 0, 0, 0.06f, 0.06f);       // neck
                    else if (y > 0.8f) Ellipse(y, 0, 0, 0.22f, 0.12f);                  // torso
                    else { Ellipse(y, -0.1f, 0, 0.08f, 0.08f); Ellipse(y, 0.1f, 0, 0.08f, 0.08f); } // legs
                }
                return this;
            }

            public Body ArmsDown()
            {
                for (float y = headTop - 0.85f; y <= headTop - 0.3f; y += 0.01f)
                {
                    Ellipse(y, -0.27f, 0, 0.05f, 0.05f);
                    Ellipse(y, 0.27f, 0, 0.05f, 0.05f);
                }
                return this;
            }

            /// <summary>Both arms (or one) stretched forward horizontally at shoulder height.</summary>
            public Body ArmsForward(bool left = true, bool rightArm = true)
            {
                float y0 = headTop - 0.32f;
                const float radius = 0.045f;
                for (float along = 0.1f; along <= 0.65f; along += 0.01f)
                {
                    for (int i = 0; i < 60; i++)
                    {
                        float a = 2 * Mathf.PI * i / 60;
                        Vector3 normal = right * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                        foreach (float side in new[] { -0.19f, 0.19f })
                        {
                            if (side < 0 && !left) continue;
                            if (side > 0 && !rightArm) continue;
                            Vector3 pos = right * side + forward * along + Vector3.up * y0 + normal * radius;
                            points.Add(new SurfacePoint { position = pos, normal = normal });
                        }
                    }
                }
                return this;
            }

            /// <summary>Voxelized to 1 cm; frontOnly: only the points whose normal faces camera.</summary>
            public List<cwipc.point> Capture(Vector3? camera)
            {
                var seen = new HashSet<(int, int, int)>();
                var rv = new List<cwipc.point>();
                foreach (var sp in points)
                {
                    if (camera.HasValue && Vector3.Dot(sp.normal, camera.Value) <= 0) continue;
                    var key = (Mathf.FloorToInt(sp.position.x / 0.01f), Mathf.FloorToInt(sp.position.y / 0.01f), Mathf.FloorToInt(sp.position.z / 0.01f));
                    if (!seen.Add(key)) continue;
                    rv.Add(new cwipc.point { x = sp.position.x, y = sp.position.y, z = sp.position.z });
                }
                return rv;
            }
        }

        /// <summary>Expected forward in Unity coordinates (X mirrored).</summary>
        static Vector3 Expected(float thetaDegrees)
        {
            float t = thetaDegrees * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Sin(t), 0, Mathf.Cos(t));
        }

        static DetectedBody Detect(List<cwipc.point> pts)
        {
            using var arr = new NativeArray<cwipc.point>(pts.ToArray(), Allocator.Temp);
            DetectedBody? rv = BodyDetection.Detect(arr, 1234);
            Assert.IsNotNull(rv);
            Debug.Log($"BodyDetectionTests: forward={rv.Value.forward}, forwardConfidence={rv.Value.forwardConfidence}, {rv.Value.diagnostics}");
            return rv.Value;
        }

        static void AssertDirection(Vector3 expected, Vector3 actual, float maxDegrees)
        {
            float angle = Vector3.Angle(expected, actual);
            Assert.Less(angle, maxDegrees, $"forward {actual} is {angle:F1} degrees from {expected}");
        }

        [Test]
        public void EmptyPointCloudGivesNull()
        {
            using var arr = new NativeArray<cwipc.point>(0, Allocator.Temp);
            Assert.IsNull(BodyDetection.Detect(arr, 0));
        }

        [Test]
        public void HeadIsTheSameAsHeadDetection()
        {
            var pts = new Body(0).Standing().Capture(null);
            DetectedBody b = Detect(pts);
            using var arr = new NativeArray<cwipc.point>(pts.ToArray(), Allocator.Temp);
            DetectedHead h = HeadDetection.Detect(arr, 1234).Value;
            Assert.AreEqual(h.centroid, b.head.centroid);
            Assert.AreEqual(h.confidence, b.head.confidence);
            Assert.AreEqual(1234, b.head.timestamp);
        }

        static readonly Vector3 towardsCameraAtFront = new Vector3(0, 0, 1); // Unity coordinates

        [Test]
        public void FrontOnlyArmsForwardFacingTheCamera()
        {
            DetectedBody b = Detect(new Body(0).Standing().ArmsForward().Capture(cameraAtFront));
            StringAssert.Contains("forward_method=arms_forward,", b.diagnostics);
            AssertDirection(Expected(0), b.forward, 5);
            Assert.Greater(b.forwardConfidence, 0.8f);
            Assert.IsTrue(b.armsOnBothSides);
            Assert.AreEqual(PoseGuidance.Ok, BodyDetection.Guidance(b, towardsCameraAtFront));
        }

        [Test]
        public void AllAroundArmsForward()
        {
            DetectedBody b = Detect(new Body(120).Standing().ArmsForward().Capture(null));
            StringAssert.Contains("forward_method=arms_forward,", b.diagnostics);
            AssertDirection(Expected(120), b.forward, 5);
            // A closed loop around the torso is less elongated than the front-only arc: lower shell confidence.
            Assert.Greater(b.forwardConfidence, 0.5f);
        }

        [Test]
        public void ArmsDownGivesNoForward()
        {
            // Also what facing away with arms forward looks like with one camera (the arms are hidden),
            // which this synthetic capture can't show: it has no occlusion.
            DetectedBody b = Detect(new Body(0).Standing().ArmsDown().Capture(cameraAtFront));
            StringAssert.Contains("forward_method=no_arms", b.diagnostics);
            Assert.AreEqual(0, b.forwardConfidence);
            Assert.AreEqual(Vector3.zero, b.forward);
            Assert.AreEqual(Vector3.zero, b.armDirection);
            Assert.AreEqual(PoseGuidance.ArmsForward, BodyDetection.Guidance(b, towardsCameraAtFront));
        }

        [Test]
        public void OneArmForwardIsNotArmsForward()
        {
            DetectedBody b = Detect(new Body(0).Standing().ArmsForward(left: false).Capture(cameraAtFront));
            StringAssert.Contains("forward_method=arms_not_forward", b.diagnostics);
            Assert.AreEqual(0, b.forwardConfidence);
            Assert.IsFalse(b.armsOnBothSides);
            Assert.AreEqual(PoseGuidance.BothArms, BodyDetection.Guidance(b, towardsCameraAtFront));
        }

        [Test]
        public void TurnedLeftWithTheFarArmHiddenSaysTurnRight()
        {
            // Positive theta is turned to the user's own left. One camera sees only the near arm (emulated
            // with one arm: the synthetic capture has no occlusion).
            DetectedBody b = Detect(new Body(70).Standing().ArmsForward(left: false).Capture(cameraAtFront));
            Assert.AreEqual(0, b.forwardConfidence);
            Assert.AreEqual(PoseGuidance.TurnRight, BodyDetection.Guidance(b, towardsCameraAtFront));
        }

        [Test]
        public void TurnedRightWithTheFarArmHiddenSaysTurnLeft()
        {
            DetectedBody b = Detect(new Body(-70).Standing().ArmsForward(rightArm: false).Capture(cameraAtFront));
            Assert.AreEqual(0, b.forwardConfidence);
            Assert.AreEqual(PoseGuidance.TurnLeft, BodyDetection.Guidance(b, towardsCameraAtFront));
        }

        [Test]
        public void SlightlyTurnedWithBothArmsSaysWhichWay()
        {
            // Both arms forward, so forward is found, but too far from the desired direction.
            DetectedBody b = Detect(new Body(-35).Standing().ArmsForward().Capture(null));
            Assert.Greater(b.forwardConfidence, 0.5f);
            AssertDirection(Expected(-35), b.forward, 5);
            Assert.AreEqual(PoseGuidance.TurnLeft, BodyDetection.Guidance(b, towardsCameraAtFront));
            Assert.AreEqual(PoseGuidance.Ok, BodyDetection.Guidance(b, Expected(-30)));
        }

        [Test]
        public void GuidanceWithoutBody()
        {
            Assert.AreEqual(PoseGuidance.NoBody, BodyDetection.Guidance(null, towardsCameraAtFront));
        }

        [Test]
        public void HeadOnlyGivesNoForward()
        {
            var pts = new List<cwipc.point>();
            for (float y = headTop - 0.23f; y <= headTop; y += 0.01f)
                for (int i = 0; i < 60; i++)
                {
                    float a = 2 * Mathf.PI * i / 60;
                    pts.Add(new cwipc.point { x = 0.09f * Mathf.Cos(a), y = y, z = 0.09f * Mathf.Sin(a) });
                }
            DetectedBody b = Detect(pts);
            StringAssert.Contains("forward_method=no_arms", b.diagnostics);
            Assert.AreEqual(0, b.forwardConfidence);
            Assert.AreEqual(Vector3.zero, b.forward);
        }

        class HeadOnlyProvider : IPointCloudPositionProvider
        {
            public Vector3? GetPosition() => null;
            public int GetCameraCount() => 1;
            public DetectedHead? DetectHead(bool octreeVoxelization = false) =>
                new DetectedHead { timestamp = 42, confidence = 0.9f, diagnostics = "slab_spread=0.050" };
        }

        [Test]
        public void DefaultDetectBodyWrapsDetectHead()
        {
            // Providers that only implement DetectHead() (VR2Gather's PointCloudPipelineSelf, for now).
            IPointCloudPositionProvider p = new HeadOnlyProvider();
            DetectedBody? b = p.DetectBody();
            Assert.IsNotNull(b);
            Assert.AreEqual(42, b.Value.head.timestamp);
            Assert.AreEqual(0, b.Value.forwardConfidence);
            StringAssert.Contains("forward_method=unsupported", b.Value.diagnostics);
        }
    }
}
