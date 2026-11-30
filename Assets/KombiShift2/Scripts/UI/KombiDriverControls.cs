using KombiShift2.Gameplay;
using KombiShift2.Vehicle;
using UnityEngine;

namespace KombiShift2.UI
{
    // Driving aids found in commercial driving games:
    // - a rear-view mirror across the top of the screen (F toggles), rendered by a low-cost second camera;
    // - an on-screen control bar (mouse or touch) for indicators, hazards, lights, wipers, horn, mirror,
    //   reset and repair, each showing whether it is on;
    // - a two-tone kombi horn (H / left-stick click).
    public sealed class KombiDriverControls : MonoBehaviour
    {
        const string MirrorKey = "KombiShift.Mirror";
        KombiShiftGameDirector director;
        KombiTurnIndicators indicators;
        KombiVehicleAccessories accessories;
        Camera mirror; RenderTexture mirrorTexture;
        AudioSource horn; AudioClip hornClip;
        Texture2D pixel; GUIStyle button, small;
        bool mirrorOn, hornHeld, hornButton;

        public static void Ensure(KombiShiftGameDirector director)
        {
            if (director == null || director.GetComponent<KombiDriverControls>() != null) return;
            director.gameObject.AddComponent<KombiDriverControls>().director = director;
        }

        void Start()
        {
            director ??= GetComponent<KombiShiftGameDirector>();
            mirrorOn = true;   // the mirror is on at the start of every shift; F (or the MIRROR button) hides it while driving
            pixel = new Texture2D(1, 1); pixel.SetPixel(0, 0, Color.white); pixel.Apply();
            hornClip = HornClip();
        }

        void Bind()
        {
            var car = director != null ? director.Vehicle : null; if (car == null) return;
            if (indicators == null) indicators = car.GetComponent<KombiTurnIndicators>();
            if (accessories == null) accessories = car.GetComponentInChildren<KombiVehicleAccessories>();
            if (horn == null)
            {
                horn = car.gameObject.AddComponent<AudioSource>();
                horn.clip = hornClip; horn.loop = true; horn.playOnAwake = false; horn.spatialBlend = .6f; horn.volume = .55f; horn.minDistance = 6f;
            }
            if (mirror == null) BuildMirror(car.transform);
        }

        void BuildMirror(Transform car)
        {
            mirrorTexture = new RenderTexture(640, 180, 16) { name = "Rear-view mirror" };
            var go = new GameObject("Rear-view mirror camera");
            go.transform.SetParent(car, false);
            go.transform.localPosition = new Vector3(0f, 2.15f, -2.7f);
            go.transform.localRotation = Quaternion.Euler(6f, 180f, 0f);
            mirror = go.AddComponent<Camera>();
            mirror.targetTexture = mirrorTexture; mirror.fieldOfView = 38f; mirror.nearClipPlane = .3f; mirror.farClipPlane = 140f;
            mirror.allowHDR = false; mirror.allowMSAA = false; mirror.depth = -10; mirror.useOcclusionCulling = true;
            mirror.enabled = mirrorOn;
        }

        void Update()
        {
            if (director == null) return;
            Bind();
            bool live = !director.Paused && !director.Finished;
            if (KombiInput.MirrorPressed && live) SetMirror(!mirrorOn);
            if (mirror != null) mirror.enabled = mirrorOn && live;
            hornHeld = live && (KombiInput.HornHeld || hornButton);
            if (horn != null) { if (hornHeld && !horn.isPlaying) horn.Play(); else if (!hornHeld && horn.isPlaying) horn.Stop(); }
            hornButton = false;
        }

        void SetMirror(bool on) { mirrorOn = on; PlayerPrefs.SetInt(MirrorKey, on ? 1 : 0); }
        public bool MirrorOn { get => mirrorOn; set => SetMirror(value); }

        void OnGUI()
        {
            // Mirror and van buttons while driving (not during the briefing, pause or result screens).
            if (director == null || !director.RaceStarted || director.Paused || director.Finished || pixel == null) return;
            // Condensed type on one line, so "HAZARD" or "MIRROR" never breaks into two lines.
            button ??= new GUIStyle(GUI.skin.button) { font = KombiUI.Text, fontSize = 15, wordWrap = false, clipping = TextClipping.Overflow, alignment = TextAnchor.MiddleCenter };
            small ??= new GUIStyle(GUI.skin.label) { font = KombiUI.Text, fontSize = 12, alignment = TextAnchor.MiddleCenter };
            Rect safe = Screen.safeArea; float scale = KombiHudScale.For(safe);
            var old = GUI.matrix; var oldColour = GUI.color;
            GUI.matrix = Matrix4x4.TRS(new Vector3(safe.x, Screen.height - safe.yMax), Quaternion.identity, Vector3.one * scale);
            float w = safe.width / scale, h = safe.height / scale;

            // Mirror: centred at the top, flipped left-right like a real mirror, in a dark frame.
            if (mirrorOn && mirrorTexture != null)
            {
                // Fit between the objective panel (left) and the money panel (right); on narrow screens drop below them.
                float free = w - 2f * 396f - 16f; bool roomy = free >= 220f;
                float mw = roomy ? Mathf.Min(420f, free) : Mathf.Min(300f, w * .34f), mh = mw * 180f / 640f;
                Rect frame = new(w * .5f - mw * .5f - 4, roomy ? 10 : 100, mw + 8, mh + 8);
                GUI.color = new Color(.03f, .035f, .04f, .95f); GUI.DrawTexture(frame, pixel); GUI.color = Color.white;
                GUI.DrawTextureWithTexCoords(new Rect(frame.x + 4, frame.y + 4, mw, mh), mirrorTexture, new Rect(1f, 0f, -1f, 1f));
            }

            // Control bar along the bottom, between the minimap and the speedometer.
            var signal = indicators != null ? indicators.Signal : KombiTurnSignal.Off;
            float blink = Mathf.Repeat(Time.time, .8f) < .45f ? 1f : .35f;
            // Two columns on the right, above the camera button and speedometer.
            const float bw = 61f, bh = 38f, row = 54f; int slot = 0;
            float left = w - 146f, top = h - 150f - 5 * row;
            Rect Next() { var r = new Rect(left + (slot % 2) * (bw + 6f), top + (slot / 2) * row, bw, bh); slot++; return r; }
            bool Toggle(string label, string key, bool on, Color lit)
            {
                var r = Next();
                GUI.backgroundColor = on ? lit : new Color(.16f, .2f, .22f);
                bool pressed = GUI.Button(r, label, button);
                GUI.Label(new Rect(r.x, r.yMax, bw, 14), key, small);
                GUI.backgroundColor = Color.white; return pressed;
            }
            Color amber = new Color(1f, .7f, .15f) * blink + new Color(0, 0, 0, 1);
            if (Toggle("◄", "Q", signal == KombiTurnSignal.Left, amber) && indicators != null) indicators.ToggleLeft();
            if (Toggle("►", "E", signal == KombiTurnSignal.Right, amber) && indicators != null) indicators.ToggleRight();
            if (Toggle("HAZARD", "Z", signal == KombiTurnSignal.Hazard, new Color(1f, .3f, .2f) * blink + new Color(0, 0, 0, 1)) && indicators != null) indicators.ToggleHazard();
            if (Toggle("LIGHTS", "L", accessories != null && accessories.LightsOn, new Color(.95f, .95f, .55f)) && accessories != null) accessories.ToggleLights();
            if (Toggle("WIPERS", "V", accessories != null && accessories.WipersOn, new Color(.45f, .8f, 1f)) && accessories != null) accessories.ToggleWipers();
            // The horn sounds while the button is held.
            GUI.backgroundColor = hornHeld ? new Color(1f, .85f, .3f) : new Color(.16f, .2f, .22f);
            Rect hornRect = Next(); if (GUI.RepeatButton(hornRect, "HORN", button)) hornButton = true;
            GUI.Label(new Rect(hornRect.x, hornRect.yMax, bw, 14), "H", small); GUI.backgroundColor = Color.white;
            if (Toggle("MIRROR", "F", mirrorOn, new Color(.6f, .9f, .7f))) SetMirror(!mirrorOn);
            if (Toggle("RESET", "BKSP", false, Color.white)) director.ResetOntoRoad();
            if (Toggle("REPAIR", "T", false, Color.white)) director.RequestRepair();
            GUI.matrix = old; GUI.color = oldColour;
        }

        // A two-tone electric horn (about 420 Hz and 500 Hz with harmonics), looped while held.
        static AudioClip HornClip()
        {
            const int rate = 22050; int length = rate / 2; var samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate, v = 0f;
                foreach (float f in new[] { 420f, 500f }) v += Mathf.Sign(Mathf.Sin(2f * Mathf.PI * f * t)) * .35f + Mathf.Sin(4f * Mathf.PI * f * t) * .15f;
                samples[i] = Mathf.Clamp(v * .32f, -1f, 1f);
            }
            var clip = AudioClip.Create("Kombi horn", length, 1, rate, false); clip.SetData(samples, 0); return clip;
        }

        void OnDestroy()
        {
            if (mirrorTexture != null) { mirrorTexture.Release(); Destroy(mirrorTexture); }
            if (pixel != null) Destroy(pixel); if (hornClip != null) Destroy(hornClip);
        }
    }
}
