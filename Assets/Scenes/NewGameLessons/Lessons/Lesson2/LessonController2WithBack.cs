using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

public class LessonController2WithBack : MonoBehaviour
{
    [Serializable]
    public class LessonPage
    {
        [Header("Content (authoring notes only)")]
        public string title;

        [TextArea(5, 10)]
        public string lessonText;

        [Header("Audio")]
        public AudioClip lessonAudio;
    }

    public static event Action OnLogoutRequested;

    [Header("Quiz Link")]
    public QuizController quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    [FormerlySerializedAs("lessonChoiceAudio")]
    public AudioClip repeatLessonAudio;

    [Header("Back & Long-Press Scene")]
    [Tooltip("Scene loaded when user confirms stopping the lesson on long press.")]
    public string mainMenuSceneName = "GameMenu";
    public KeyCode backKey = KeyCode.Backspace;

    [Header("Long-Press Stop Lesson Prompt")]
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;

    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Tooltip("Seconds Backspace must be held to trigger the stop-lesson prompt.")]
    public float longPressDuration = 1.5f;

    [Tooltip("Scene loaded when Backspace is long-pressed (used only if called directly).")]
    public string longPressSceneName = "MainMenuNew";

    [Tooltip("Optional hook called when user confirms stopping the lesson.")]
    public UnityEvent onLongPress;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [FormerlySerializedAs("noAudioTextDelay")]
    public float noAudioFallbackDelay = 2f;

    [Header("Debug")]
    public bool logDebug = true;

    private bool waitingForLessonChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool sessionEnded = false;
    private Coroutine flowRoutine;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;
    private float confirmCooldownTimer = 0f;

    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleYesOrNextEvent;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;
        BrailleMapping.OnBack += HandleBack;
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleYesOrNextEvent;
        BrailleMapping.OnSubmit -= HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo -= HandleNoEvent;
        BrailleMapping.OnBack -= HandleBack;
    }

    private void Start()
    {
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("LessonController2WithBack started.");

        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        if (sessionEnded)
            return;

        if (confirmCooldownTimer > 0f)
        {
            confirmCooldownTimer -= Time.unscaledDeltaTime;
        }

        if (waitingForStopConfirmation)
        {
            HandleStopConfirmationInput();
            return;
        }

        HandleBackKeyHold();
    }

    private void HandleStopConfirmationInput()
    {
        if (confirmCooldownTimer > 0f)
            return;

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            ConfirmStopLessonAndGoToMenu();
        }
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            CancelStopLessonStay();
        }
    }

    private void HandleConfirmYesEvent()
    {
        if (sessionEnded || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        ConfirmStopLessonAndGoToMenu();
    }

    private void HandleYesOrNextEvent()
    {
        if (sessionEnded)
            return;

        if (waitingForStopConfirmation)
        {
            if (confirmCooldownTimer <= 0f)
            {
                ConfirmStopLessonAndGoToMenu();
            }
            return;
        }

        HandleNext();
    }

    private void HandleNoEvent()
    {
        if (sessionEnded || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        CancelStopLessonStay();
    }

    private void HandleBackKeyHold()
    {
        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            PauseAllAudioSourcesInScene(recordPlayingSources: true);
        }

        // Every time Backspace is held, keep any playing voice/audio paused so nothing overlaps the prompt.
        if (Input.GetKey(backKey))
        {
            PauseAllAudioSourcesInScene(recordPlayingSources: true);

            if (backHeld)
            {
                backHoldTimer += Time.unscaledDeltaTime;

                if (!longPressTriggered && backHoldTimer >= longPressDuration)
                {
                    longPressTriggered = true;
                    RequestStopLessonConfirmation();
                }
            }
        }

        if (Input.GetKeyUp(backKey))
        {
            bool wasLongPress = longPressTriggered;

            backHeld = false;
            backHoldTimer = 0f;
            longPressTriggered = false;

            if (!wasLongPress)
            {
                if (!waitingForStopConfirmation)
                {
                    UnpausePausedAudioSources();
                }

                if (logDebug)
                    Debug.Log("[LessonController2WithBack] Short Back tap ignored for menu navigation; continuing audio.");
            }
        }
    }

    private void PauseAllAudioSourcesInScene(bool recordPlayingSources)
    {
        if (voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceAudioSource)
                continue;

            if (source.isPlaying)
            {
                if (recordPlayingSources && !pausedSources.Contains(source))
                {
                    pausedSources.Add(source);
                }

                source.Pause();
            }
        }
    }

    private void StopAllAudioSourcesInScene()
    {
        if (voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source != voiceAudioSource)
            {
                source.Stop();
            }
        }

        pausedSources.Clear();
    }

    private void UnpausePausedAudioSources()
    {
        for (int i = 0; i < pausedSources.Count; i++)
        {
            AudioSource source = pausedSources[i];
            if (source != null && source.clip != null)
            {
                source.UnPause();
            }
        }

        pausedSources.Clear();
    }

    private void PlayRecordedVoiceOrSystemFallback(AudioClip recordedClip, string systemFallbackText)
    {
        if (recordedClip != null)
        {
            if (voiceAudioSource != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.clip = recordedClip;
                voiceAudioSource.Play();
            }
            return;
        }

        if (TTSManager.Instance != null && !string.IsNullOrEmpty(systemFallbackText))
        {
            TTSManager.Instance.Speak(systemFallbackText);
        }
    }

    public void RequestStopLessonConfirmation()
    {
        if (sessionEnded || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        waitingForLessonChoice = false;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log("[LessonController2WithBack] Long press detected: pausing background audio and asking whether to stop lesson.");

        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        PauseAllAudioSourcesInScene(recordPlayingSources: true);

        SetStopConfirmPanelActive(true);

        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (sessionEnded)
            return;

        sessionEnded = true;
        waitingForStopConfirmation = false;
        waitingForLessonChoice = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log($"[LessonController2WithBack] Confirmed stop lesson: loading '{mainMenuSceneName}'.");

        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        StopAllAudioSourcesInScene();

        if (quizController != null)
            quizController.enabled = false;

        OnLogoutRequested?.Invoke();
        onLongPress?.Invoke();

        enabled = false;

        if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            Debug.LogWarning("[LessonController2WithBack] mainMenuSceneName is empty.", this);
            UnpausePausedAudioSources();
            sessionEnded = false;
            enabled = true;
        }
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || sessionEnded)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController2WithBack] Cancelled stop: continuing paused background voice without restarting.");

        if (voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        UnpausePausedAudioSources();

        PlayRecordedVoiceOrSystemFallback(stayLessonAudio, stayOnLessonMessage);

        waitingForLessonChoice = true;
    }

    private void SetStopConfirmPanelActive(bool active)
    {
        if (stopLessonConfirmPanel != null)
        {
            stopLessonConfirmPanel.SetActive(active);
        }
    }

    public void StopLessonAndGoToLongPressScene()
    {
        if (sessionEnded)
            return;

        sessionEnded = true;
        waitingForLessonChoice = false;
        waitingForStopConfirmation = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log($"[LessonController2WithBack] Direct long-press scene load: '{longPressSceneName}'.");

        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        StopAllAudioSourcesInScene();

        if (quizController != null)
            quizController.enabled = false;

        enabled = false;

        OnLogoutRequested?.Invoke();
        onLongPress?.Invoke();

        if (!string.IsNullOrWhiteSpace(longPressSceneName))
            SceneManager.LoadScene(longPressSceneName);
    }

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        flowRoutine = StartCoroutine(routine);
    }

    private IEnumerator BeginSceneFlow()
    {
        waitingForLessonChoice = false;
        yield return PlayLessonPages();
        yield return PlayWelcomeAndLetsLearn();
        StartQuiz();
    }

    private IEnumerator PlayLessonPages()
    {
        foreach (LessonPage page in lessonPages)
        {
            if (sessionEnded || waitingForStopConfirmation)
                yield break;

            if (logDebug)
                Debug.Log($"Lesson page: {page.title}");

            yield return PlayVoiceClip(page.lessonAudio, noAudioFallbackDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        waitingForLessonChoice = true;
        yield return PlayVoiceClip(repeatLessonAudio, noAudioFallbackDelay);

        while (waitingForLessonChoice && !sessionEnded && !waitingForStopConfirmation)
            yield return null;
    }

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceClip(welcomeAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
        yield return PlayVoiceClip(letsLearnAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
    }

    private IEnumerator StartQuizAfterLesson()
    {
        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        yield return PlayWelcomeAndLetsLearn();
        StartQuiz();
    }

    private void StartQuiz()
    {
        if (sessionEnded || waitingForStopConfirmation)
            return;

        if (quizController == null)
        {
            Debug.LogWarning("[LessonController2WithBack] No QuizController assigned - cannot start the quiz.");
            return;
        }

        enabled = false;
        quizController.StartQuiz(0);
    }

    private void HandleRepeat()
    {
        if (sessionEnded || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        RunFlow(PlayLessonPages());
    }

    private void HandleNext()
    {
        if (sessionEnded || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        RunFlow(StartQuizAfterLesson());
    }

    private void HandleBack()
    {
        if (sessionEnded || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        if (flowRoutine != null) StopCoroutine(flowRoutine);
        StopAllAudioSourcesInScene();
        SceneManager.LoadScene(mainMenuSceneName);
    }

    private IEnumerator PlayVoiceClip(AudioClip clip, float fallbackWait)
    {
        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.Play();
            yield return new WaitForSeconds(clip.length);
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}