using System.Collections.Generic;
using UnityEngine;

namespace KombiShift2.City
{
    // A three-aspect traffic signal built at runtime in place of the old placeholder sphere:
    // galvanised pole and base, black housing with hooded visors, black backboard with a white
    // border, and red/amber/green lenses (red at the top). It faces approaching traffic only, so
    // drivers on other arms see the back of the head, as on a real junction.
    public sealed class CitySignalHead : MonoBehaviour
    {
        public enum Aspect { Red, Amber, Green }
        static Material pole, housing, board, border, lens;
        static Mesh hood;
        static readonly Color[] Lit = { new(1f, .12f, .08f), new(1f, .62f, .08f), new(.15f, 1f, .45f) };
        static readonly Color[] Unlit = { new(.22f, .03f, .03f), new(.24f, .15f, .03f), new(.03f, .16f, .08f) };
        readonly Renderer[] lenses = new Renderer[3];
        MaterialPropertyBlock block;
        int shown = -1;

        // Replaces a placeholder sphere lamp (and its thin post) with a full signal on the same spot.
        public static CitySignalHead Replace(Renderer placeholder, Transform owner)
        {
            if (placeholder == null) return null;
            Vector3 ground = placeholder.transform.position - Vector3.up * 3f;
            Vector3 facing = Vector3.ProjectOnPlane(placeholder.transform.forward, Vector3.up);
            if (facing.sqrMagnitude < .01f) facing = Vector3.forward;
            placeholder.enabled = false;
            foreach (Transform child in owner)
            {
                if (child.name != "Traffic signal post") continue;
                Vector3 d = child.position - ground; d.y = 0f;
                if (d.sqrMagnitude < .3f * .3f && child.TryGetComponent<Renderer>(out var old)) old.enabled = false;   // collider kept
            }
            return Create(owner, ground, facing);
        }

        // A free-standing signal (used for far-side secondary signals). Facing = towards approaching traffic.
        public static CitySignalHead Create(Transform owner, Vector3 ground, Vector3 facing)
        {
            facing.y = 0f; if (facing.sqrMagnitude < .01f) facing = Vector3.forward;
            var go = new GameObject("Traffic signal (3-aspect)");
            go.transform.SetParent(owner, true);
            go.transform.SetPositionAndRotation(ground, Quaternion.LookRotation(facing.normalized, Vector3.up));
            var head = go.AddComponent<CitySignalHead>(); head.Build(); return head;
        }

        public void Show(Aspect aspect)
        {
            int index = (int)aspect; if (index == shown) return; shown = index;
            block ??= new MaterialPropertyBlock();
            for (int i = 0; i < 3; i++)
            {
                if (lenses[i] == null) continue;
                bool on = i == index;
                block.SetColor("_Color", on ? Lit[i] : Unlit[i]);
                block.SetColor("_EmissionColor", on ? Lit[i] * 3.2f : Color.black);
                lenses[i].SetPropertyBlock(block);
            }
        }

        void Build()
        {
            CreateMaterials();
            // Pole with a base flange and a cap.
            Part(PrimitiveType.Cylinder, "Pole", new Vector3(0, 1.8f, 0), new Vector3(.13f, 1.8f, .13f), pole);
            var solid = gameObject.AddComponent<CapsuleCollider>(); solid.radius = .08f; solid.height = 3.6f; solid.center = new Vector3(0, 1.8f, 0);
            Part(PrimitiveType.Cylinder, "Base flange", new Vector3(0, .03f, 0), new Vector3(.32f, .03f, .32f), pole);
            Part(PrimitiveType.Sphere, "Pole cap", new Vector3(0, 3.6f, 0), new Vector3(.14f, .07f, .14f), pole);
            // Pole reaches the top bracket.
            // Head on a short bracket in front of the pole, lenses 2.5-3.3 m above the road.
            // Standard 300 mm aspects, red at the top; the head's lowest point about 2.4 m above the kerb.
            Vector3 centre = new(0, 2.95f, .22f);
            Part(PrimitiveType.Cube, "Bracket", new Vector3(0, 3.35f, .11f), new Vector3(.08f, .08f, .22f), pole);
            Part(PrimitiveType.Cube, "Bracket lower", new Vector3(0, 2.55f, .11f), new Vector3(.08f, .08f, .22f), pole);
            Part(PrimitiveType.Cube, "Backboard border", centre + new Vector3(0, 0, -.15f), new Vector3(.74f, 1.5f, .012f), border);
            Part(PrimitiveType.Cube, "Backboard", centre + new Vector3(0, 0, -.143f), new Vector3(.68f, 1.44f, .014f), board);
            Part(PrimitiveType.Cube, "Housing", centre, new Vector3(.4f, 1.14f, .27f), housing);
            for (int i = 0; i < 3; i++)
            {
                Vector3 at = centre + new Vector3(0, .36f - i * .36f, .136f);
                var disc = Part(PrimitiveType.Cylinder, new[] { "Red lens", "Amber lens", "Green lens" }[i], at, new Vector3(.3f, .008f, .3f), lens);
                disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                lenses[i] = disc.GetComponent<Renderer>();
                var visor = new GameObject("Visor", typeof(MeshFilter), typeof(MeshRenderer));
                visor.transform.SetParent(transform, false); visor.transform.localPosition = at; visor.transform.localRotation = Quaternion.identity;
                visor.GetComponent<MeshFilter>().sharedMesh = hood; visor.GetComponent<MeshRenderer>().sharedMaterial = housing;
            }
            Show(Aspect.Red);
        }

        GameObject Part(PrimitiveType type, string name, Vector3 local, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(type); part.name = name;
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(transform, false); part.transform.localPosition = local; part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = material; return part;
        }

        static void CreateMaterials()
        {
            if (pole != null) return;
            var standard = Shader.Find("Standard");
            Material Make(string name, Color colour, float metallic, float smoothness)
            { var m = new Material(standard) { name = name, color = colour }; m.SetFloat("_Metallic", metallic); m.SetFloat("_Glossiness", smoothness); m.enableInstancing = true; return m; }
            pole = Make("Signal galvanised steel", new Color(.58f, .6f, .6f), .75f, .42f);
            housing = Make("Signal housing", new Color(.035f, .037f, .04f), .1f, .38f);
            board = Make("Signal backboard", new Color(.02f, .02f, .022f), 0f, .2f);
            border = Make("Signal backboard border", new Color(.92f, .92f, .9f), 0f, .35f);
            lens = Make("Signal lens", Color.black, 0f, .9f);
            lens.EnableKeyword("_EMISSION"); lens.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            lens.SetColor("_EmissionColor", Color.black);
            hood = HoodMesh(.18f, .26f, 14);
        }

        // An open visor: the upper part of a tube projecting forward from the lens, two-sided.
        static Mesh HoodMesh(float radius, float length, int segments)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>();
            for (int s = 0; s <= segments; s++)
            {
                float angle = Mathf.Lerp(-.15f * Mathf.PI, 1.15f * Mathf.PI, s / (float)segments);
                Vector3 ring = new(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);
                vertices.Add(ring); vertices.Add(ring + Vector3.forward * length);
            }
            // Separate vertices for the inner face so each side gets its own lighting normal.
            int inner = vertices.Count; vertices.AddRange(vertices.ToArray());
            for (int s = 0; s < segments; s++)
            {
                int a = s * 2, b = a + 1, c = a + 2, d = a + 3;
                triangles.AddRange(new[] { a, b, c, b, d, c });
                triangles.AddRange(new[] { inner + a, inner + c, inner + b, inner + b, inner + c, inner + d });
            }
            var mesh = new Mesh { name = "Signal visor" }; mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
    }
}
