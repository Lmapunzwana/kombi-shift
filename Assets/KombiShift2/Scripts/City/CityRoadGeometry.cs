using UnityEngine;

namespace KombiShift2.City
{
    // Measures the real asphalt under the city: where the road surface ends on each side of a point.
    // The baked road graph comes from a raster skeleton (stepped centres, estimated widths), so anything
    // painted or placed by the kerb is positioned from these measurements instead.
    public static class CityRoadGeometry
    {
        static readonly RaycastHit[] hits = new RaycastHit[16];
        public const float MaxHalfWidth = 16f;

        public static bool IsRoad(Collider collider)
        {
            if (collider == null) return false;
            if (collider.GetComponent<CityRoadSurface>() != null) return true;
            var renderer = collider.GetComponent<Renderer>(); if (renderer == null) return false;
            foreach (var m in renderer.sharedMaterials)
                if (m != null && (m.name.Contains("Asphalt") || m.name == "road" || m.shader.name.StartsWith("Kombi Shift/City Asphalt") || m.shader.name == "Kombi Shift/Road Surface")) return true;
            return false;
        }

        // The top static surface at (x, z) near height [y]: road or not, and its height.
        public static bool Surface(Vector3 p, out float height, out bool road)
        {
            height = p.y; road = false;
            int count = Physics.RaycastNonAlloc(p + Vector3.up * 2.5f, Vector3.down, hits, 5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity; Collider top = null;
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.rigidbody != null || hit.normal.y < .6f) continue;
                // Poles, sign posts, benches and kerb furniture are not the ground.
                if (!IsRoad(hit.collider) && hit.collider.bounds.extents.x < 1.2f && hit.collider.bounds.extents.z < 1.2f) continue;
                if (hit.point.y > best) { best = hit.point.y; top = hit.collider; }
            }
            if (top == null) return false;
            height = best; road = IsRoad(top); return true;
        }

        public static bool OnRoad(Vector3 p) => Surface(p, out _, out bool road) && road;

        // Metres from [p] (on the road) to the edge of the asphalt along [direction], up to [max].
        public static float EdgeDistance(Vector3 p, Vector3 direction, float max = MaxHalfWidth)
        {
            direction.y = 0f; direction.Normalize();
            float inside = 0f, outside = -1f;
            for (float d = 1f; d <= max; d += 1f)
            {
                if (OnRoad(p + direction * d)) inside = d;
                else { outside = d; break; }
            }
            if (outside < 0f) return max;
            for (int i = 0; i < 5; i++) { float mid = (inside + outside) * .5f; if (OnRoad(p + direction * mid)) inside = mid; else outside = mid; }
            return (inside + outside) * .5f;
        }

        // Left and right distances to the kerbs across a road travelling along [forward].
        public static bool Across(Vector3 p, Vector3 forward, out float left, out float right)
        {
            forward.y = 0f; forward.Normalize();
            Vector3 r = Vector3.Cross(Vector3.up, forward);
            left = right = 0f;
            float offset = 0f;
            if (!OnRoad(p))
            {
                // A sample just off the asphalt (stepped skeleton): look a little to either side.
                bool found = false;
                foreach (float shift in new[] { .8f, -.8f, 1.6f, -1.6f, 2.4f, -2.4f })
                    if (OnRoad(p + r * shift)) { offset = shift; found = true; break; }
                if (!found) return false;
            }
            Vector3 start = p + r * offset;
            float l = EdgeDistance(start, -r), rr = EdgeDistance(start, r);
            if (l >= MaxHalfWidth || rr >= MaxHalfWidth) return false;
            // Distances are reported from the original point.
            left = l - offset; right = rr + offset;
            return true;
        }

        // Centre of the kerb-side (left) lane across the road at [p] for traffic heading along [forward]:
        // a quarter of the width in from the left kerb on two-lane roads, an eighth on four-lane roads.
        // Also returns the distance from [p] to the left kerb along the same line.
        public static bool KerbLane(Vector3 p, Vector3 forward, out Vector3 lane, out Vector3 kerb)
        {
            lane = kerb = p;
            if (!Across(p, forward, out float left, out float right)) return false;
            forward.y = 0f; forward.Normalize();
            Vector3 leftDir = -Vector3.Cross(Vector3.up, forward);
            float width = left + right, inset = width >= 12f ? width / 8f : Mathf.Min(width / 4f, 1.9f);
            kerb = p + leftDir * left;
            lane = kerb - leftDir * Mathf.Max(1.3f, inset);
            return true;
        }

        // Height of the road surface under [p]; false when [p] is not on asphalt.
        public static bool Ground(Vector3 p, out Vector3 grounded)
        {
            grounded = p;
            if (!Surface(p, out float height, out bool road) || !road) return false;
            grounded = new Vector3(p.x, height + .01f, p.z); return true;
        }

        public static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
    }
}
