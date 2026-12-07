using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// HeadDetection on synthetic point clouds (#106). The "person" is a vertical stack of horizontal
    /// circles of points: the head has a radius of about 9 cm, the body below it about 20 cm.
    /// </summary>
    public class HeadDetectionTests
    {
        const float headTop = 1.75f;
        const float headRadius = 0.09f;
        const float headHeight = 0.23f;
        const float bodyRadius = 0.2f;

        static void AddRing(System.Collections.Generic.List<cwipc.point> pts, Vector3 center, float radius, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float a = 2 * Mathf.PI * i / n;
                pts.Add(new cwipc.point { x = center.x + radius * Mathf.Cos(a), y = center.y, z = center.z + radius * Mathf.Sin(a) });
            }
        }

        /// <summary>A person standing at (x, z) in cwipc coordinates.</summary>
        static void AddPerson(System.Collections.Generic.List<cwipc.point> pts, float x, float z, float top = headTop)
        {
            for (float y = 0; y <= top + 0.0001f; y += 0.01f)
            {
                float r = y > top - headHeight ? headRadius : bodyRadius;
                AddRing(pts, new Vector3(x, y, z), r, 60);
            }
        }

        static DetectedHead Detect(System.Collections.Generic.List<cwipc.point> pts)
        {
            using var arr = new NativeArray<cwipc.point>(pts.ToArray(), Allocator.Temp);
            DetectedHead? rv = HeadDetection.Detect(arr, 1234);
            Assert.IsNotNull(rv);
            return rv.Value;
        }

        [Test]
        public void EmptyPointCloudGivesNull()
        {
            using var arr = new NativeArray<cwipc.point>(0, Allocator.Temp);
            Assert.IsNull(HeadDetection.Detect(arr, 0));
        }

        [Test]
        public void SinglePersonIsFoundWithFullConfidence()
        {
            var pts = new System.Collections.Generic.List<cwipc.point>();
            AddPerson(pts, 0.5f, -1.0f);
            DetectedHead h = Detect(pts);
            Assert.AreEqual(1234, h.timestamp);
            Assert.AreEqual(1.0f, h.confidence, 0.01f);
            // X mirrored: cwipc is right-handed, Unity left-handed.
            Assert.AreEqual(-0.5f, h.centroid.x, 0.01f);
            Assert.AreEqual(-1.0f, h.centroid.z, 0.01f);
            Assert.AreEqual(headTop, h.top.y, 0.02f);
            Assert.AreEqual(headTop - HeadDetection.slabDepth / 2, h.centroid.y, 0.03f);
            StringAssert.Contains("slab_spread=", h.diagnostics);
        }

        [Test]
        public void StrayPointsAboveTheHeadAreIgnored()
        {
            var pts = new System.Collections.Generic.List<cwipc.point>();
            AddPerson(pts, 0, 0);
            for (int i = 0; i < 5; i++) pts.Add(new cwipc.point { x = 1.0f, y = 2.5f + 0.1f * i, z = 1.0f });
            DetectedHead h = Detect(pts);
            Assert.AreEqual(headTop, h.top.y, 0.02f);
            Assert.AreEqual(0, h.centroid.x, 0.01f);
            Assert.AreEqual(1.0f, h.confidence, 0.01f);
        }

        [Test]
        public void TwoPeopleSameHeightGiveLowConfidence()
        {
            var pts = new System.Collections.Generic.List<cwipc.point>();
            AddPerson(pts, -0.5f, 0);
            AddPerson(pts, 0.5f, 0);
            DetectedHead h = Detect(pts);
            Assert.Less(h.confidence, 0.1f);
        }

        [Test]
        public void TallerOfTwoPeopleIsFound()
        {
            // Known limitation of the first version: the head slab only contains the taller person's
            // head, so it is found with full confidence. A search hint (later) chooses the person.
            var pts = new System.Collections.Generic.List<cwipc.point>();
            AddPerson(pts, -0.5f, 0, 1.6f);
            AddPerson(pts, 0.5f, 0, 1.9f);
            DetectedHead h = Detect(pts);
            Assert.AreEqual(-0.5f, h.centroid.x, 0.01f);
            Assert.AreEqual(1.9f, h.top.y, 0.02f);
        }
    }
}
