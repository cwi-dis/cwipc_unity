using UnityEngine;

namespace Cwipc
{
    /// <summary>What the HMD and the two controllers say about the arms.</summary>
    public enum ArmsPoseKind
    {
        /// <summary>Can't tell: a device isn't tracked, or the hands are too close together for a plane.</summary>
        Unknown,
        /// <summary>Both arms hang down beside the body.</summary>
        Lowered,
        /// <summary>Anything else: arms forward, hands held up to look at, arms spread.</summary>
        NotLowered,
    }

    /// <summary>
    /// "Arms lowered" from the HMD and the controllers (#110 addition of 2026-12-11, the plane idea is Jack's).
    /// With the arms down the hands are beside the body, so the plane through HMD and both hands is the body's
    /// frontal plane: vertical, its normal horizontal. With the arms forward, or the hands held up to look at,
    /// that plane tilts forward. Arms spread sideways also give a vertical plane, so both hands must also be
    /// clearly below the HMD. Pure, so it can be tested in EditMode. Any coordinates with Y up.
    /// </summary>
    public static class ArmsPose
    {
        public static ArmsPoseKind Classify(Vector3 hmd, Vector3 leftHand, Vector3 rightHand,
            float minDropMetres, float maxPlaneTiltDegrees, float minHandDistanceMetres)
        {
            if ((leftHand - rightHand).magnitude < minHandDistanceMetres) return ArmsPoseKind.Unknown;
            if (hmd.y - leftHand.y < minDropMetres || hmd.y - rightHand.y < minDropMetres) return ArmsPoseKind.NotLowered;
            Vector3 normal = Vector3.Cross(leftHand - hmd, rightHand - hmd);
            if (normal.sqrMagnitude < 1e-8f) return ArmsPoseKind.Unknown;
            // Tilt of the plane from vertical = angle of its normal from horizontal.
            float tiltDegrees = Mathf.Asin(Mathf.Clamp01(Mathf.Abs(normal.normalized.y))) * Mathf.Rad2Deg;
            return tiltDegrees <= maxPlaneTiltDegrees ? ArmsPoseKind.Lowered : ArmsPoseKind.NotLowered;
        }
    }
}
