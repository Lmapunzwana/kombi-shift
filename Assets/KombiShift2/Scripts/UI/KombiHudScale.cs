using UnityEngine;

namespace KombiShift2.UI
{
    // HUD scale shared by every in-game overlay: shrinks below 900x720 as before, and now also grows on
    // 1440p/4K screens (reference 1080p) instead of staying at native pixels. The player can adjust it in Settings.
    public static class KombiHudScale
    {
        public const string PreferenceKey = "KombiShift.HudScale";
        public static float User => Mathf.Clamp(PlayerPrefs.GetFloat(PreferenceKey, 1f), .75f, 1.5f);
        public static float For(Rect safe)
        {
            float fit = Mathf.Min(1f, safe.width / 900f, safe.height / 720f);
            float large = Mathf.Max(1f, Mathf.Min(safe.width / 1920f, safe.height / 1080f));
            // Never let the user setting push the 900x720 layout off a small screen.
            return Mathf.Min(fit * large * User, Mathf.Min(safe.width / 900f, safe.height / 720f));
        }
    }
}
