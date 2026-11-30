using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Kombi Shift > Test Win And Lose Scenarios: plays the driving scene once per scenario (KombiOutcomeTest)
// and writes PASS/FAIL lines to the Console and Docs/Validation/OutcomeTests/results.txt.
[InitializeOnLoad]
public static class KombiOutcomeTestMenu
{
    const string Scene = "Assets/KombiShift2/Scenes/KombiShift_FirstShift.unity";
    const string All = "Win,LoseTime,LoseCrash,LoseIdle";

    static KombiOutcomeTestMenu() { EditorApplication.playModeStateChanged += Changed; }

    [MenuItem("Kombi Shift/Test Win And Lose Scenarios")]
    static void RunAll() => Run(All);
    [MenuItem("Kombi Shift/Test Scenario/Win")] static void RunWin() => Run("Win");
    [MenuItem("Kombi Shift/Test Scenario/Lose - time runs out")] static void RunTime() => Run("LoseTime");
    [MenuItem("Kombi Shift/Test Scenario/Lose - kombi written off")] static void RunCrash() => Run("LoseCrash");
    [MenuItem("Kombi Shift/Test Scenario/Lose - player does nothing")] static void RunIdle() => Run("LoseIdle");

    // Plays from the main menu to the result screen, saving a picture of every screen (KombiScreenCapture).
    [MenuItem("Kombi Shift/Capture All Screens")]
    static void CaptureScreens()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("KOMBI_SCREEN stop Play mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorPrefs.SetBool(KombiScreenCapture.Key, true);
        EditorSceneManager.OpenScene("Assets/KombiShift2/Scenes/KombiMainMenu.unity");
        EditorApplication.EnterPlaymode();
    }

    static void Run(string queue)
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("KOMBI_TEST stop Play mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (File.Exists(KombiOutcomeTest.ResultsPath)) File.Delete(KombiOutcomeTest.ResultsPath);
        EditorPrefs.SetString(KombiOutcomeTest.QueueKey, queue); EditorPrefs.SetBool(KombiOutcomeTest.DoneKey, false);
        Play();
    }
    static void Play()
    {
        if (EditorSceneManager.GetActiveScene().path != Scene) EditorSceneManager.OpenScene(Scene);
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredEditMode) return;
        string queue = EditorPrefs.GetString(KombiOutcomeTest.QueueKey, "");
        if (string.IsNullOrEmpty(queue)) return;
        if (!EditorPrefs.GetBool(KombiOutcomeTest.DoneKey, false))
        { EditorPrefs.DeleteKey(KombiOutcomeTest.QueueKey); Debug.LogWarning("KOMBI_TEST stopped before the scenario finished."); return; }
        var rest = queue.Split(',').Skip(1).ToArray();
        EditorPrefs.SetBool(KombiOutcomeTest.DoneKey, false);
        if (rest.Length == 0)
        {
            EditorPrefs.DeleteKey(KombiOutcomeTest.QueueKey);
            var lines = File.Exists(KombiOutcomeTest.ResultsPath) ? File.ReadAllLines(KombiOutcomeTest.ResultsPath).Where(l => l.Contains(" PASS ") || l.Contains(" FAIL ")).ToArray() : new string[0];
            Debug.Log("KOMBI_TEST SUMMARY\n" + string.Join("\n", lines) + "\nFull log: " + KombiOutcomeTest.ResultsPath);
            return;
        }
        EditorPrefs.SetString(KombiOutcomeTest.QueueKey, string.Join(",", rest));
        EditorApplication.delayCall += Play;
    }
}
