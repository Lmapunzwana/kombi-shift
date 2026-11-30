using System.Collections.Generic;
using UnityEngine;

namespace KombiShift2.City
{
    // Sends the potholes nearest the camera to the City Asphalt shader, which draws their broken rims,
    // gravel, cracks and standing water. The physical depressions themselves live in the road meshes.
    public sealed class CityPotholeShading : MonoBehaviour
    {
        const int Max = 48;
        static readonly int Centres = Shader.PropertyToID("_KombiPotholes"), Data = Shader.PropertyToID("_KombiPotholeData"), Count = Shader.PropertyToID("_KombiPotholeCount");
        readonly Vector4[] centres = new Vector4[Max], data = new Vector4[Max];
        readonly List<CityPothole> all = new();
        float next;

        public static void Ensure()
        {
            if (FindAnyObjectByType<CityPotholeShading>() != null) return;
            new GameObject("Pothole shading").AddComponent<CityPotholeShading>();
        }
        void Start()
        {
            foreach (var road in FindObjectsByType<CityRoadSurface>(FindObjectsSortMode.None)) if (road.potholes != null) all.AddRange(road.potholes);
            Publish();
        }
        void Update() { if (Time.unscaledTime >= next) Publish(); }
        void Publish()
        {
            next = Time.unscaledTime + .5f;
            var view = Camera.main; Vector3 from = view != null ? view.transform.position : Vector3.zero;
            all.Sort((a, b) => (a.centre - from).sqrMagnitude.CompareTo((b.centre - from).sqrMagnitude));
            int n = Mathf.Min(Max, all.Count);
            for (int i = 0; i < n; i++)
            {
                var hole = all[i];
                centres[i] = new Vector4(hole.centre.x, hole.centre.y, hole.centre.z, hole.radius);
                data[i] = new Vector4(hole.depth, hole.Seed, hole.water ? 1f : 0f, hole.broken ? 1f : 0f);
            }
            Shader.SetGlobalVectorArray(Centres, centres); Shader.SetGlobalVectorArray(Data, data); Shader.SetGlobalFloat(Count, n);
        }
        void OnDestroy() { Shader.SetGlobalFloat(Count, 0f); }
    }
}
