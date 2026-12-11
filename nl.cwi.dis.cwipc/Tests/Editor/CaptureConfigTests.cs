using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// CaptureConfig (#111): the capture setup from a cameraconfig.
    /// </summary>
    public class CaptureConfigTests
    {
        // Shaped like cwipc_unity_develop_urp/cameraconfig.json on sap (2026-12-11): one Orbbec, 1.56 m in front of
        // the centre, looking at it, mounted on its side.
        const string OneCamera = @"{
  ""camera"": [
    {
      ""_cameraposition"": [ -0.076, -1.094, -1.600 ],
      ""disabled"": false,
      ""serial"": ""CL2A141009T"",
      ""trafo"": [
        [ 0.05977342408252493, -0.9975351569923828, 0.036752528316235426, 0.07554044622325438 ],
        [ -0.9900640403987464, -0.06393997960871435, -0.12523927066598417, 1.1562755929795268 ],
        [ 0.12728053143651266, -0.028901376642337398, -0.9914455994886547, 1.5570384077632777 ],
        [ 0.0, 0.0, 0.0, 1.0 ]
      ],
      ""type"": ""orbbec""
    }
  ],
  ""filtering"": { ""do_threshold"": true, ""threshold_far"": 3.0 },
  ""system"": { ""note"": ""a \""quoted\"" string A"" },
  ""version"": 4
}";

        static string Camera(float x, float z, bool disabled) =>
            $@"{{ ""disabled"": {(disabled ? "true" : "false")}, ""trafo"": [[1,0,0,{x}],[0,1,0,1.2],[0,0,1,{z}],[0,0,0,1]] }}";

        [Test]
        public void OneCameraPositionAndDirection()
        {
            CaptureSetup? setup = CaptureConfig.FromJson(OneCamera);
            Assert.IsTrue(setup.HasValue);
            CaptureSetup s = setup.Value;
            Assert.AreEqual(1, s.cameraCount);
            // X mirrored for Unity.
            Assert.AreEqual(-0.0755f, s.primaryCameraPositionInCapture.x, 0.001f);
            Assert.AreEqual(1.156f, s.primaryCameraPositionInCapture.y, 0.001f);
            Assert.AreEqual(1.557f, s.primaryCameraPositionInCapture.z, 0.001f);
            // Looking back towards the centre (-z), a little down.
            Vector3 f = s.cameraForwardsInCapture[0];
            Assert.Less(f.z, -0.95f);
            Assert.Less(f.y, 0f);
            Assert.AreEqual(Vector3.zero, s.targetPositionInCapture);
        }

        [Test]
        public void DisabledCamerasAreLeftOut()
        {
            string json = $@"{{ ""camera"": [ {Camera(1, 0, true)}, {Camera(0, 2, false)}, {Camera(-2, 0, false)} ] }}";
            CaptureSetup s = CaptureConfig.FromJson(json).Value;
            Assert.AreEqual(2, s.cameraCount);
            // The primary camera is the first enabled one.
            Assert.AreEqual(new Vector3(0, 1.2f, 2), s.primaryCameraPositionInCapture);
            Assert.AreEqual(new Vector3(2, 1.2f, 0), s.cameraPositionsInCapture[1]);
        }

        [Test]
        public void NothingUsableGivesNull()
        {
            Assert.IsNull(CaptureConfig.FromJson(null));
            Assert.IsNull(CaptureConfig.FromJson(""));
            Assert.IsNull(CaptureConfig.FromJson("not json"));
            Assert.IsNull(CaptureConfig.FromJson(@"{ ""camera"": [] }"));
            Assert.IsNull(CaptureConfig.FromJson(@"{ ""type"": ""synthetic"" }"));
            Assert.IsNull(CaptureConfig.FromJson($@"{{ ""camera"": [ {Camera(1, 0, true)} ] }}"));
        }
    }
}
