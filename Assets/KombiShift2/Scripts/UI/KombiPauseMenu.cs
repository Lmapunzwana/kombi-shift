using KombiShift2.City;
using KombiShift2.Gameplay;
using UnityEngine;

namespace KombiShift2.UI
{
    // Pause screen in the style of commercial driving games: a navigable menu (mouse, keyboard or gamepad)
    // beside a live status panel, with Settings and Controls pages and confirmation before anything that
    // loses progress.
    public sealed class KombiPauseMenu : MonoBehaviour
    {
        enum Page { Main, Settings, Controls, ConfirmRestart, ConfirmQuit }
        KombiShiftGameDirector director;
        Page page; int focus; Texture2D pixel;
        GUIStyle title, item, text, small;
        static readonly string[] MainItems = { "RESUME", "RESTART TRIP", "SETTINGS", "CONTROLS", "MAIN MENU" };
        static readonly string[] SettingItems = { "MASTER VOLUME", "MUSIC VOLUME", "HUD SIZE", "LOOK SENSITIVITY", "REAR-VIEW MIRROR", "BACK" };

        public static void Ensure(KombiShiftGameDirector director)
        {
            if (director == null || director.GetComponent<KombiPauseMenu>() != null) return;
            director.gameObject.AddComponent<KombiPauseMenu>().director = director;
        }

        void Start() { director ??= GetComponent<KombiShiftGameDirector>(); director.OnPauseChanged += paused => { page = Page.Main; focus = 0; }; }

        int Count => page switch { Page.Main => MainItems.Length, Page.Settings => SettingItems.Length, Page.Controls => 1, _ => 2 };

        void Update()
        {
            if (director == null || !director.Paused) return;
            int move = KombiInput.NavigateVertical;
            if (move != 0) focus = (focus + move + Count) % Count;
            if (page == Page.Settings) Adjust(focus, KombiInput.NavigateHorizontal * .05f);
            if (KombiInput.ConfirmPressed) Choose(focus);
            else if (KombiInput.BackPressed && !Input.GetKeyDown(KeyCode.Escape)) Back();   // Escape itself toggles pause in the director
        }

        void Back() { if (page == Page.Main) director.SetPaused(false); else { page = Page.Main; focus = 0; } }

        void Choose(int index)
        {
            switch (page)
            {
                case Page.Main:
                    if (index == 0) director.SetPaused(false);
                    else if (index == 1) { page = director.CanReplay ? Page.ConfirmRestart : Page.Main; focus = 1; }
                    else if (index == 2) { page = Page.Settings; focus = 0; }
                    else if (index == 3) { page = Page.Controls; focus = 0; }
                    else { page = Page.ConfirmQuit; focus = 1; }
                    break;
                case Page.Settings: if (index == 4) Adjust(4, 1f); else if (index == 5) { Save(); page = Page.Main; focus = 2; } break;
                case Page.Controls: page = Page.Main; focus = 3; break;
                case Page.ConfirmRestart: if (index == 0) director.RestartShift(); else { page = Page.Main; focus = 1; } break;
                case Page.ConfirmQuit: if (index == 0) director.ReturnToMenu(); else { page = Page.Main; focus = 4; } break;
            }
        }

        float Value(int index) => index switch
        {
            0 => AudioListener.volume,
            1 => PlayerPrefs.GetFloat("KombiShift.MusicVolume", .8f),
            2 => Mathf.InverseLerp(.75f, 1.5f, KombiHudScale.User),
            3 => Mathf.InverseLerp(.5f, 3f, PlayerPrefs.GetFloat("Kombi.CameraSensitivity", 1.6f)),
            _ => 0f
        };

        void Adjust(int index, float delta)
        {
            if (delta == 0f) return;
            if (index == 4) { var controls = GetComponent<KombiDriverControls>(); if (controls != null) controls.MirrorOn = !controls.MirrorOn; return; }
            Set(index, Mathf.Clamp01(Value(index) + delta));
        }

        void Set(int index, float t)
        {
            if (index == 0) { AudioListener.volume = t; PlayerPrefs.SetFloat("KombiShift.MasterVolume", t); }
            else if (index == 1) { PlayerPrefs.SetFloat("KombiShift.MusicVolume", t); var music = FindAnyObjectByType<MusicManager>(); if (music != null) music.SetVolume(t); }
            else if (index == 2) PlayerPrefs.SetFloat(KombiHudScale.PreferenceKey, Mathf.Lerp(.75f, 1.5f, t));
            else if (index == 3) PlayerPrefs.SetFloat("Kombi.CameraSensitivity", Mathf.Lerp(.5f, 3f, t));
        }

        void Save() => PlayerPrefs.Save();

        void OnGUI()
        {
            if (director == null || !director.Paused) return;
            if (pixel == null) { pixel = new Texture2D(1, 1); pixel.SetPixel(0, 0, Color.white); pixel.Apply(); }
            title ??= new GUIStyle(GUI.skin.label) { font = KombiUI.Display, fontSize = 48 };
            item ??= new GUIStyle(GUI.skin.label) { font = KombiUI.Text, fontSize = 26, alignment = TextAnchor.MiddleLeft };
            text ??= new GUIStyle(GUI.skin.label) { font = KombiUI.Text, fontSize = 19, wordWrap = true, richText = true };
            small ??= new GUIStyle(GUI.skin.label) { font = KombiUI.Text, fontSize = 16, wordWrap = true };
            title.normal.textColor = item.normal.textColor = text.normal.textColor = Color.white; small.normal.textColor = new Color(.7f, .78f, .8f);

            var old = KombiUI.Begin(out float w, out float h);
            KombiUI.Dim(.55f);
            KombiUI.Fill(new Rect(0, 0, 500, h), new Color(.01f, .018f, .022f, .7f));
            GUI.Label(new Rect(64, 60, 420, 60), page switch { Page.Settings => "SETTINGS", Page.Controls => "CONTROLS", Page.ConfirmRestart => "RESTART TRIP?", Page.ConfirmQuit => "LEAVE TRIP?", _ => "PAUSED" }, title);

            if (page == Page.Main) Menu(MainItems, 160f);
            else if (page == Page.Settings) SettingsPage();
            else if (page == Page.Controls) ControlsPage();
            else Confirm(page == Page.ConfirmRestart ? "The trip starts again from the rank. Diesel and time already used still count against today." : "You return to the main menu. Fares collected so far are kept; the trip counts as abandoned.");

            if (page == Page.Main) StatusPanel(new Rect(w - 520, 160, 460, 300));
            GUI.Label(new Rect(70, h - 56, 400, 24), KombiInput.GamepadConnected ? "D-PAD  move    A  select    B  back" : "ARROWS  move    ENTER  select    ESC  resume", small);
            GUI.matrix = old;
        }

        void Menu(string[] items, float top)
        {
            for (int i = 0; i < items.Length; i++)
            {
                Rect row = new(48, top + i * 60, 420, 54);
                bool disabled = page == Page.Main && i == 1 && !director.CanReplay;
                if (KombiUI.Hovered(row)) focus = i;
                if (KombiUI.MenuRow(row, items[i], i == focus, !disabled)) { focus = i; Choose(i); }
            }
        }

        void SettingsPage()
        {
            Menu(SettingItems, 160f);
            var controls = GetComponent<KombiDriverControls>();
            for (int i = 0; i < 4; i++)
            {
                Rect bar = new(290, 160 + i * 60 + 24, 160, 6);
                Fill(bar, new Color(.2f, .25f, .27f)); Fill(new Rect(bar.x, bar.y, bar.width * Value(i), bar.height), i == focus ? new Color(.05f, .07f, .08f) : new Color(.95f, .66f, .22f));
                if (Event.current.type == EventType.MouseDrag || Event.current.type == EventType.MouseDown)
                {
                    Rect hit = new(bar.x - 4, bar.y - 14, bar.width + 8, 36);
                    if (hit.Contains(Event.current.mousePosition)) { Set(i, Mathf.Clamp01((Event.current.mousePosition.x - bar.x) / bar.width)); Event.current.Use(); }
                }
            }
            GUI.Label(new Rect(330, 160 + 4 * 60, 120, 54), controls != null && controls.MirrorOn ? "ON" : "OFF", item);
            GUI.Label(new Rect(70, 160 + 6 * 60, 390, 40), "Left / right adjusts the highlighted setting.", small);
        }

        void ControlsPage()
        {
            GUI.Label(new Rect(70, 150, 400, 480),
                "<b>DRIVE</b>  W/S or RT/LT · steer A/D or left stick · SPACE / A handbrake, hold to board\n" +
                "<b>CAMERA</b>  C or View · B look back · mouse or right stick look · F mirror\n" +
                "<b>SIGNALS</b>  Q / E indicators (LB / RB) · Z hazards · X cancel (d-pad left)\n" +
                "<b>VAN</b>  L lights (d-pad up) · V wipers (d-pad right) · H horn (left-stick click)\n" +
                "<b>SERVICE</b>  T repair at a stop (X) · ENTER end trip early at the terminal (Y)\n" +
                "<b>RECOVERY</b>  BACKSPACE reset onto the road (d-pad down), costs 10 s\n" +
                "<b>HUD</b>  U more / less detail (right-stick click) · ESC pause (Menu)\n\n" +
                "The on-screen panel on the right offers the same van controls by mouse or touch.", text);
            Menu(new[] { "BACK" }, 560f);
        }

        void Confirm(string message)
        {
            GUI.Label(new Rect(70, 150, 390, 90), message, text);
            Menu(new[] { "YES", "NO" }, 260f);
        }

        // Three numbers that matter mid-trip; nothing else.
        void StatusPanel(Rect area)
        {
            var trip = CityTripSelection.Selected;
            KombiUI.Label(new Rect(area.x, area.y, area.width, 30), (director.CareerActive && trip != null ? trip.Label : director.DestinationName).ToUpperInvariant(), KombiUI.Heading, KombiUI.Muted);
            int seconds = Mathf.CeilToInt(director.TimeRemaining);
            KombiUI.Figure(new Rect(area.x, area.y + 50, 200, 80), $"{seconds / 60}:{seconds % 60:00}", "Time left");
            KombiUI.Figure(new Rect(area.x + 220, area.y + 50, 200, 80), $"{director.Delivered}/{director.MinimumPassengers}", "Delivered", director.Delivered >= director.MinimumPassengers ? KombiUI.Win : KombiUI.Chalk);
            KombiUI.Figure(new Rect(area.x, area.y + 150, 200, 80), director.Passengers.ToString(), "On board");
            KombiUI.Figure(new Rect(area.x + 220, area.y + 150, 200, 80), director.StrandedPassengers.ToString(), "Waiting at stops");
        }

        void Fill(Rect rect, Color colour) { GUI.color = colour; GUI.DrawTexture(rect, pixel); GUI.color = Color.white; }
        void OnDestroy() { if (pixel != null) Destroy(pixel); }
    }
}
