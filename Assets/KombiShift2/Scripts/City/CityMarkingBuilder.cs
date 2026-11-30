using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace KombiShift2.City
{
    // Builds the road markings when a shift starts, from the road graph and the actual road surface, so
    // they are correct without re-running any editor upgrade. SADC conventions as used in Zimbabwe:
    // - ordinary two-way streets: a broken white centre line (3 m line, 6 m gap) that becomes a solid
    //   no-overtaking line on the approach to junctions; no edge lines on kerbed town streets;
    // - wide arterial roads (13 m+): a double solid white centre line, broken white lane lines where
    //   passing is allowed, and yellow edge lines;
    // - junctions: white stop lines at signals and stop signs, zebra crossings at signals, broken
    //   give-way lines at yield arms; lines stop cleanly at the junction mouth.
    // Every piece is at most 1 m long and grounded on the road at its corners, so paint follows the camber.
    // Builds the road markings when a shift starts. Positions come from the measured asphalt
    // (CityRoadGeometry): at every 2 m along each road the kerbs are found by raycasting the surface,
    // and the lines are placed from the real centre and width, smoothed and with side-street openings
    // ignored. The road graph only says which roads exist and where junctions are. SADC rules:
    // - two-lane streets (5.5-12 m): broken white centre line (3 m line, 6 m gap), solid for the
    //   last 20 m before a junction; no edge lines on kerbed town streets; lanes under 5.5 m get none;
    // - four-lane roads (12 m+): double solid white centre, broken white lane lines (solid near
    //   junctions) and solid yellow edge lines 0.3 m inside each kerb;
    // - junctions: lines end at the measured stop line; white stop line across the approach half at
    //   signals and stop signs, a zebra crossing between the stop line and the junction at signals,
    //   broken give-way line at yield arms. Signals and stopping traffic use the same stop line.
    public static class CityMarkingBuilder
    {
        static readonly string[] Legacy = { "Roadway white markings", "Roadway yellow markings", "Road edge markings mesh", "Road carriage markings", "Roadside traffic guide mesh", "Road edge lines" };
        const float Sample = 2f, LineWidth = .1f;

        struct Section { public Vector3 centre, forward; public float left, right; public bool openLeft, openRight, valid; }

        public static void Build(CityRoadNetwork graph)
        {
            if (graph == null || graph.Nodes == null || graph.Nodes.Length == 0) return;
            if (GameObject.Find("City road markings (runtime SADC)") != null) return;
            var shader = Shader.Find("Kombi Shift/Road Marking"); if (shader == null) return;
            foreach (var name in Legacy) { var old = GameObject.Find(name); if (old != null) old.SetActive(false); }
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var white = new List<Vector3>(); var whiteTris = new List<int>();
            var yellow = new List<Vector3>(); var yellowTris = new List<int>();
            var junctions = CityIntersection.Active.Where(j => j != null).OrderBy(j => j.CacheKey, System.StringComparer.Ordinal).ToArray();
            // Junction arm measurements are cached with the paint (they are the slow raycast part).
            string armCache = System.IO.Path.Combine(Application.persistentDataPath, $"kombi-junctions-{CacheVersion}-{junctions.Length}.bin");
            var armData = LoadArms(armCache);
            bool armsCached = armData != null && armData.Count == junctions.Length;
            for (int k = 0; k < junctions.Length; k++) if (armsCached && !junctions[k].ApplyMeasurements(armData[k])) armsCached = false;
            foreach (var j in junctions) { j.MeasureArms(); j.BuildSignals(); }
            if (!armsCached) SaveArms(armCache, junctions.Select(j => j.Measurements()).ToList());
            long junctionMs = watch.ElapsedMilliseconds;

            // Metres before the stop line of the arm [p] is on (negative inside the junction), or +inf.
            float BeforeStopLine(Vector3 p)
            {
                float best = float.PositiveInfinity;
                foreach (var j in junctions)
                {
                    float d = CityRoadGeometry.Flat(p, j.transform.position); if (d > j.radius + 40f) continue;
                    // Nothing inside the junction box itself (lines from neighbouring road pieces used to leak in).
                    if (d < j.radius * 1.25f) return -1f;
                    float line = j.radius * .85f;
                    if (j.arms != null && !j.roundabout)
                    {
                        Vector3 to = p - j.transform.position; to.y = 0f;
                        CityIntersectionArm arm = null; float angle = 40f;
                        foreach (var a in j.arms) if (a != null && a.stopLine > 0f) { float t = Vector3.Angle(a.Direction, to); if (t < angle) { angle = t; arm = a; } }
                        if (arm != null) line = arm.stopLine;
                        else if (d < j.radius + 2f) return -1f;
                    }
                    best = Mathf.Min(best, d - line);
                }
                return best;
            }

            void Piece(Vector3 a, Vector3 b, float width, List<Vector3> v, List<int> t)
            {
                Vector3 d = b - a; d.y = 0f; if (d.sqrMagnitude < .0025f) return;
                Vector3 r = Vector3.Cross(Vector3.up, d.normalized) * width * .5f;
                if (!CityRoadGeometry.Ground(a - r, out var p0) || !CityRoadGeometry.Ground(a + r, out var p1) || !CityRoadGeometry.Ground(b + r, out var p2) || !CityRoadGeometry.Ground(b - r, out var p3)) return;
                int n = v.Count; v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3); t.AddRange(new[] { n, n + 2, n + 1, n, n + 3, n + 2 });
            }
            void Strip(Vector3 a, Vector3 b, float width, List<Vector3> v, List<int> t)
            {
                int pieces = Mathf.Max(1, Mathf.CeilToInt(CityRoadGeometry.Flat(a, b)));
                for (int k = 0; k < pieces; k++) Piece(Vector3.Lerp(a, b, k / (float)pieces), Vector3.Lerp(a, b, (k + 1) / (float)pieces), width, v, t);
            }

            // The paint is the same every run for the same city, so it is measured once and cached on disk;
            // later shifts load it in a fraction of a second. Bump CacheVersion when the painting rules change.
            string cache = System.IO.Path.Combine(Application.persistentDataPath, $"kombi-markings-{CacheVersion}-{graph.Nodes.Length}-{junctions.Length}.bin");
            bool cached = Load(cache, white, whiteTris, yellow, yellowTris);
            int roads = 0, measuredSections = 0, stopLines = 0;
            if (!cached) {
            foreach (var chain in Chains(graph))
            {
                var sections = Measure(chain.Select(i => graph.Nodes[i].position).ToList());
                if (sections == null) continue;
                var widths = sections.Where(x => x.valid).Select(x => x.left + x.right).OrderBy(x => x).ToList();
                if (widths.Count < 3) continue;
                float roadWidth = widths[widths.Count / 2]; roads++; measuredSections += widths.Count;
                if (roadWidth < 5.5f) continue;
                bool fourLane = roadWidth >= 12f;

                // One painted line [offset] metres right of the centre (negative: left), relative to the half width when [relative].
                void Line(System.Func<Section, float> offset, float on, float period, bool solidNearJunction, bool skipOpenings, int side, List<Vector3> v, List<int> t)
                {
                    float distance = 0f;
                    for (int k = 1; k < sections.Count; k++)
                    {
                        var a = sections[k - 1]; var b = sections[k];
                        if (!a.valid || !b.valid) { distance += Sample; continue; }
                        if (skipOpenings && ((side < 0 && (a.openLeft || b.openLeft)) || (side > 0 && (a.openRight || b.openRight)))) { distance += Sample; continue; }
                        Vector3 pa = a.centre + Vector3.Cross(Vector3.up, a.forward) * offset(a), pb = b.centre + Vector3.Cross(Vector3.up, b.forward) * offset(b);
                        float length = CityRoadGeometry.Flat(pa, pb); if (length < .05f) continue;
                        float end = distance + length;
                        for (float dash = Mathf.Floor(distance / period) * period; dash < end; dash += period)
                        {
                            Vector3 middle = Vector3.Lerp(pa, pb, Mathf.Clamp01((dash + period * .5f - distance) / length));
                            float before = BeforeStopLine(middle);
                            float paint = solidNearJunction && before < 20f ? period : on;
                            float from = Mathf.Max(distance, dash), to = Mathf.Min(end, dash + paint);
                            if (to - from < .2f) continue;
                            Vector3 p0 = Vector3.Lerp(pa, pb, (from - distance) / length), p1 = Vector3.Lerp(pa, pb, (to - distance) / length);
                            // Lines end cleanly at the stop line; nothing is painted inside the junction.
                            if (BeforeStopLine(p0) < .2f || BeforeStopLine(p1) < .2f) continue;
                            Strip(p0, p1, LineWidth, v, t);
                        }
                        distance = end;
                    }
                }
                if (fourLane)
                {
                    Line(_ => .1f, 1f, 1f, false, false, 0, white, whiteTris);
                    Line(_ => -.1f, 1f, 1f, false, false, 0, white, whiteTris);
                    Line(x => (x.left + x.right) * .25f, 3f, 9f, true, true, 1, white, whiteTris);
                    Line(x => -(x.left + x.right) * .25f, 3f, 9f, true, true, -1, white, whiteTris);
                    Line(x => (x.left + x.right) * .5f - .3f, 1f, 1f, false, true, 1, yellow, yellowTris);
                    Line(x => -(x.left + x.right) * .5f + .3f, 1f, 1f, false, true, -1, yellow, yellowTris);
                }
                else Line(_ => 0f, 3f, 9f, true, false, 0, white, whiteTris);
            }

            foreach (var junction in junctions)
            {
                if (junction.roundabout || junction.arms == null) continue;
                foreach (var arm in junction.arms)
                {
                    if (arm == null || !arm.incoming || arm.stopLine <= 0f) continue;
                    Vector3 outward = arm.Direction, travel = -outward, left = -Vector3.Cross(Vector3.up, travel);
                    float half = arm.leftKerb + arm.centreShift;   // centre line to the near-side kerb
                    if (half < 1.5f) continue;
                    Vector3 stop = junction.ArmPoint(arm, arm.stopLine);
                    if (arm.control == "Signal" || arm.control == "Stop")
                    { Strip(stop + left * .05f, stop + left * (half - .25f), .3f, white, whiteTris); stopLines++; }
                    if (arm.control == "GiveWay")
                    { for (float d = .2f; d < half - .4f; d += 1.2f) Strip(stop + left * d, stop + left * Mathf.Min(d + .6f, half - .25f), .3f, white, whiteTris); stopLines++; }
                    if (arm.control == "Signal")
                    {
                        // Zebra across the whole carriageway: 0.5 m blocks with 0.5 m gaps, 3 m long, between
                        // the stop line and the junction mouth.
                        Vector3 mid = junction.ArmPoint(arm, arm.mouth + CityIntersection.ZebraLength * .5f + .2f);
                        float total = arm.leftKerb + arm.rightKerb;
                        Vector3 rightSide = -left;
                        for (float d = .4f; d + .5f < total - .4f; d += 1f)
                        {
                            Vector3 c = mid + left * (arm.leftKerb + arm.centreShift) - left * (d + .25f);
                            Strip(c - outward * CityIntersection.ZebraLength * .5f, c + outward * CityIntersection.ZebraLength * .5f, .5f, white, whiteTris);
                        }
                    }
                }
            }

            Save(cache, white, whiteTris, yellow, yellowTris);
            }
            var root = new GameObject("City road markings (runtime SADC)").transform;
            Make(root, "SADC white markings", white, whiteTris, shader, new Color(.92f, .93f, .9f));
            Make(root, "SADC yellow edge lines", yellow, yellowTris, shader, new Color(.96f, .76f, .1f));
            Debug.Log($"KOMBI_MARKINGS junctions {(armsCached ? "cached" : "measured")} in {junctionMs} ms; paint {(cached ? "loaded from cache" : "measured")} {roads} roads ({measuredSections} sections, {stopLines} stop/give-way lines) in {watch.ElapsedMilliseconds} ms: {white.Count / 4} white and {yellow.Count / 4} yellow pieces.");
        }

        // Resamples a graph chain every 2 m, measures the kerbs at each sample and returns the smoothed
        // real centre line. Samples where one kerb suddenly steps outwards (a side street, driveway or
        // bell mouth) keep the neighbouring centre and are flagged so edge lines are not painted across.
        static List<Section> Measure(List<Vector3> nodes)
        {
            var samples = new List<Vector3>();
            float carry = 0f;
            for (int i = 1; i < nodes.Count; i++)
            {
                Vector3 a = nodes[i - 1], b = nodes[i]; float length = CityRoadGeometry.Flat(a, b);
                for (float d = carry; d < length; d += Sample) samples.Add(Vector3.Lerp(a, b, d / Mathf.Max(.01f, length)));
                carry = Mathf.Repeat(carry - length, Sample);
            }
            samples.Add(nodes[^1]);
            if (samples.Count < 4) return null;
            // Smooth the stepped skeleton before measuring, so the measuring direction is the road's direction.
            var smooth = Average(samples, 3);
            int n = smooth.Count; var raw = new Section[n];
            for (int k = 0; k < n; k++)
            {
                Vector3 f = smooth[Mathf.Min(n - 1, k + 2)] - smooth[Mathf.Max(0, k - 2)]; f.y = 0f;
                if (f.sqrMagnitude < .01f) continue; f.Normalize();
                raw[k].forward = f;
                if (CityRoadGeometry.Across(smooth[k], f, out float l, out float r) && l + r > 3f && l + r < 30f)
                { raw[k].valid = true; raw[k].left = l; raw[k].right = r; raw[k].centre = smooth[k] + Vector3.Cross(Vector3.up, f) * (r - l) * .5f; }
            }
            // Robust half widths: the median over 10 m either side ignores openings in one kerb.
            var result = new List<Section>(n);
            for (int k = 0; k < n; k++)
            {
                var near = new List<int>(); for (int q = Mathf.Max(0, k - 5); q <= Mathf.Min(n - 1, k + 5); q++) if (raw[q].valid) near.Add(q);
                var s = raw[k];
                if (near.Count < 3) { s.valid = false; result.Add(s); continue; }
                float ml = Median(near.Select(q => raw[q].left)), mr = Median(near.Select(q => raw[q].right));
                if (!s.valid) { s.left = ml; s.right = mr; s.forward = raw[near[0]].forward; }
                s.openLeft = !raw[k].valid || raw[k].left > ml + 1f; s.openRight = !raw[k].valid || raw[k].right > mr + 1f;
                // Centre from the smoothed skeleton point and the median kerbs.
                s.centre = smooth[k] + Vector3.Cross(Vector3.up, s.forward) * (mr - ml) * .5f;
                s.left = (ml + mr) * .5f; s.right = s.left; s.valid = true;
                result.Add(s);
            }
            var centres = Average(result.Select(x => x.centre).ToList(), 3);
            for (int k = 0; k < n; k++) { var s = result[k]; s.centre = centres[k]; result[k] = s; }
            return result;
        }
        static List<Vector3> Average(List<Vector3> points, int radius)
        {
            var output = new List<Vector3>(points.Count);
            for (int k = 0; k < points.Count; k++)
            {
                // Ends are kept so lines still reach the junction stop lines.
                int r = Mathf.Min(radius, Mathf.Min(k, points.Count - 1 - k));
                Vector3 sum = Vector3.zero; for (int q = k - r; q <= k + r; q++) sum += points[q];
                output.Add(sum / (2 * r + 1));
            }
            return output;
        }
        static float Median(IEnumerable<float> values) { var list = values.OrderBy(x => x).ToList(); return list[list.Count / 2]; }

        const int CacheVersion = 3;
        static void SaveArms(string path, List<float[]> data)
        {
            try { using var w = new System.IO.BinaryWriter(System.IO.File.Create(path)); w.Write(data.Count); foreach (var a in data) { w.Write(a.Length); foreach (var f in a) w.Write(f); } }
            catch (System.Exception e) { Debug.LogWarning("KOMBI_MARKINGS junction cache not saved: " + e.Message); }
        }
        static List<float[]> LoadArms(string path)
        {
            if (!System.IO.File.Exists(path)) return null;
            try
            {
                using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path)); int n = r.ReadInt32(); var list = new List<float[]>(n);
                for (int i = 0; i < n; i++) { var a = new float[r.ReadInt32()]; for (int k = 0; k < a.Length; k++) a[k] = r.ReadSingle(); list.Add(a); }
                return list;
            }
            catch (System.Exception) { return null; }
        }
        static void Save(string path, List<Vector3> white, List<int> whiteTris, List<Vector3> yellow, List<int> yellowTris)
        {
            try
            {
                using var w = new System.IO.BinaryWriter(System.IO.File.Create(path));
                void Write(List<Vector3> v, List<int> t) { w.Write(v.Count); foreach (var p in v) { w.Write(p.x); w.Write(p.y); w.Write(p.z); } w.Write(t.Count); foreach (var i in t) w.Write(i); }
                Write(white, whiteTris); Write(yellow, yellowTris);
            }
            catch (System.Exception e) { Debug.LogWarning("KOMBI_MARKINGS cache not saved: " + e.Message); }
        }
        static bool Load(string path, List<Vector3> white, List<int> whiteTris, List<Vector3> yellow, List<int> yellowTris)
        {
            if (!System.IO.File.Exists(path)) return false;
            try
            {
                using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path));
                void Read(List<Vector3> v, List<int> t) { int n = r.ReadInt32(); for (int i = 0; i < n; i++) v.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle())); n = r.ReadInt32(); for (int i = 0; i < n; i++) t.Add(r.ReadInt32()); }
                Read(white, whiteTris); Read(yellow, yellowTris); return white.Count > 0;
            }
            catch (System.Exception) { white.Clear(); whiteTris.Clear(); yellow.Clear(); yellowTris.Clear(); return false; }
        }

        static void Make(Transform root, string name, List<Vector3> vertices, List<int> triangles, Shader shader, Color colour)
        {
            if (vertices.Count == 0) return;
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 }; mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)); go.transform.SetParent(root, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(shader) { name = name }; material.SetColor("_Color", colour); material.SetFloat("_Wear", 0f);
            var renderer = go.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = true;
        }

        // Continuous runs of two-way road between junctions with constant width and passing rules.
        static List<List<int>> Chains(CityRoadNetwork graph)
        {
            var nodes = graph.Nodes; var adjacency = new List<int>[nodes.Length];
            for (int i = 0; i < nodes.Length; i++) adjacency[i] = new List<int>();
            var seen = new HashSet<long>();
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i]; if (node.component != 0 || node.links == null) continue;
                foreach (int next in node.links)
                {
                    if (next < 0 || next >= nodes.Length) continue;
                    var other = nodes[next]; if (other.component != 0 || node.junction || other.junction || node.roundabout || other.roundabout) continue;
                    if (!seen.Add(Key(i, next))) continue;
                    adjacency[i].Add(next); adjacency[next].Add(i);
                }
            }
            bool Continues(int previous, int current, int next)
            {
                if (adjacency[current].Count != 2) return false;
                var a = nodes[previous]; var b = nodes[current]; var c = nodes[next];
                if (Mathf.Abs(a.width - b.width) > .2f || Mathf.Abs(c.width - b.width) > .2f || a.allowPassing != b.allowPassing || c.allowPassing != b.allowPassing) return false;
                Vector3 inDir = b.position - a.position, outDir = c.position - b.position; inDir.y = outDir.y = 0f;
                return Vector3.Angle(inDir, outDir) < 35f;
            }
            var consumed = new HashSet<long>(); var chains = new List<List<int>>();
            void Trace(int start, int first)
            {
                var chain = new List<int> { start }; int previous = start, current = first;
                while (consumed.Add(Key(previous, current)))
                {
                    chain.Add(current);
                    if (adjacency[current].Count != 2) break;
                    int next = adjacency[current][0] == previous ? adjacency[current][1] : adjacency[current][0];
                    if (!Continues(previous, current, next) || consumed.Contains(Key(current, next))) break;
                    previous = current; current = next;
                }
                if (chain.Count > 1) chains.Add(chain);
            }
            for (int i = 0; i < nodes.Length; i++)
                if (adjacency[i].Count != 2 || !Continues(adjacency[i][0], i, adjacency[i][1]))
                    foreach (int next in adjacency[i]) if (!consumed.Contains(Key(i, next))) Trace(i, next);
            for (int i = 0; i < nodes.Length; i++) foreach (int next in adjacency[i]) if (!consumed.Contains(Key(i, next))) Trace(i, next);
            return chains;
        }
        static long Key(int a, int b) => ((long)Mathf.Min(a, b) << 32) | (uint)Mathf.Max(a, b);
    }
}
