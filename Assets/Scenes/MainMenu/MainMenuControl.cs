using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// Main menu with UI (buttons + prince speech bubble) and the same audio flow
/// as AudioMainMenu: Greeting -> Instructions -> Menu.
///
/// Input comes from BrailleMapping's static events:
///   OnUp / OnDown      : previous / next item (wraps around)
///   OnRight / OnSubmit : select current item (also skips the intro)
///   OnLeft / OnRepeat  : replay the instructions, then re-announce the item
///
/// All voice comes from your recorded clips. The text fields are only
/// subtitles shown in the speech bubble.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class MainMenuControl : MonoBehaviour
{
    [System.Serializable]
    public class MenuOption
    {
        [Header("Button")]
        public Button button;

        [Header("Scene")]
        [Tooltip("Scene to load when selected. Must be added in File > Build Settings.")]
        public string sceneName;

        [Header("Prince Speech (subtitle text)")]
        [TextArea(2, 4)]
        public string selectedSpeech;

        [Header("Prince Voice (your recordings)")]
        [Tooltip("Played when this item is focused, e.g. \"Login as student\"")]
        public AudioClip audioClip;

        [Tooltip("Optional: played right before the scene loads, e.g. \"Logging in\"")]
        public AudioClip selectedClip;

        [Tooltip("Optional extra actions that run just before the scene loads")]
        public UnityEvent onSelect;
    }

    [Header("Menu Options (order = navigation order)")]
    public MenuOption[] options = new MenuOption[3];

    [Header("Prince Speech Bubble")]
    public TMP_Text speechBubbleText;
    public GameObject speechBubbleObject;

    [Header("Intro audio")]
    public AudioClip greetingClip;
    public AudioClip instructionsClip;

    [Header("Intro subtitles")]
    [TextArea(2, 4)]
    public string welcomeSpeech = "Welcome to Braille Play.";
    [TextArea(2, 4)]
    public string instructionSpeech = "Use up and down to choose an option. Press submit to select.";

    [Header("Optional feedback sounds")]
    public AudioClip moveSound;
    public AudioClip wrapSound;

    [Header("Selection Visual Effect")]
    public Color normalColor = Color.white;
    public Color selectedColor = new Color(1f, 0.85f, 0.25f);
    public Vector3 normalScale = Vector3.one;
    public Vector3 selectedScale = new Vector3(1.08f, 1.08f, 1f);

    [Header("Behaviour")]
    public bool wrapAround = true;
    public bool allowSkipIntro = true;
    [Tooltip("Seconds of silence before the greeting starts")]
    public float startupDelay = 0.5f;
    [Tooltip("Seconds of silence between greeting and instructions")]
    public float pauseBetweenClips = 0.4f;
    [Tooltip("Used only if no intro clips are assigned yet (so you can test without recordings)")]
    public float introFallbackSeconds = 3.5f;

    [Header("Keyboard Backup")]
    public KeyCode keyboardUp = KeyCode.UpArrow;
    public KeyCode keyboardDown = KeyCode.DownArrow;
    public KeyCode keyboardSubmit = KeyCode.Return;
    public KeyCode keyboardRepeat = KeyCode.R;

    [Header("Direction Fix")]
    [Tooltip("Turn this ON if pressing Down goes up, or pressing Up goes down.")]
    public bool flipVerticalInput = true;

    private enum State { Intro, Menu, Busy }

    private AudioSource audioSource;
    private State state = State.Intro;
    private int index = -1;
    private Coroutine running;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 0f;

        DisableAllButtons();
        ClearSelectionEffect();
    }

    private void OnEnable()
    {
        BrailleMapping.OnUp += HandleUp;
        BrailleMapping.OnDown += HandleDown;
        BrailleMapping.OnLeft += HandleReplay;
        BrailleMapping.OnRepeat += HandleReplay;
        BrailleMapping.OnRight += HandleSelect;
        BrailleMapping.OnSubmit += HandleSelect;
        BrailleMapping.OnLogin += HandleSelect;
    }

    private void OnDisable()
    {
        BrailleMapping.OnUp -= HandleUp;
        BrailleMapping.OnDown -= HandleDown;
        BrailleMapping.OnLeft -= HandleReplay;
        BrailleMapping.OnRepeat -= HandleReplay;
        BrailleMapping.OnRight -= HandleSelect;
        BrailleMapping.OnSubmit -= HandleSelect;
        BrailleMapping.OnLogin -= HandleSelect;
    }

    private void Start()
    {
        running = StartCoroutine(IntroRoutine());
    }

    private void Update()
    {
        if (Input.GetKeyDown(keyboardUp)) HandleUp();
        if (Input.GetKeyDown(keyboardDown)) HandleDown();
        if (Input.GetKeyDown(keyboardSubmit)) HandleSelect();
        if (Input.GetKeyDown(keyboardRepeat)) HandleReplay();
    }

    // ------------------------------------------------------------------
    // Input handlers
    // ------------------------------------------------------------------

    private void HandleUp()
    {
        if (state != State.Menu) return;
        Move(flipVerticalInput ? +1 : -1);
    }

    private void HandleDown()
    {
        if (state != State.Menu) return;
        Move(flipVerticalInput ? -1 : +1);
    }

    private void HandleReplay()
    {
        if (state == State.Menu) Replay();
    }

    private void HandleSelect()
    {
        if (state == State.Intro && allowSkipIntro) SkipIntro();
        else if (state == State.Menu) Select();
    }

    // ------------------------------------------------------------------
    // Flow
    // ------------------------------------------------------------------

    private IEnumerator IntroRoutine()
    {
        state = State.Intro;
        DisableAllButtons();
        ShowSpeechBubble(true);

        if (startupDelay > 0f) yield return new WaitForSecondsRealtime(startupDelay);

        if (greetingClip == null && instructionsClip == null)
        {
            // No recordings yet: show subtitle and wait so the scene is still testable.
            ShowSubtitle(welcomeSpeech + " " + instructionSpeech);
            yield return new WaitForSecondsRealtime(introFallbackSeconds);
        }
        else
        {
            ShowSubtitle(welcomeSpeech);
            yield return PlayAndWait(greetingClip);

            if (pauseBetweenClips > 0f) yield return new WaitForSecondsRealtime(pauseBetweenClips);

            ShowSubtitle(instructionSpeech);
            yield return PlayAndWait(instructionsClip);
        }

        EnterMenu();
    }

    private void SkipIntro()
    {
        if (running != null) StopCoroutine(running);
        audioSource.Stop();
        EnterMenu();
    }

    private void EnterMenu()
    {
        state = State.Menu;
        EnableAllButtons();
        index = 0;
        FocusItem(index);
    }

    private void Replay()
    {
        if (running != null) StopCoroutine(running);
        running = StartCoroutine(ReplayRoutine());
    }

    private IEnumerator ReplayRoutine()
    {
        state = State.Busy;
        ShowSubtitle(instructionSpeech);
        yield return PlayAndWait(instructionsClip);
        state = State.Menu;
        FocusItem(index);
    }

    // ------------------------------------------------------------------
    // Navigation
    // ------------------------------------------------------------------

    private void Move(int direction)
    {
        if (options == null || options.Length == 0) return;

        int next = index + direction;
        bool wrapped = false;

        if (next < 0 || next >= options.Length)
        {
            if (!wrapAround)
            {
                FocusItem(index); // edge: just re-announce where they are
                return;
            }
            next = (next + options.Length) % options.Length;
            wrapped = true;
        }

        index = next;

        AudioClip feedback = wrapped && wrapSound != null ? wrapSound : moveSound;
        FocusItem(index);
        if (feedback != null) audioSource.PlayOneShot(feedback);
    }

    /// <summary>Highlights the item, updates the subtitle and plays its focus clip.</summary>
    private void FocusItem(int i)
    {
        if (options == null || i < 0 || i >= options.Length) return;

        ClearSelectionEffect();
        ApplySelectionEffect(i);

        if (options[i] != null && options[i].button != null && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(options[i].button.gameObject);

        if (options[i] == null) return;

        ShowSubtitle(options[i].selectedSpeech);
        Play(options[i].audioClip);
    }

    // ------------------------------------------------------------------
    // Selection
    // ------------------------------------------------------------------

    private void Select()
    {
        if (options == null || index < 0 || index >= options.Length) return;
        if (options[index] == null) return;
        if (running != null) StopCoroutine(running);
        running = StartCoroutine(SelectRoutine(options[index]));
    }

    private IEnumerator SelectRoutine(MenuOption item)
    {
        state = State.Busy; // ignore input while confirming / transitioning

        yield return PlayAndWait(item.selectedClip);

        item.onSelect?.Invoke();

        if (!string.IsNullOrEmpty(item.sceneName))
        {
            if (Application.CanStreamedLevelBeLoaded(item.sceneName))
            {
                SceneManager.LoadScene(item.sceneName);
                yield break; // this object is destroyed with the old scene
            }

            Debug.LogError($"MainMenuControl: scene '{item.sceneName}' is not in Build Settings " +
                           "or the name is misspelled.");
        }

        // No scene loaded: hand control back to the player.
        yield return null;
        state = State.Menu;
    }

    // ------------------------------------------------------------------
    // Buttons (mouse / touch)
    // ------------------------------------------------------------------

    private void DisableAllButtons()
    {
        if (options == null) return;

        foreach (MenuOption option in options)
        {
            if (option != null && option.button != null)
                option.button.interactable = false;
        }
    }

    private void EnableAllButtons()
    {
        if (options == null) return;

        for (int i = 0; i < options.Length; i++)
        {
            int captured = i;

            if (options[i] == null || options[i].button == null) continue;

            options[i].button.interactable = true;
            options[i].button.onClick.RemoveAllListeners();
            options[i].button.onClick.AddListener(() =>
            {
                if (state != State.Menu) return;

                index = captured;
                ClearSelectionEffect();
                ApplySelectionEffect(index);
                Select();
            });
        }
    }

    // ------------------------------------------------------------------
    // Visuals
    // ------------------------------------------------------------------

    private void ClearSelectionEffect()
    {
        if (options == null) return;

        foreach (MenuOption option in options)
        {
            if (option == null || option.button == null) continue;

            Image image = option.button.GetComponent<Image>();
            if (image != null) image.color = normalColor;

            option.button.transform.localScale = normalScale;
        }
    }

    private void ApplySelectionEffect(int i)
    {
        if (options[i] == null || options[i].button == null) return;

        Image image = options[i].button.GetComponent<Image>();
        if (image != null) image.color = selectedColor;

        options[i].button.transform.localScale = selectedScale;
    }

    private void ShowSpeechBubble(bool show)
    {
        if (speechBubbleObject != null)
            speechBubbleObject.SetActive(show);
    }

    private void ShowSubtitle(string message)
    {
        ShowSpeechBubble(true);

        if (speechBubbleText != null && !string.IsNullOrWhiteSpace(message))
            speechBubbleText.text = message;
    }

    // ------------------------------------------------------------------
    // Audio helpers
    // ------------------------------------------------------------------

    private void Play(AudioClip clip)
    {
        if (clip == null) return;
        audioSource.Stop();
        audioSource.clip = clip;
        audioSource.Play();
    }

    private IEnumerator PlayAndWait(AudioClip clip)
    {
        if (clip == null) yield break;
        Play(clip);
        yield return new WaitForSecondsRealtime(clip.length);
    }
}