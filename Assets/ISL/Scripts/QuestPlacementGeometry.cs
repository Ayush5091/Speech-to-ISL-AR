using UnityEngine;

namespace ISL
{
    public static class QuestPlacementGeometry
    {
        /// <summary>Estimate standing-person position from the bottom of their box on the calibrated floor.
        /// Do not use a torso ray's background-wall depth as the person's distance.</summary>
        public static bool TryGroundedPerson(Ray topRay, Ray feetRay, Vector3 viewer, float floor,
            out Vector3 feet, out float height)
        {
            feet = default; height = 0;
            if (float.IsNaN(floor) || float.IsInfinity(floor) || feetRay.direction.y > -.08f) return false;
            var ground = new Plane(Vector3.up, new Vector3(0, floor, 0));
            if (!ground.Raycast(feetRay, out float distance)) return false;
            feet = feetRay.GetPoint(distance);
            float horizontal = Vector3.ProjectOnPlane(feet - viewer, Vector3.up).magnitude;
            if (float.IsNaN(horizontal) || float.IsInfinity(horizontal) || horizontal < .65f || horizontal > 4f) return false;
            var normal = Vector3.ProjectOnPlane(feet - viewer, Vector3.up).normalized;
            if (!new Plane(normal, feet).Raycast(topRay, out float topDistance)) return false;
            height = topRay.GetPoint(topDistance).y - floor;
            return !float.IsNaN(height) && !float.IsInfinity(height) && height >= .8f && height <= 2.2f;
        }
    }
}
