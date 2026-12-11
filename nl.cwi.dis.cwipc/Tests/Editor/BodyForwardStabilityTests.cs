using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// BodyForwardStability (#112), with the forward directions of the live test of 2026-12-11 (beelzebub, second
    /// reset view run): arms being raised, then held.
    /// </summary>
    public class BodyForwardStabilityTests
    {
        const float MaxAngle = 10f;
        const float MinTime = 0.5f;

        static DetectedBody Body(float x, float z, float confidence = 1f) => new DetectedBody
        {
            forward = new Vector3(x, 0, z).normalized,
            forwardConfidence = confidence,
        };

        static DetectedBody NoForward() => new DetectedBody { forwardConfidence = 0 };

        [Test]
        public void RaisingArmsIsNotStable()
        {
            var s = new BodyForwardStability();
            // 7.5 .. 8.1 s: the forward swings from 31 to 7.5 degrees while the arms come up.
            Assert.IsFalse(s.Add(Body(0.517f, 0.856f), 7.5f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(0.314f, 0.950f), 7.7f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(0.241f, 0.971f), 7.9f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(0.131f, 0.991f), 8.1f, MaxAngle, MinTime));
        }

        [Test]
        public void HeldArmsBecomeStable()
        {
            var s = new BodyForwardStability();
            // 34 .. 35 s: the forward stays within a few degrees.
            Assert.IsFalse(s.Add(Body(-0.119f, 0.993f), 34.0f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(-0.080f, 0.997f), 34.2f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(-0.060f, 0.998f), 34.4f, MaxAngle, MinTime));
            Assert.IsTrue(s.Add(Body(-0.056f, 0.998f), 34.6f, MaxAngle, MinTime));
            Assert.IsTrue(s.Add(Body(-0.047f, 0.999f), 34.8f, MaxAngle, MinTime));
        }

        [Test]
        public void DetectionWithoutForwardStartsOver()
        {
            var s = new BodyForwardStability();
            s.Add(Body(0, 1), 1.0f, MaxAngle, MinTime);
            Assert.IsTrue(s.Add(Body(0, 1), 1.6f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(NoForward(), 1.8f, MaxAngle, MinTime));
            Assert.IsFalse(s.Add(Body(0, 1), 2.0f, MaxAngle, MinTime));
            Assert.IsTrue(s.Add(Body(0, 1), 2.6f, MaxAngle, MinTime));
        }

        [Test]
        public void OldTurnOutsideTheWindowDoesntCount()
        {
            var s = new BodyForwardStability();
            s.Add(Body(1, 0), 1.0f, MaxAngle, MinTime);   // 90 degrees off, but long ago
            s.Add(Body(0, 1), 1.2f, MaxAngle, MinTime);
            s.Add(Body(0, 1), 1.5f, MaxAngle, MinTime);
            Assert.IsTrue(s.Add(Body(0, 1), 1.8f, MaxAngle, MinTime));
        }
    }
}
