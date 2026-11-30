using System.Linq;
using KombiShift2.City;
using UnityEngine;

namespace KombiShift2.Gameplay
{
    // Star ratings per route, like a racing career: win a route to earn 1-3 stars and keep your best.
    // Routes open one at a time: from wherever the kombi is parked, routes are ordered easiest first
    // and each one opens only after the one before it has been won (at least one star).
    public static class KombiStars
    {
        const string Prefix = "KombiShift2.Stars.";
        public const int Max = 3;
        // Total stars needed to open a route of difficulty 1-5.
        static readonly int[] Required = { 0, 3, 9, 18, 30 };
        public static int RequiredFor(int difficulty) => Required[Mathf.Clamp(difficulty, 1, 5) - 1];

        // One star for a win (target met, every stop cleared, terminal reached in time).
        // Two: also carried 3 more than the target. Three: 6 more than the target with 20% of the clock left.
        public static int Rate(bool won, int delivered, int target, float timeLeftFraction)
        {
            if (!won) return 0;
            if (delivered >= target + 6 && timeLeftFraction >= .2f) return 3;
            if (delivered >= target + 3) return 2;
            return 1;
        }
        public static string Describe(int target) =>
            $"1 star: win with {target}+ delivered   ·   2 stars: {target + 3}+   ·   3 stars: {target + 6}+ with 20% of the time left";

        public static int Get(string route) => string.IsNullOrEmpty(route) ? 0 : PlayerPrefs.GetInt(Prefix + route, 0);
        // Keeps the best rating; returns true when it improved.
        public static bool Record(string route, int stars)
        {
            if (string.IsNullOrEmpty(route) || stars <= Get(route)) return false;
            PlayerPrefs.SetInt(Prefix + route, Mathf.Clamp(stars, 0, Max)); PlayerPrefs.Save(); return true;
        }
        public static int Total => (CityTripCatalog.Load().trips ?? System.Array.Empty<CityTripDefinition>()).Sum(t => Get(t.id));
        public static int Possible => (CityTripCatalog.Load().trips?.Length ?? 0) * Max;

        public static CityTripDefinition[] Ordered(string location) => CityTripCatalog.Load().From(location).OrderBy(t => t.difficulty).ThenBy(t => t.Label).ToArray();
        // The route before this one in its location's order (null for the first).
        public static CityTripDefinition Previous(CityTripDefinition trip)
        {
            if (trip == null) return null;
            var list = Ordered(trip.origin); int i = System.Array.FindIndex(list, t => t.id == trip.id);
            return i > 0 ? list[i - 1] : null;
        }
        public static bool Unlocked(CityTripDefinition trip)
        {
            if (trip == null) return false;
            var previous = Previous(trip);
            return previous == null || Get(previous.id) > 0 || Get(trip.id) > 0;
        }
        public static string Stars(int count) => $"{Mathf.Clamp(count, 0, Max)}/{Max} stars";

        static Texture2D full, empty;
        // Draws [count] gold stars out of three (empty ones dark) in a row inside [area].
        public static void Draw(Rect area, int count)
        {
            if (full == null) { full = Bake(new Color(1f, .78f, .18f)); empty = Bake(new Color(1f, 1f, 1f, .18f)); }
            float size = Mathf.Min(area.height, area.width / Max);
            for (int i = 0; i < Max; i++) GUI.DrawTexture(new Rect(area.x + i * size, area.y + (area.height - size) * .5f, size, size), i < count ? full : empty);
        }
        // A five-pointed star, anti-aliased by 4x supersampling.
        static Texture2D Bake(Color colour)
        {
            const int n = 64; var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var points = new Vector2[10];
            for (int i = 0; i < 10; i++) { float a = Mathf.PI / 2f + i * Mathf.PI / 5f, r = i % 2 == 0 ? .48f : .2f; points[i] = new Vector2(.5f + Mathf.Cos(a) * r, .5f + Mathf.Sin(a) * r); }
            bool Inside(Vector2 p) { bool inside = false; for (int i = 0, j = 9; i < 10; j = i++) if ((points[i].y > p.y) != (points[j].y > p.y) && p.x < (points[j].x - points[i].x) * (p.y - points[i].y) / (points[j].y - points[i].y) + points[i].x) inside = !inside; return inside; }
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                int hit = 0; for (int sy = 0; sy < 4; sy++) for (int sx = 0; sx < 4; sx++) if (Inside(new Vector2((x + (sx + .5f) / 4f) / n, (y + (sy + .5f) / 4f) / n))) hit++;
                t.SetPixel(x, y, new Color(colour.r, colour.g, colour.b, colour.a * hit / 16f));
            }
            t.Apply(); return t;
        }
        public static void Reset() { foreach (var t in CityTripCatalog.Load().trips ?? System.Array.Empty<CityTripDefinition>()) PlayerPrefs.DeleteKey(Prefix + t.id); PlayerPrefs.Save(); }
    }
}
