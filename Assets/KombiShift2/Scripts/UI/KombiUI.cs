using UnityEngine;

namespace KombiShift2.UI
{
    // One visual language for every screen (menu, Trip Market, briefing, pause, results, loading), so
    // they read as one designed game rather than separate default-skin panels:
    // - type: Barlow Condensed (ExtraBold Italic for display, SemiBold for text), never Unity's default font;
    // - colour: dark asphalt panels, chalk-white text, one kombi-amber accent for "go/primary",
    //   red only for failure, muted teal-grey for secondary information;
    // - shapes: flat panels with a thin amber top rule and a left accent bar, no bevels or gradients;
    // - hierarchy: one dominant element per screen (a big header or number), facts as stat tiles,
    //   one primary (amber) button and plain secondary buttons.
    public static class KombiUI
    {
        public static readonly Color Asphalt = new(.024f, .038f, .045f, .96f);
        public static readonly Color Panel = new(.04f, .065f, .076f, .97f);
        public static readonly Color Tile = new(.07f, .105f, .118f, 1f);
        public static readonly Color Amber = new(.95f, .66f, .22f);
        public static readonly Color AmberDark = new(.72f, .48f, .15f);
        public static readonly Color Chalk = new(.94f, .95f, .91f);
        public static readonly Color Muted = new(.66f, .75f, .76f);
        public static readonly Color Fail = new(.92f, .3f, .24f);
        public static readonly Color Win = new(.36f, .86f, .5f);

        static Texture2D pixel; static Font display, text;
        static GUIStyle huge, title, heading, body, small, number, buttonStyle;
        public static Font Display => display ??= Resources.Load<Font>("Fonts/BarlowCondensed-ExtraBoldItalic");
        public static Font Text => text ??= Resources.Load<Font>("Fonts/BarlowCondensed-SemiBold");
        public static Texture2D Pixel { get { if (pixel == null) { pixel = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; pixel.SetPixel(0, 0, Color.white); pixel.Apply(); } return pixel; } }

        static GUIStyle Make(Font font, int size, TextAnchor anchor = TextAnchor.UpperLeft, bool wrap = false)
        { var s = new GUIStyle(GUI.skin.label) { font = font, fontSize = size, alignment = anchor, wordWrap = wrap, richText = true, clipping = TextClipping.Overflow }; s.normal.textColor = Color.white; return s; }
        public static GUIStyle Huge => huge ??= Make(Display, 76);
        public static GUIStyle Title => title ??= Make(Display, 40);
        public static GUIStyle Heading => heading ??= Make(Text, 24);
        public static GUIStyle Body => body ??= Make(Text, 19, TextAnchor.UpperLeft, true);
        public static GUIStyle Small => small ??= Make(Text, 16, TextAnchor.UpperLeft, true);
        public static GUIStyle Number => number ??= Make(Display, 44);
        static GUIStyle ButtonText => buttonStyle ??= Make(Text, 22, TextAnchor.MiddleCenter);

        public static void Fill(Rect r, Color c) { var old = GUI.color; GUI.color = c; GUI.DrawTexture(r, Pixel); GUI.color = old; }
        public static void Label(Rect r, string value, GUIStyle style, Color colour) { var old = GUI.color; GUI.color = colour; GUI.Label(r, value, style); GUI.color = old; }

        // Flat panel: asphalt fill, amber rule along the top.
        public static void PanelBox(Rect r, Color? accent = null) { Fill(r, Panel); Fill(new Rect(r.x, r.y, r.width, 4f), accent ?? Amber); }
        // A darkened full-screen backdrop behind modal screens (the game stays faintly visible).
        public static void Dim(float alpha = .72f) => Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(.01f, .018f, .022f, alpha));

        // Stat tile: small caps label over one big number, like a race results card.
        public static void StatTile(Rect r, string caption, string value, Color? valueColour = null)
        {
            Fill(r, Tile); Fill(new Rect(r.x, r.y, 3f, r.height), Amber);
            Label(new Rect(r.x + 14, r.y + 8, r.width - 20, 20), caption.ToUpperInvariant(), Small, Muted);
            Label(new Rect(r.x + 14, r.y + 26, r.width - 20, 48), value, Number, valueColour ?? Chalk);
        }

        // Flat button: primary = amber with dark text; secondary = dark tile with white text. Hover lifts.
        public static bool Button(Rect r, string caption, bool primary = false, bool enabled = true)
        {
            bool hover = enabled && r.Contains(Event.current.mousePosition);
            Color fill = !enabled ? new Color(.1f, .13f, .14f) : primary ? (hover ? new Color(1f, .74f, .3f) : Amber) : (hover ? new Color(.16f, .26f, .29f) : Tile);
            Fill(r, fill);
            if (!primary && enabled) Fill(new Rect(r.x, r.yMax - 2f, r.width, 2f), hover ? Amber : new Color(.22f, .34f, .36f));
            Label(r, caption.ToUpperInvariant(), ButtonText, !enabled ? Muted * .7f : primary ? new Color(.06f, .08f, .08f) : Chalk);
            if (enabled && Event.current.type == EventType.MouseDown && Event.current.button == 0 && hover) { Event.current.Use(); return true; }
            return false;
        }

        // Plain menu row (main menu, pause): text only; the selected row is amber with a thin bar on its left.
        static GUIStyle menuStyle;
        public static GUIStyle MenuText => menuStyle ??= Make(Text, 34, TextAnchor.MiddleLeft);
        public static bool MenuRow(Rect r, string caption, bool selected, bool enabled = true)
        {
            if (selected) Fill(new Rect(r.x, r.y + 10f, 4f, r.height - 20f), Amber);
            Label(new Rect(r.x + 22f, r.y, r.width - 22f, r.height), caption.ToUpperInvariant(), MenuText, !enabled ? new Color(1f, 1f, 1f, .25f) : selected ? Amber : new Color(1f, 1f, 1f, .78f));
            return enabled && Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition) && Use();
        }
        static bool Use() { Event.current.Use(); return true; }
        public static bool Hovered(Rect r) => Event.current.type == EventType.MouseMove && r.Contains(Event.current.mousePosition);

        // A number with a small caption underneath, no box (results, pause).
        public static void Figure(Rect r, string value, string caption, Color? colour = null)
        {
            Label(new Rect(r.x, r.y, r.width, 54f), value, Number, colour ?? Chalk);
            Label(new Rect(r.x + 2f, r.y + 52f, r.width, 22f), caption.ToUpperInvariant(), Small, Muted);
        }

        // A thin progress bar with an amber fill.
        public static void Bar(Rect r, float fraction, Color? colour = null)
        { Fill(r, new Color(.18f, .23f, .24f)); Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(fraction), r.height), colour ?? Amber); }

        // Scales GUI so layouts are authored at 1280x800 and fit any screen (letterboxed, centred).
        public static Matrix4x4 Begin(out float width, out float height)
        {
            var previous = GUI.matrix;
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 800f);
            width = Screen.width / scale; height = Screen.height / scale;
            GUI.matrix = Matrix4x4.Scale(Vector3.one * scale);
            return previous;
        }
    }
}
