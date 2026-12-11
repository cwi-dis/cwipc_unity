using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// ArmsPose (#110): "arms lowered" from the plane through HMD and both controllers. Positions of a participant
    /// of about 1.80 m, facing +Z, eyes at 1.70 m and a little in front of the body.
    /// </summary>
    public class ArmsPoseTests
    {
        static readonly Vector3 Hmd = new Vector3(0, 1.70f, 0.08f);

        static ArmsPoseKind Classify(Vector3 left, Vector3 right) =>
            new ResetViewRules().ClassifyArms(Hmd, left, right);

        [Test]
        public void ArmsDownBesideTheBody()
        {
            Assert.AreEqual(ArmsPoseKind.Lowered, Classify(new Vector3(-0.25f, 0.85f, 0.02f), new Vector3(0.25f, 0.85f, 0.02f)));
            // Holding the controllers a little forward, as people do.
            Assert.AreEqual(ArmsPoseKind.Lowered, Classify(new Vector3(-0.22f, 0.90f, 0.15f), new Vector3(0.22f, 0.90f, 0.15f)));
        }

        [Test]
        public void ArmsForward()
        {
            Assert.AreEqual(ArmsPoseKind.NotLowered, Classify(new Vector3(-0.2f, 1.40f, 0.65f), new Vector3(0.2f, 1.40f, 0.65f)));
        }

        [Test]
        public void LookingAtTheHands()
        {
            Assert.AreEqual(ArmsPoseKind.NotLowered, Classify(new Vector3(-0.2f, 1.20f, 0.40f), new Vector3(0.2f, 1.20f, 0.40f)));
        }

        [Test]
        public void HandsLowButWellForward()
        {
            // Below the drop, but the plane tilts forward.
            Assert.AreEqual(ArmsPoseKind.NotLowered, Classify(new Vector3(-0.2f, 1.0f, 0.55f), new Vector3(0.2f, 1.0f, 0.55f)));
        }

        [Test]
        public void ArmsSpreadSideways()
        {
            // A vertical plane, but the hands aren't below the HMD.
            Assert.AreEqual(ArmsPoseKind.NotLowered, Classify(new Vector3(-0.8f, 1.45f, 0.05f), new Vector3(0.8f, 1.45f, 0.05f)));
        }

        [Test]
        public void HandsTogetherGiveNoDecision()
        {
            Assert.AreEqual(ArmsPoseKind.Unknown, Classify(new Vector3(-0.03f, 0.9f, 0.2f), new Vector3(0.03f, 0.9f, 0.2f)));
        }
    }
}
