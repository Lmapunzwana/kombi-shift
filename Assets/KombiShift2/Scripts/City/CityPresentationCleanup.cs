using UnityEngine;

namespace KombiShift2.City
{
    // Runtime presentation clean-up applied when a shift starts (no scene or prefab is modified):
    // - keeps only the yellow centre line, hiding white edge/lane/stop-line markings;
    // - hides trees (and their trunk colliders) that stand on the driven road surface;
    // - rebuilds road markings to SADC rules at runtime (CityMarkingBuilder), drawn with a depth-offset paint shader;
    // - starts pothole shading for the asphalt.
    public static class CityPresentationCleanup
    {
        static readonly string[] HiddenMarkings = { "Roadway white markings", "Road edge markings mesh", "Road carriage markings" };

        // The saved scene has 573 old signal posts (more than the lamp heads), many standing on the
        // carriageway, plus "SIGNAL AHEAD" signs. The real signals are built by CityIntersection, so every
        // old post and lamp is hidden with its collider; signal-ahead signs are kept only beside the road
        // and only when a signalised junction is ahead within 90 m.
        static void HideStraySignals()
        {
            int posts = 0, signs = 0;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                string n = t.name;
                if (n == "Traffic signal post" || n.StartsWith("Signal lamp head")) { Hide(t); posts++; continue; }
                if (n != "SIGNAL AHEAD sign post" && n != "SIGNAL AHEAD sign") continue;
                bool onRoad = CityRoadGeometry.OnRoad(t.position) && CityRoadGeometry.OnRoad(t.position + Vector3.right * .3f) && CityRoadGeometry.OnRoad(t.position - Vector3.right * .3f);
                bool signalAhead = false;
                foreach (var j in CityIntersection.Active) if (j != null && j.signalised && CityRoadGeometry.Flat(j.transform.position, t.position) < j.radius + 90f) { signalAhead = true; break; }
                if (onRoad || !signalAhead) { Hide(t); signs++; }
            }
            Debug.Log($"KOMBI_SIGNALS hid {posts} old signal posts/lamps and {signs} misplaced signal-ahead signs.");
        }
        static void Hide(Transform t)
        {
            foreach (var r in t.GetComponents<Renderer>()) r.enabled = false;
            foreach (var c in t.GetComponents<Collider>()) c.enabled = false;
        }

        public static int Apply(CityRoadNetwork graph)
        {
            // Markings are rebuilt at runtime from the road graph (CityMarkingBuilder, SADC rules), replacing
            // whatever older marking meshes the scene has saved. Without a graph, keep the old minimal look.
            if (graph != null && graph.Nodes != null && graph.Nodes.Length > 0) CityMarkingBuilder.Build(graph);
            else
            {
                foreach (var name in HiddenMarkings) { var marking = GameObject.Find(name); if (marking != null) marking.SetActive(false); }
                var guides = GameObject.Find("Roadside traffic guide mesh"); if (guides != null) guides.SetActive(false);
                ApplyPaint();
            }
            CityPotholeShading.Ensure();
            HideStraySignals();
            if (graph == null || graph.Nodes == null || graph.Nodes.Length == 0) return 0;
            int removed = 0;
            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!IsTree(renderer.name)) continue;
                var b = renderer.bounds;
                if (OnRoad(graph, new Vector3(b.center.x, b.min.y, b.center.z))) { renderer.gameObject.SetActive(false); removed++; }
            }
            foreach (var trunk in Object.FindObjectsByType<CapsuleCollider>(FindObjectsSortMode.None))
            {
                if (!IsTree(trunk.name)) continue;
                var b = trunk.bounds;
                if (OnRoad(graph, new Vector3(b.center.x, b.min.y, b.center.z))) trunk.gameObject.SetActive(false);
            }
            return removed;
        }

        static readonly string[] Paint = { "Roadway yellow markings", "Roadway white markings" };
        static void ApplyPaint()
        {
            var shader = Shader.Find("Kombi Shift/Road Marking");
            if (shader == null) return;
            foreach (var name in Paint)
            {
                var marking = GameObject.Find(name); if (marking == null) continue;
                var renderer = marking.GetComponent<MeshRenderer>(); if (renderer == null || renderer.sharedMaterial == null) continue;
                // Instance copy: the shared marking material asset on disk is left untouched.
                var paint = new Material(shader) { name = renderer.sharedMaterial.name + " (road paint)" };
                paint.SetColor("_Color", renderer.sharedMaterial.HasProperty("_Color") ? renderer.sharedMaterial.color : new Color(1f, .78f, .08f));
                paint.SetFloat("_Wear", .3f);
                renderer.sharedMaterial = paint;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        // "street" contains "tree": road meshes such as "City Street bz1" must never match.
        static bool IsTree(string name) { string n = name.ToLowerInvariant(); return n.Contains("tree") && !n.Contains("street"); }
        // True when the point lies on a road segment (half the baked width plus a small margin).
        static bool OnRoad(CityRoadNetwork graph, Vector3 point)
        {
            int index = graph.Nearest(point);
            if (index < 0) return false;
            var node = graph.Nodes[index];
            if (Mathf.Abs(node.position.y - point.y) > 6f) return false;
            float limit = node.width * .5f + .6f;
            if (Flat(node.position, point) < limit) return true;
            if (node.links == null) return false;
            foreach (int link in node.links)
            {
                if (link < 0 || link >= graph.Nodes.Length) continue;
                var other = graph.Nodes[link];
                if (SegmentDistance(point, node.position, other.position) < Mathf.Min(limit, other.width * .5f + .6f)) return true;
            }
            return false;
        }
        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 p2 = new(p.x, p.z), a2 = new(a.x, a.z), b2 = new(b.x, b.z), ab = b2 - a2;
            float t = ab.sqrMagnitude < .0001f ? 0f : Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p2, a2 + ab * t);
        }
    }
}
