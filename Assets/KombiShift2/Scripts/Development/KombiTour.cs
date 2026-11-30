using System;
using System.Collections;
using System.IO;
using System.Linq;
using KombiShift2.City;
using KombiShift2.Gameplay;
using KombiShift2.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

// Automated screen tour for reviewing the game without a person at the keyboard.
// Start the built game with:  KombiShift2.x86_64 --kombi-tour [--kombi-tour-out=/path/to/folder]
// It visits every screen, races from the start line, loads at the rank, pauses, shows both result
// screens, saves numbered screenshots plus tour.txt, then quits. Nothing is saved to the career.
public sealed class KombiTour : MonoBehaviour
{
    string folder; KombiShiftGameDirector director; Rigidbody body; bool holding; Vector3 holdPosition; Quaternion holdRotation; int shot;

    static bool Requested => Environment.GetCommandLineArgs().Any(a => a == "--kombi-tour");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Attach()
    {
        if (!Requested || FindAnyObjectByType<KombiTour>() != null) return;
        var go = new GameObject("Kombi tour"); DontDestroyOnLoad(go); go.AddComponent<KombiTour>();
    }

    void Log(string line)
    {
        Debug.Log("KOMBI_TOUR " + line);
        File.AppendAllText(Path.Combine(folder, "tour.txt"), $"{Time.realtimeSinceStartup,7:0.0}s  {line}\n");
    }

    IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        string file = Path.Combine(folder, $"{++shot:00}-{name}.png");
        ScreenCapture.CaptureScreenshot(file);
        Log("screenshot " + Path.GetFileName(file));
        yield return new WaitForSecondsRealtime(.5f);
    }

    void FixedUpdate()
    {
        if (!holding || body == null) return;
        body.position = holdPosition; body.rotation = holdRotation; body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
    }

    IEnumerator Start()
    {
        string arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--kombi-tour-out="));
        folder = arg != null ? arg.Substring("--kombi-tour-out=".Length) : Path.Combine(Application.persistentDataPath, "tour");
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder)) File.Delete(old);
        KombiShiftGameDirector.OutcomeTest = true;
        Log($"tour started, screen {Screen.width}x{Screen.height}");

        yield return new WaitForSecondsRealtime(2f);
        var menu = FindAnyObjectByType<KombiMainMenu>();
        if (menu == null) { Log("FAIL no main menu"); Quit(); yield break; }
        yield return Shot("main-menu");
        menu.Activate(1); yield return new WaitForSecondsRealtime(.4f); yield return Shot("how-to-play"); menu.ClosePanel();
        menu.Activate(2); yield return new WaitForSecondsRealtime(.4f); yield return Shot("settings"); menu.ClosePanel();
        menu.Activate(0); yield return new WaitForSecondsRealtime(1f);
        var market = FindAnyObjectByType<KombiTripMarket>();
        yield return Shot("trip-market");
        var routes = KombiStars.Ordered(market.Location);
        Log($"market at {market.Location}: {routes.Length} routes");
        if (routes.Length > 1) { market.SelectTrip(routes[1].id); yield return new WaitForSecondsRealtime(.3f); yield return Shot("trip-market-locked"); }
        market.SelectTrip(routes[0].id);
        float loadStart = Time.realtimeSinceStartup;
        if (!market.StartSelected())
        {
            Log("market refused to start (day over?); starting the first route directly");
            CityTripSelection.Selected = routes[0]; KombiChallenge.Selected = KombiCareer.CurrentStage;
            SceneManager.LoadSceneAsync("KombiShift_FirstShift");
        }
        yield return new WaitForSecondsRealtime(.6f); yield return Shot("loading");

        while ((director = FindAnyObjectByType<KombiShiftGameDirector>()) == null && Time.realtimeSinceStartup - loadStart < 300f) yield return null;
        if (director == null) { Log("FAIL driving scene never loaded"); Quit(); yield break; }
        Log($"driving scene loaded in {Time.realtimeSinceStartup - loadStart:0.0} s; route {CityTripSelection.Selected?.Label}, target {director.MinimumPassengers}, demand {CityTripSession.TotalDemand}, clock {director.TimeRemaining:0} s");
        yield return new WaitForSecondsRealtime(1.5f); yield return Shot("briefing");
        while (!director.RaceStarted && Time.realtimeSinceStartup - loadStart < 400f) yield return null;
        body = director.Vehicle.GetComponent<Rigidbody>();
        Log("GO");

        // Watch the race from the start line: the rivals should leave and head for the rank.
        for (int i = 0; i < 4; i++)
        {
            yield return new WaitForSecondsRealtime(3f);
            Log("race: " + RivalStatus());
            yield return Shot($"race-{i + 1}");
        }

        // Put the player kombi in the rank bay and let it load.
        var rank = director.Stations.FirstOrDefault(s => s != null && !s.Terminal);
        if (rank != null)
        {
            Vector3 f = rank.ServicePoint.forward; f.y = 0f; f.Normalize();
            holdPosition = rank.ServicePoint.position - f * 4f + Vector3.up * .15f; holdRotation = Quaternion.LookRotation(f);
            director.Vehicle.transform.SetPositionAndRotation(holdPosition, holdRotation); body.position = holdPosition; body.rotation = holdRotation;
            holding = true; Physics.SyncTransforms();
            yield return new WaitForSecondsRealtime(2f); yield return Shot("boarding");
            float until = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < until && (director.Servicing || director.Passengers == 0)) yield return null;
            Log($"after rank: aboard {director.Passengers}, waiting at stops {director.StrandedPassengers}; " + RivalStatus());
            yield return Shot("loaded");
            holding = false;
        }

        // Release the player and keep watching the rivals: they must keep moving between stops.
        for (int i = 0; i < 8; i++)
        {
            yield return new WaitForSecondsRealtime(5f);
            Log($"later +{(i + 1) * 5}s: " + RivalStatus());
            if (i == 1 || i == 7) yield return Shot($"rivals-later-{i + 1}");
        }
        director.SetPaused(true); yield return new WaitForSecondsRealtime(.5f); yield return Shot("pause"); director.SetPaused(false);
        director.TestShowResult(true, 2, ""); yield return new WaitForSecondsRealtime(.5f); yield return Shot("result-won");
        director.TestShowResult(false, 0, "Time ran out before the trip was finished. 12 passengers still waiting at the stops.");
        yield return new WaitForSecondsRealtime(.5f); yield return Shot("result-lost");
        Log("tour finished");
        Quit();
    }

    string RivalStatus() => director == null || director.Rivals == null ? "" :
        string.Join(" | ", director.Rivals.Where(r => r != null).Select(r => $"{r.name.Replace("Rival Kombi - ", "")}: {(r.isActiveAndEnabled ? r.State.ToString() : "gone")}, {r.Onboard} aboard, {r.GetComponent<Rigidbody>().linearVelocity.magnitude * 3.6f:0} km/h at {r.transform.position:F0}, \"{r.Activity}\"{(r.Blocker.Length > 0 ? ", blocked by " + r.Blocker : "")}"));

    void Quit()
    {
        KombiShiftGameDirector.OutcomeTest = false;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
