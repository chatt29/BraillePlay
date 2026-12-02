using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Global BACK button. HOLD Back for 3 seconds (the controller's BACK button sends Backspace;
/// Escape also works on a normal keyboard) and the game returns to the previous scene.
/// A short press does nothing here, so Backspace keeps working as Delete / No.
///
/// - Creates itself when the game starts and survives scene changes. No setup needed:
///   just put this file anywhere in Assets (do NOT attach it to an object).
/// - Runs before every other script (execution order -10000), so it takes priority.
/// - Remembers the scenes you visited, so Back works like a browser back button.
/// - Scenes must be listed in File > Build Settings (Scenes In Build).
/// </summary>
[DefaultExecutionOrder(-10000)]
public class BackNavigation : MonoBehaviour
{
    public static BackNavigation Instance { get; private set; }

    /// <summary>Set to false to temporarily turn Back off (for example during a cutscene).</summary>
    public static bool Enabled = true;

    /// <summary>Keys that trigger Back. Change at runtime if you need to.</summary>
    public static KeyCode[] BackKeys = { KeyCode.Backspace, KeyCode.Escape };

    /// <summary>How long (seconds) the Back button must be held before it goes back.</summary>
    public static float HoldSeconds = 3f;

    /// <summary>0 to 1: how far through the hold the player is (use it for a sound or progress bar).</summary>
    public static float HoldProgress { get; private set; }

    /// <summary>True during the frame the hold finished and Back fired.</summary>
    public static bool BackPressedThisFrame { get; private set; }

    /// <summary>
    /// Optional: for pages that are panels inside one scene. Return true if your page
    /// handled Back itself (for example closed a panel). Return false to go back a scene.
    /// Leave null if you want Back to ALWAYS go to the previous scene.
    /// </summary>
    public static Func<bool> PageBackHandler;

    /// <summary>Fires after Back loads a previous scene (argument = its build index).</summary>
    public static event Action<int> OnWentBack;

    private const int MaxHistory = 32;

    private readonly List<int> history = new List<int>();   // oldest ... newest
    private int currentIndex = -1;
    private bool goingBack;
    private float holdTimer;
    private bool holdFired;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        new GameObject("BackNavigation").AddComponent<BackNavigation>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        currentIndex = SceneManager.GetActiveScene().buildIndex;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Instance = null;
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;

        // Remember the scene we just left (unless we got here by pressing Back,
        // or it is the same scene reloading).
        if (!goingBack && currentIndex >= 0 && scene.buildIndex != currentIndex)
        {
            history.Add(currentIndex);
            if (history.Count > MaxHistory)
                history.RemoveAt(0);
        }

        goingBack = false;
        currentIndex = scene.buildIndex;
    }

    private void Update()
    {
        BackPressedThisFrame = false;

        if (!Enabled || !BackKeyHeld())
        {
            // Released (or turned off): reset, so the next hold starts from zero
            holdTimer = 0f;
            holdFired = false;
            HoldProgress = 0f;
            return;
        }

        // Already went back for this hold: wait for the button to be released
        if (holdFired) return;

        holdTimer += Time.unscaledDeltaTime;
        HoldProgress = Mathf.Clamp01(holdTimer / Mathf.Max(0.01f, HoldSeconds));

        if (holdTimer < HoldSeconds) return;

        holdFired = true;
        BackPressedThisFrame = true;

        if (PageBackHandler != null && PageBackHandler())
            return;

        GoBack();
    }

    private static bool BackKeyHeld()
    {
        foreach (KeyCode key in BackKeys)
        {
            if (Input.GetKey(key))
                return true;
        }
        return false;
    }

    /// <summary>Go back one scene. You can also call this from a UI button.</summary>
    public static void GoBack()
    {
        if (Instance != null)
            Instance.DoBack();
    }

    private void DoBack()
    {
        while (history.Count > 0)
        {
            int previous = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);

            if (previous == currentIndex || previous < 0)
                continue;

            goingBack = true;
            SceneManager.LoadScene(previous);
            OnWentBack?.Invoke(previous);
            return;
        }

        Debug.Log("[BackNavigation] No previous scene to go back to.");
    }
}