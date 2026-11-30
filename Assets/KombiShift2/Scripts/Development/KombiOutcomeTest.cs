#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using KombiShift2.City;
using KombiShift2.Gameplay;
using KombiShift2.Vehicle;
using UnityEditor;
using UnityEngine;

// Automated win/lose checks on the real driving scene (menu: Kombi Shift > Test Win And Lose Scenarios).
// Each scenario is one Play-mode run of the first CBD route with the real director, stations and rivals.
// The player's kombi is teleported into stop bays instead of being driven, so this tests the rules
// (boarding, drop-offs, the terminal refusing to finish while people wait, win, each loss), not driving.
// Nothing is saved to the career, stars or location (KombiShiftGameDirector.OutcomeTest).
public sealed class KombiOutcomeTest : MonoBehaviour
{
    public const string QueueKey = "KombiShift2.OutcomeTest.Queue", DoneKey = "KombiShift2.OutcomeTest.Done";
    public static string ResultsPath => Path.Combine(Application.dataPath, "..", "Docs", "Validation", "OutcomeTests", "results.txt");
    public static string CurrentMode => (EditorPrefs.GetString(QueueKey, "").Split(',').FirstOrDefault() ?? "").Trim();

    string mode; KombiShiftGameDirector director; Rigidbody body; bool holding; Vector3 holdPosition; Quaternion holdRotation;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Prepare()
    {
        KombiShiftGameDirector.OutcomeTest = false;
        if (string.IsNullOrEmpty(CurrentMode)) return;
        KombiShiftGameDirector.OutcomeTest = true;
        KombiChallenge.Selected = KombiStage.Morning;
        CityTripSelection.Selected = KombiStars.Ordered(CityTripCatalog.Load().hub ?? "CBD").FirstOrDefault();
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Attach()
    {
        if (string.IsNullOrEmpty(CurrentMode) || FindFirstObjectByType<KombiShiftGameDirector>() == null) return;
        var go = new GameObject("Kombi outcome test"); go.AddComponent<KombiOutcomeTest>().mode = CurrentMode;
    }

    IEnumerator Start()
    {
        director = FindFirstObjectByType<KombiShiftGameDirector>();
        Log($"=== {mode} on {CityTripSelection.Selected?.Label} ===");
        float until = Time.realtimeSinceStartup + 60f;
        while (!director.RaceStarted && Time.realtimeSinceStartup < until) yield return null;
        if (!director.RaceStarted) { Result(false, "race never started"); yield break; }
        body = director.Vehicle.GetComponent<Rigidbody>();
        RCCP.SetControl(director.Vehicle, false);
        Log($"race started: target {director.MinimumPassengers}, demand {CityTripSession.TotalDemand}, time {director.TimeRemaining:0} s, stops {director.StopCount}");
        IEnumerator run = mode switch
        {
            "Win" => Win(), "LoseTime" => LoseTime(), "LoseCrash" => LoseCrash(), "LoseIdle" => LoseIdle(),
            _ => Fail("unknown scenario " + mode)
        };
        yield return run;
    }

    void FixedUpdate()
    {
        if (!holding || body == null) return;
        body.position = holdPosition; body.rotation = holdRotation; body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
    }

    // Parks the player's kombi in [station]'s bay, 4 m behind the stop, facing the stop direction.
    void ParkAt(PassengerStation station)
    {
        Vector3 f = station.ServicePoint.forward; f.y = 0f; f.Normalize();
        holdPosition = station.ServicePoint.position - f * 4f + Vector3.up * .15f; holdRotation = Quaternion.LookRotation(f);
        director.Vehicle.transform.SetPositionAndRotation(holdPosition, holdRotation);
        body.position = holdPosition; body.rotation = holdRotation; body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
        holding = true; Physics.SyncTransforms();
    }

    // Waits at a stop until boarding/alighting has finished for 1.5 s (or [seconds] pass).
    IEnumerator Serve(PassengerStation station, float seconds = 45f)
    {
        float idleSince = -1f, end = Time.time + seconds;
        yield return new WaitForSeconds(1f);
        while (Time.time < end && !director.Finished)
        {
            if (director.Servicing) idleSince = -1f;
            else if (idleSince < 0f) idleSince = Time.time;
            else if (Time.time - idleSince > 1.5f) break;
            yield return null;
        }
    }

    IEnumerator Win()
    {
        foreach (var rival in director.Rivals) if (rival != null) rival.gameObject.SetActive(false);
        var stations = director.Stations; var terminal = stations.First(s => s.Terminal);
        // Small queues the player alone can carry: 6 at the rank, 3 at each other stop.
        int Keep(int i) => i == 0 ? 6 : 3;
        int total = 0;
        for (int i = 0; i < stations.Length; i++) if (!stations[i].Terminal) total += Mathf.Min(Keep(i), stations[i].WaitingCount);
        // Target first, so the director never sees the smaller queues against the old target.
        director.TestSetTarget(total);
        for (int i = 0; i < stations.Length; i++)
        {
            var s = stations[i]; if (s.Terminal) continue; int kept = 0;
            foreach (var p in s.People) if (p != null && !p.Collected) { if (kept < Keep(i)) kept++; else Destroy(p.gameObject); }
        }
        yield return null;
        Log($"win setup: rivals removed, {total} waiting, target {total} (carry everyone)");

        // 1. The terminal must refuse to finish while people still wait at the stops.
        ParkAt(terminal); yield return new WaitForSeconds(4f);
        bool refused = !director.Finished && director.StrandedPassengers > 0;
        Check(refused, $"terminal refuses to finish while {director.StrandedPassengers} wait at the stops (notice: \"{director.Notice}\")");

        // 2. Visit every pickup stop (up to three passes) until nobody is waiting and nobody is aboard for a stop.
        for (int pass = 0; pass < 3 && (director.StrandedPassengers > 0 || director.Trips.Any(t => t.state != TripState.Completed && !stations[t.destination].Terminal)); pass++)
            foreach (var s in stations.Where(x => !x.Terminal))
            {
                ParkAt(s); yield return Serve(s);
                Log($"pass {pass + 1} at {s.name}: aboard {director.Passengers}, delivered {director.Delivered}, still waiting {director.StrandedPassengers}");
            }
        Check(director.StrandedPassengers == 0, $"every stop cleared ({director.StrandedPassengers} left)");

        // 3. Terminal: everyone off, trip won, stars awarded.
        ParkAt(terminal);
        float end = Time.time + 60f; while (!director.Finished && Time.time < end) yield return null;
        Result(director.Finished && director.Success && director.StarsEarned >= 1,
            $"finished {director.Finished}, won {director.Success}, delivered {director.Delivered}/{director.MinimumPassengers}, stars {director.StarsEarned}, reason \"{director.FailReason}\"");
    }

    IEnumerator LoseTime()
    {
        director.TestSetTimeRemaining(3f);
        float end = Time.realtimeSinceStartup + 20f; while (!director.Finished && Time.realtimeSinceStartup < end) yield return null;
        Result(director.Finished && !director.Success && director.FailReason.StartsWith("Time"), $"finished {director.Finished}, won {director.Success}, reason \"{director.FailReason}\"");
    }

    IEnumerator LoseCrash()
    {
        director.Condition.ApplyDamage(200f);
        float end = Time.realtimeSinceStartup + 10f; while (!director.Finished && Time.realtimeSinceStartup < end) yield return null;
        Result(director.Finished && !director.Success && director.FailReason.Contains("written off"), $"health {director.Condition.Health:0}, finished {director.Finished}, reason \"{director.FailReason}\"");
    }

    // The player never moves: the rivals race, load and deliver, and the player must lose.
    IEnumerator LoseIdle()
    {
        holdPosition = body.position; holdRotation = body.rotation; holding = true;
        Time.timeScale = 3f;
        float end = Time.realtimeSinceStartup + 400f, nextReport = 0f;
        while (!director.Finished && Time.realtimeSinceStartup < end)
        {
            if (Time.realtimeSinceStartup >= nextReport)
            {
                nextReport = Time.realtimeSinceStartup + 10f;
                Log($"t={director.Duration - director.TimeRemaining:0}s rivals carried {director.RivalPassengers}, waiting {director.StrandedPassengers}, " +
                    string.Join("; ", director.Rivals.Where(r => r != null).Select(r => $"{r.name.Replace("Rival Kombi - ", "")}: {r.State} {r.Onboard} aboard, {r.Activity}")));
            }
            yield return null;
        }
        Time.timeScale = 1f;
        Check(director.RivalPassengers > 0, $"rivals picked up passengers ({director.RivalPassengers})");
        Result(director.Finished && !director.Success, $"finished {director.Finished}, won {director.Success}, rivals carried {director.RivalPassengers}, reason \"{director.FailReason}\"");
    }

    IEnumerator Fail(string why) { Result(false, why); yield break; }

    void Check(bool ok, string what) => Log((ok ? "  ok   " : "  FAIL ") + what);
    void Result(bool ok, string what)
    {
        Log($"{(ok ? "PASS" : "FAIL")} {mode}: {what}");
        Time.timeScale = 1f; EditorPrefs.SetBool(DoneKey, true); EditorApplication.isPlaying = false;
    }
    static void Log(string line)
    {
        Debug.Log("KOMBI_TEST " + line);
        Directory.CreateDirectory(Path.GetDirectoryName(ResultsPath));
        File.AppendAllText(ResultsPath, $"{DateTime.Now:HH:mm:ss} {line}\n");
    }
}
#endif
