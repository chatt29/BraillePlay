using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Global BACK button with a spoken confirmation.
///
///   1. HOLD Back for 3 seconds (the controller's BACK button sends Backspace;
///      Escape also works on a keyboard).
///   2. A recorded question plays, depending on where the player is:
///        - Main menu (QuitFromScenes)          -> LPQuitGame               "quit the game?"
///        - GameMenu  (LogoutFromScenes)        -> LPLogOut                 "log out?"
///        - A game / lesson scene (after GameMenu) -> LPStopLesson          "stop the lesson?"
///        - Anywhere else                       -> LPGoBackToPreviousPage   "go back?"
///   3. Press ENTER = yes, press BACK = no.  Press R to hear the question again.
///
/// While the question is open, everything else is frozen: other audio is paused and
/// BrailleMapping ignores the keys, so Enter/Back only answer the question.
///
/// Setup: put this file anywhere in Assets (do NOT attach it to an object), and put the audio
/// files LPQuitGame, LPLogOut, LPStopLesson and LPGoBackToPreviousPage directly in a folder
/// called "Resources" (Assets/Resources). Scenes must be in File > Build Settings.
/// </summary>
[DefaultExecutionOrder(-10000)]
public class BackNavigation : MonoBehaviour
{
    public static BackNavigation Instance { get; private set; }

    // -------------------------------------------------------------
    // SETTINGS (change from any script if you need to)
    // -------------------------------------------------------------

    /// <summary>Set to false to temporarily turn Back off (for example during a cutscene).</summary>
    public static bool Enabled = true;

    /// <summary>Keys that mean Back / No.</summary>
    public static KeyCode[] BackKeys = { KeyCode.Backspace, KeyCode.Escape };

    /// <summary>Keys that mean Yes.</summary>
    public static KeyCode[] ConfirmKeys = { KeyCode.Return, KeyCode.KeypadEnter };

    /// <summary>Press this while the question is open to hear it again.</summary>
    public static KeyCode RepeatKey = KeyCode.R;

    /// <summary>How long (seconds) Back must be held before the question plays.</summary>
    public static float HoldSeconds = 3f;

    /// <summary>
    /// false = go back right away after the hold, with no question.
    /// (The quit question is always asked, so the game can never close by accident.)
    /// </summary>
    public static bool ConfirmBeforeGoingBack = true;

    /// <summary>Audio file names (without extension) inside a Resources folder.</summary>
    public static string GoBackClipName = "LPGoBackToPreviousPage";
    public static string LogoutClipName = "LPLogOut";
    public static string QuitClipName = "LPQuitGame";
    public static string StopLessonClipName = "LPStopLesson";

    /// <summary>The scene where the player lands after logging in. Game scenes come after it.</summary>
    public static string GameMenuSceneName = "GameMenu";

    /// <summary>In these scenes, Back asks "quit the game?".</summary>
    public static List<string> QuitFromScenes = new List<string> { "MainMenuNew" };

    /// <summary>In these scenes, Back asks "log out?" and then goes to the previous scene.</summary>
    public static List<string> LogoutFromScenes = new List<string> { "GameMenu" };

    // -------------------------------------------------------------
    // STATE FOR OTHER SCRIPTS
    // -------------------------------------------------------------

    /// <summary>0 to 1: how far through the hold the player is.</summary>
    public static float HoldProgress { get; private set; }

    /// <summary>True during the frame the hold finished.</summary>
    public static bool BackPressedThisFrame { get; private set; }

    /// <summary>True while the question is open. Scripts that read keys themselves should do nothing then.</summary>
    public static bool PromptActive { get; private set; }

    /// <summary>
    /// Optional: for pages that are panels inside one scene. Return true if your page handled
    /// Back itself. Return false to use the normal behaviour. Leave null to always use it.
    /// </summary>
    public static Func<bool> PageBackHandler;

    /// <summary>Fires when the player confirmed LOG OUT (sign the user out here).</summary>
    public static event Action OnLogout;

    /// <summary>Fires when the player confirmed STOP LESSON (save progress here), just before leaving.</summary>
    public static event Action OnStopLesson;

    /// <summary>Fires when the player confirmed QUIT, just before the game closes.</summary>
    public static event Action OnQuitGame;

    /// <summary>Fires after Back loads another scene (argument = its build index).</summary>
    public static event Action<int> OnWentBack;

    // -------------------------------------------------------------
    // INTERNALS
    // -------------------------------------------------------------

    private enum PromptKind { GoBack, Logout, Quit, StopLesson }

    private const int MaxHistory = 32;

    private readonly List<int> history = new List<int>();   // oldest ... newest
    private int currentIndex = -1;
    private bool goingBack;
    private float holdTimer;
    private bool holdFired;

    private AudioSource promptSource;
    private AudioClip promptClip;
    private PromptKind promptKind;
    private bool promptEnding;
    private bool savedListenerPause;
    private BrailleMapping brailleToRestore;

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

        promptSource = gameObject.AddComponent<AudioSource>();
        promptSource.playOnAwake = false;
        promptSource.loop = false;
        promptSource.spatialBlend = 0f;
        promptSource.ignoreListenerPause = true;   // still plays while everything else is paused

        currentIndex = SceneManager.GetActiveScene().buildIndex;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            if (PromptActive)
            {
                AudioListener.pause = savedListenerPause;
                if (brailleToRestore != null) brailleToRestore.enabled = true;
                PromptActive = false;
            }

            SceneManager.sceneLoaded -= OnSceneLoaded;
            Instance = null;
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;

        // Some other script changed scene while the question was open: close it.
        if (PromptActive && !promptEnding)
            EndPrompt(false);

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

    // -------------------------------------------------------------
    // UPDATE
    // -------------------------------------------------------------

    private void Update()
    {
        BackPressedThisFrame = false;

        if (PromptActive)
        {
            UpdatePrompt();
            return;
        }

        if (!Enabled || !AnyKeyHeld(BackKeys))
        {
            // Released (or turned off): reset, so the next hold starts from zero
            holdTimer = 0f;
            holdFired = false;
            HoldProgress = 0f;
            return;
        }

        // Already handled this hold: wait for the button to be released
        if (holdFired) return;

        holdTimer += Time.unscaledDeltaTime;
        HoldProgress = Mathf.Clamp01(holdTimer / Mathf.Max(0.01f, HoldSeconds));

        if (holdTimer < HoldSeconds) return;

        holdFired = true;
        BackPressedThisFrame = true;

        RequestBack();
    }

    private static bool AnyKeyHeld(KeyCode[] keys)
    {
        foreach (KeyCode key in keys)
        {
            if (Input.GetKey(key))
                return true;
        }
        return false;
    }

    private static bool AnyKeyDown(KeyCode[] keys)
    {
        foreach (KeyCode key in keys)
        {
            if (Input.GetKeyDown(key))
                return true;
        }
        return false;
    }

    // -------------------------------------------------------------
    // GOING BACK
    // -------------------------------------------------------------

    /// <summary>Back WITH the spoken question (what the 3-second hold does). Can be called from UI too.</summary>
    public static void RequestBack()
    {
        if (Instance != null)
            Instance.DoRequestBack();
    }

    /// <summary>Back to the previous scene immediately, with no question.</summary>
    public static void GoBack()
    {
        if (Instance != null)
            Instance.DoBack();
    }

    private void DoRequestBack()
    {
        if (PageBackHandler != null && PageBackHandler())
            return;

        PromptKind kind = ChooseKind();

        // Nothing to go back to (quitting does not need a previous scene)
        if (kind != PromptKind.Quit && PeekPrevious() < 0)
        {
            Debug.Log("[BackNavigation] No previous scene to go back to.");
            return;
        }

        // Quitting always asks, even if ConfirmBeforeGoingBack is off
        if (!ConfirmBeforeGoingBack && kind != PromptKind.Quit)
        {
            Execute(kind);
            return;
        }

        string clipName = ClipNameFor(kind);
        AudioClip clip = Resources.Load<AudioClip>(clipName);

        if (clip == null)
        {
            if (kind == PromptKind.Quit)
            {
                Debug.LogWarning("[BackNavigation] Audio '" + clipName + "' not found in Assets/Resources. " +
                                 "Not quitting, because the player cannot be asked.");
            }
            else
            {
                Debug.LogWarning("[BackNavigation] Audio '" + clipName + "' not found in Assets/Resources. " +
                                 "Going back without asking.");
                Execute(kind);
            }
            return;
        }

        StartPrompt(kind, clip);
    }

    private PromptKind ChooseKind()
    {
        string current = SceneManager.GetActiveScene().name;

        if (QuitFromScenes != null && QuitFromScenes.Contains(current))
            return PromptKind.Quit;

        if (LogoutFromScenes != null && LogoutFromScenes.Contains(current))
            return PromptKind.Logout;

        // A game / lesson scene = we got here through GameMenu
        if (current != GameMenuSceneName && FindGameMenuInHistory() >= 0)
            return PromptKind.StopLesson;

        return PromptKind.GoBack;
    }

    private static string ClipNameFor(PromptKind kind)
    {
        switch (kind)
        {
            case PromptKind.Quit: return QuitClipName;
            case PromptKind.Logout: return LogoutClipName;
            case PromptKind.StopLesson: return StopLessonClipName;
            default: return GoBackClipName;
        }
    }

    // What happens when the player answers YES
    private void Execute(PromptKind kind)
    {
        switch (kind)
        {
            case PromptKind.Quit:
                OnQuitGame?.Invoke();
                QuitApplication();
                break;

            case PromptKind.Logout:
                OnLogout?.Invoke();
                DoBack();
                break;

            case PromptKind.StopLesson:
                OnStopLesson?.Invoke();
                DoBackToGameMenu();
                break;

            default:
                DoBack();
                break;
        }
    }

    private static void QuitApplication()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private static string SceneNameOf(int buildIndex)
    {
        if (buildIndex < 0) return "";

        string path = SceneUtility.GetScenePathByBuildIndex(buildIndex);
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }

    // Position of the most recent GameMenu in the history, or -1
    private int FindGameMenuInHistory()
    {
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (SceneNameOf(history[i]) == GameMenuSceneName)
                return i;
        }
        return -1;
    }

    // Returns the previous scene's build index, or -1 if there is none.
    private int PeekPrevious()
    {
        while (history.Count > 0)
        {
            int index = history[history.Count - 1];

            if (index >= 0 && index != currentIndex)
                return index;

            history.RemoveAt(history.Count - 1);
        }

        return -1;
    }

    private void DoBack()
    {
        int previous = PeekPrevious();

        if (previous < 0)
        {
            Debug.Log("[BackNavigation] No previous scene to go back to.");
            return;
        }

        history.RemoveAt(history.Count - 1);

        goingBack = true;
        SceneManager.LoadScene(previous);
        OnWentBack?.Invoke(previous);
    }

    // Stop lesson: jump straight back to GameMenu, even if several game scenes were opened in a row
    private void DoBackToGameMenu()
    {
        int position = FindGameMenuInHistory();

        if (position < 0)
        {
            DoBack();
            return;
        }

        int target = history[position];
        history.RemoveRange(position, history.Count - position);

        goingBack = true;
        SceneManager.LoadScene(target);
        OnWentBack?.Invoke(target);
    }

    // -------------------------------------------------------------
    // THE SPOKEN QUESTION
    // -------------------------------------------------------------

    private void StartPrompt(PromptKind kind, AudioClip clip)
    {
        PromptActive = true;
        promptEnding = false;
        promptKind = kind;
        promptClip = clip;

        // Freeze everything else: pause all other audio and stop BrailleMapping reading keys
        savedListenerPause = AudioListener.pause;
        AudioListener.pause = true;

        BrailleMapping braille = BrailleMapping.Instance;
        if (braille != null && braille.enabled)
        {
            braille.enabled = false;
            brailleToRestore = braille;
        }

        PlayPromptClip();
    }

    private void UpdatePrompt()
    {
        if (promptEnding) return;

        if (AnyKeyDown(ConfirmKeys))
        {
            EndPrompt(true);
            return;
        }

        if (AnyKeyDown(BackKeys))
        {
            EndPrompt(false);
            return;
        }

        if (Input.GetKeyDown(RepeatKey))
            PlayPromptClip();
    }

    private void PlayPromptClip()
    {
        if (promptSource == null || promptClip == null) return;

        promptSource.Stop();
        promptSource.clip = promptClip;
        promptSource.volume = 1f;
        promptSource.Play();
    }

    private void EndPrompt(bool confirmed)
    {
        promptEnding = true;

        if (promptSource != null)
            promptSource.Stop();

        // The player may still be holding Back: make them release it before a new hold counts
        holdFired = true;
        holdTimer = 0f;
        HoldProgress = 0f;

        if (confirmed)
            Execute(promptKind);

        StartCoroutine(RestoreAfterFrame());
    }

    // Wait one frame before un-freezing, so the key that answered the question
    // is not also read by BrailleMapping (for example Back would fire "Delete / No").
    private IEnumerator RestoreAfterFrame()
    {
        yield return null;

        AudioListener.pause = savedListenerPause;

        if (brailleToRestore != null)
            brailleToRestore.enabled = true;

        brailleToRestore = null;
        promptEnding = false;
        PromptActive = false;
    }
}