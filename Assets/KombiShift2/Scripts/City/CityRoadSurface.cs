using System;
using UnityEngine;
namespace KombiShift2.City
{
    public enum RoadCondition { Good, Moderate, Severe }
    [Serializable] public struct CityPothole
    {
        public Vector3 centre, forward;
        public float radius, depth;
        // Shape variation; 0 on older saved potholes, which then derive one from their position.
        public float seed;
        // Severe holes collect rain water in the bottom.
        public bool water;
        // True once the road mesh was cut with the broken-edge profile; older saved holes are smooth bowls,
        // and their shading and wheel contact keep that shape so what you see matches what you drive over.
        public bool broken;
        public float Seed => seed != 0f ? seed : Mathf.Repeat(Mathf.Abs(Mathf.Sin(centre.x * 12.9898f + centre.z * 78.233f)) * 43758.5453f, 100f) + 1f;
        // Broken, irregular outline like real potholes rather than a perfect circle (kept in step with CityAsphalt.shader).
        public float EdgeRadius(Vector3 position)
        {
            if (!broken) return radius;
            var delta = position - centre; delta.y = 0;
            float angle = Mathf.Atan2(delta.z, delta.x), s = Seed;
            return radius * (1f + .16f * Mathf.Sin(3f * angle + s) + .09f * Mathf.Sin(5f * angle + s * 1.7f) + .05f * Mathf.Sin(11f * angle + s * 2.3f));
        }
        // Steep broken walls and a rough, roughly flat bottom.
        public float Depression(Vector3 position)
        {
            var delta = position - centre; delta.y = 0;
            float r = delta.magnitude / Mathf.Max(.1f, EdgeRadius(position));
            if (r >= 1f) return 0f;
            if (!broken) return depth * (1f - Mathf.SmoothStep(0f, 1f, r));
            float wall = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.62f, 1f, r));
            float s = Seed;
            float rough = .86f + .14f * Mathf.Sin(position.x * 7.3f + s) * Mathf.Sin(position.z * 6.1f - s);
            return depth * wall * rough;
        }
    }
    public sealed class CityRoadSurface : MonoBehaviour
    {
        public Mesh sourceMesh;
        public RoadCondition condition;
        public CityPothole[] potholes=Array.Empty<CityPothole>();
        public float DepthAt(Vector3 position){float value=0;foreach(var hole in potholes)value=Mathf.Max(value,hole.Depression(position));return value;}
    }
}
