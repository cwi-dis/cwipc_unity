using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// CalibrationFit with synthetic samples (#112): a participant at known places in capture coordinates, seen by an
    /// HMD through a known calibration transform, with optional noise and outliers.
    /// </summary>
    public class CalibrationFitTests
    {
        static CalibrationSample Sample(float trueYaw, Vector3 trueOffset, Vector3 eye, float facing,
            float noiseDistance = 0, float noiseAngle = 0, float weight = 1)
        {
            Vector3 forward = Quaternion.Euler(0, facing, 0) * Vector3.forward;
            Quaternion r = Quaternion.Euler(0, trueYaw, 0);
            Vector3 hmd = r * eye + trueOffset;
            hmd += new Vector3(Random.Range(-noiseDistance, noiseDistance), Random.Range(-noiseDistance, noiseDistance), Random.Range(-noiseDistance, noiseDistance));
            Vector3 hmdForward = Quaternion.Euler(0, Random.Range(-noiseAngle, noiseAngle), 0) * (r * forward);
            return new CalibrationSample { eye = eye, forward = forward, hmdPosition = hmd, hmdForward = hmdForward, weight = weight };
        }

        // The Y part: the HMD's floor 4 cm higher than the capture floor, as seen live on 2026-12-10.
        static readonly Vector3 offset = new Vector3(0.4f, -0.04f, -1.3f);

        [SetUp]
        public void SetUp()
        {
            Random.InitState(112);
        }

        [Test]
        public void NoSamplesGivesNull()
        {
            Assert.IsNull(new CalibrationFit().Estimate());
        }

        [Test]
        public void ZeroWeightIsIgnored()
        {
            var fit = new CalibrationFit();
            fit.Add(Sample(30, offset, new Vector3(0, 1.6f, 1.5f), 180, weight: 0));
            Assert.AreEqual(0, fit.Count);
        }

        [Test]
        public void OneSampleGivesTheTransformButIsNotAgreed()
        {
            var fit = new CalibrationFit();
            fit.Add(Sample(30, offset, new Vector3(0.1f, 1.6f, 1.5f), 170));
            var e = fit.Estimate().Value;
            Assert.AreEqual(30, e.yaw, 0.01f);
            Assert.AreEqual(offset.x, e.offset.x, 0.001f);
            Assert.AreEqual(offset.z, e.offset.z, 0.001f);
            Assert.AreEqual(offset.y, e.offset.y, 0.001f);
            Assert.IsFalse(e.agreed, "one sample is below minInliers");
        }

        [Test]
        public void NoisySamplesAgree()
        {
            var fit = new CalibrationFit();
            for (int i = 0; i < 10; i++)
                fit.Add(Sample(-75, offset, new Vector3(Random.Range(-0.3f, 0.3f), 1.6f, Random.Range(1.2f, 1.8f)), 180 + Random.Range(-20f, 20f), 0.03f, 3));
            var e = fit.Estimate().Value;
            Assert.AreEqual(-75, e.yaw, 2);
            Assert.AreEqual(offset.x, e.offset.x, 0.03f);
            Assert.AreEqual(offset.z, e.offset.z, 0.03f);
            Assert.AreEqual(offset.y, e.offset.y, 0.03f);
            Assert.Less(e.residualHeight, 0.03f);
            Assert.AreEqual(10, e.inliers);
            Assert.IsTrue(e.agreed, $"residual {e.residualDistance} m, {e.residualAngle} deg");
        }

        [Test]
        public void OutliersAreDropped()
        {
            var fit = new CalibrationFit();
            for (int i = 0; i < 8; i++)
                fit.Add(Sample(10, offset, new Vector3(0, 1.6f, 1.5f), 180, 0.01f, 1));
            // A detection with the forward wrong by 90 degrees, and one with the head in the wrong place.
            fit.Add(Sample(100, offset, new Vector3(0, 1.6f, 1.5f), 180));
            var bad = Sample(10, offset, new Vector3(0, 1.6f, 1.5f), 180);
            bad.eye += new Vector3(0.6f, 0, 0);
            fit.Add(bad);
            var e = fit.Estimate().Value;
            Assert.AreEqual(10, e.samples);
            Assert.AreEqual(8, e.inliers);
            Assert.AreEqual(10, e.yaw, 1);
            Assert.AreEqual(offset.x, e.offset.x, 0.02f);
            Assert.AreEqual(offset.z, e.offset.z, 0.02f);
            Assert.IsTrue(e.agreed);
        }

        [Test]
        public void YawAroundHalfTurnDoesNotAverageToZero()
        {
            var fit = new CalibrationFit();
            fit.Add(Sample(178, offset, new Vector3(0, 1.6f, 1.5f), 180));
            fit.Add(Sample(-178, offset, new Vector3(0, 1.6f, 1.5f), 180));
            fit.Add(Sample(180, offset, new Vector3(0, 1.6f, 1.5f), 180));
            var e = fit.Estimate().Value;
            Assert.AreEqual(0, Mathf.DeltaAngle(180, e.yaw), 0.1f);
            Assert.AreEqual(3, e.inliers);
        }

        [Test]
        public void TooMuchNoiseIsNotAgreed()
        {
            var fit = new CalibrationFit();
            for (int i = 0; i < 10; i++)
                fit.Add(Sample(0, offset, new Vector3(0, 1.6f, 1.5f), 180, 0.15f, 15));
            Assert.IsFalse(fit.Estimate().Value.agreed);
        }

        [Test]
        public void WindowFollowsAChangedRig()
        {
            var fit = new CalibrationFit { windowSize = 5 };
            for (int i = 0; i < 5; i++) fit.Add(Sample(0, offset, new Vector3(0, 1.6f, 1.5f), 180));
            Vector3 moved = offset + new Vector3(0.5f, 0, 0);
            for (int i = 0; i < 5; i++) fit.Add(Sample(0, moved, new Vector3(0, 1.6f, 1.5f), 180));
            var e = fit.Estimate().Value;
            Assert.AreEqual(5, e.samples);
            Assert.AreEqual(moved.x, e.offset.x, 0.001f);
        }

        [Test]
        public void ApplyMapsEyeToHmd()
        {
            var fit = new CalibrationFit();
            Vector3 eye = new Vector3(-0.2f, 1.6f, 1.4f);
            var s = Sample(45, offset, eye, 200);
            fit.Add(s);
            var e = fit.Estimate().Value;
            Vector3 p = e.Apply(eye);
            Assert.AreEqual(s.hmdPosition.x, p.x, 0.001f);
            Assert.AreEqual(s.hmdPosition.z, p.z, 0.001f);
            Assert.AreEqual(s.hmdPosition.y, p.y, 0.001f);
        }

        [Test]
        public void EyeIsInFrontOfTheHeadCentroid()
        {
            var body = new DetectedBody
            {
                head = new DetectedHead { centroid = new Vector3(0, 1.65f, 1.5f), top = new Vector3(0, 1.75f, 1.5f), confidence = 1 },
                forward = new Vector3(0, 0, -1),
                forwardConfidence = 1,
            };
            Vector3 eye = CalibrationFit.EyePosition(body);
            Assert.AreEqual(1.5f - CalibrationFit.eyeForwardOffset, eye.z, 1e-5f);
            Assert.AreEqual(1.75f - CalibrationFit.eyeBelowTop, eye.y, 1e-5f);
        }

        static CalibrationFit FitWithYawSpread(float spreadDegrees)
        {
            // Samples whose HMD forward is alternately spreadDegrees left and right of the truth: residualAngle = spreadDegrees.
            var fit = new CalibrationFit();
            for (int i = 0; i < 10; i++)
            {
                var s = Sample(0, offset, new Vector3(0, 1.6f, 1.5f), 180);
                s.hmdForward = Quaternion.Euler(0, i % 2 == 0 ? spreadDegrees : -spreadDegrees, 0) * s.hmdForward;
                fit.Add(s);
            }
            return fit;
        }

        [Test]
        public void AgreementHasHysteresis()
        {
            // 7 degrees: too much to become agreed (5), not enough to stop being agreed (10).
            var fit = FitWithYawSpread(7);
            Assert.AreEqual(7f, fit.Estimate().Value.residualAngle, 0.01f);
            Assert.IsFalse(fit.Estimate(wasAgreed: false).Value.agreed);
            Assert.IsTrue(fit.Estimate(wasAgreed: true).Value.agreed);
            // 12 degrees: contradicted even when it was agreed.
            Assert.IsFalse(FitWithYawSpread(12).Estimate(wasAgreed: true).Value.agreed);
        }

        [Test]
        public void RestoredSamplesGiveTheSameEstimate()
        {
            // #119: a new PointCloudSelfCalibration (next scene) starts with the samples of the previous one.
            var fit = new CalibrationFit();
            for (int i = 0; i < 8; i++) fit.Add(Sample(30, offset, new Vector3(0.1f * i, 1.6f, 1.5f), 170 + 3 * i, 0.01f, 1f));
            var restored = new CalibrationFit();
            restored.SetSamples(fit.GetSamples());
            Assert.AreEqual(fit.Count, restored.Count);
            var a = fit.Estimate(true).Value;
            var b = restored.Estimate(true).Value;
            Assert.AreEqual(a.yaw, b.yaw, 1e-4f);
            Assert.AreEqual(a.offset.x, b.offset.x, 1e-5f);
            Assert.AreEqual(a.offset.z, b.offset.z, 1e-5f);
            Assert.AreEqual(a.agreed, b.agreed);
            Assert.IsTrue(b.agreed);
            // A copy: changing the original afterwards doesn't change the restored fit.
            fit.Clear();
            Assert.AreEqual(8, restored.Count);
        }
    }
}
