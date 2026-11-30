#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using KombiShift2.City;
using KombiShift2.Gameplay;
using KombiShift2.UI;
using UnityEditor;
using UnityEngine;

// Kombi Shift > Capture All Screens: plays from the main menu through to the result screen and saves a
// picture of every screen to Docs/Validation/Screens, so layouts can be reviewed from real images.
// Nothing is saved to the career (KombiShiftGameDirector.OutcomeTest).
public sealed class KombiScreenCapture : MonoBehaviour
{
    public const string Key = "KombiShift2.CaptureScreens";
    static string Folder => Path.Combine(Application.dataPath, "..", "Docs", "Validation", "Screens");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Attach()
    {
        if (!EditorPrefs.GetBool(Key, false) || FindAnyObjectByType<KombiScreenCapture>() != null || FindAnyObjectByType<KombiMainMenu>() == null) return;
        var go = new GameObject("Kombi screen capture"); DontDestroyOnLoad(go); go.AddComponent<KombiScreenCapture>();
    }

    IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Folder, name + ".png"));
        Debug.Log("KOMBI_SCREEN captured " + name);
        yield return new WaitForSecondsRealtime(.4f);
    }

    IEnumerator Start()
    {
        Directory.CreateDirectory(Folder);
        foreach (var old in Directory.GetFiles(Folder, "*.png")) File.Delete(old);
        KombiShiftGameDirector.OutcomeTest = true;
        yield return new WaitForSecondsRealtime(1.5f);
        var menu = FindAnyObjectByType<KombiMainMenu>();
        yield return Shot("01-main-menu");
        menu.Activate(1); yield return new WaitForSecondsRealtime(.3f); yield return Shot("02-how-to-play"); menu.ClosePanel();
        menu.Activate(2); yield return new WaitForSecondsRealtime(.3f); yield return Shot("03-settings"); menu.ClosePanel();
        menu.Activate(0); yield return new WaitForSecondsRealtime(.6f);
        var market = FindAnyObjectByType<KombiTripMarket>();
        yield return Shot("04-trip-market");
        var routes = KombiStars.Ordered(market.Location);
        if (routes.Length > 1) { market.SelectTrip(routes[1].id); yield return Shot("05-trip-market-locked"); }
        market.SelectTrip(routes[0].id);
        if (!market.StartSelected()) { Done("could not start the first route"); yield break; }
        yield return new WaitForSecondsRealtime(.5f); yield return Shot("06-loading");

        float until = Time.realtimeSinceStartup + 120f;
        KombiShiftGameDirector director = null;
        while ((director = FindAnyObjectByType<KombiShiftGameDirector>()) == null && Time.realtimeSinceStartup < until) yield return null;
        if (director == null) { Done("driving scene never loaded"); yield break; }
        yield return new WaitForSecondsRealtime(1.5f); yield return Shot("07-briefing");
        while (!director.RaceStarted && Time.realtimeSinceStartup < until) yield return null;
        yield return new WaitForSecondsRealtime(2f); yield return Shot("08-driving-hud");
        director.SetPaused(true); yield return new WaitForSecondsRealtime(.3f); yield return Shot("09-pause"); director.SetPaused(false);
        director.TestShowResult(true, 2, ""); yield return new WaitForSecondsRealtime(.3f); yield return Shot("10-result-won");
        director.TestShowResult(false, 0, "Time ran out before the trip was finished. 12 passengers still waiting at the stops.");
        yield return new WaitForSecondsRealtime(.3f); yield return Shot("11-result-lost");
        Done($"saved to {Folder}");
    }

    void Done(string what)
    {
        Debug.Log("KOMBI_SCREEN done: " + what);
        EditorPrefs.SetBool(Key, false); KombiShiftGameDirector.OutcomeTest = false; Time.timeScale = 1f;
        EditorApplication.isPlaying = false;
    }
}
#endif
