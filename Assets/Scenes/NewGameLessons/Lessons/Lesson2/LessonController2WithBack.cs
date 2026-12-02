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

    private enum FlowStage
    {
        LessonPages,
        LessonChoiceWait,
        WelcomeAndLetsLearn,
        Finished
    }

    private bool waitingForLessonChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool sessionEnded = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool hasInterruptedVoice = false;

    private FlowStage currentFlowStage = FlowStage.LessonPages;
    private int currentLessonPageIndex = 0;

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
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

        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;

        RunFlow(BeginSceneFlow(0, false));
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

    private void StopRepeatLessonAudioEverywhere()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip == repeatLessonAudio)
        {
            if (interruptedVoiceClip == repeatLessonAudio)
            {
                ClearInterruptedVoice();
            }

            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source.clip == repeatLessonAudio)
            {
                source.Stop();
                pausedSources.Remove(source);
            }
        }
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
        if (waitingForStopConfirmation || sessionEnded)
            return;

        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            CaptureAndPauseVoice();
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopRepeatLessonAudioEverywhere();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopRepeatLessonAudioEverywhere();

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

            if (!wasLongPress && !waitingForStopConfirmation)
            {
                UnpausePausedAudioSources();
                ResumeInterruptedVoiceIfAny();

                if (logDebug)
                    Debug.Log("[LessonController2WithBack] Short Back tap ignored for menu navigation; continuing audio.");
            }
        }
    }

    private void CaptureAndPauseVoice()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip != null)
        {
            if (!hasInterruptedVoice)
            {
                float maxTime = Mathf.Max(0f, voiceAudioSource.clip.length - 0.05f);
                interruptedVoiceClip = voiceAudioSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, maxTime);
                hasInterruptedVoice = true;
            }
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedVoice()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        hasInterruptedVoice = false;
    }

    private bool TryResumeInterruptedVoice(out float remainingDuration)
    {
        remainingDuration = 0f;

        if (!hasInterruptedVoice || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedVoice();
            return false;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float startTime = interruptedVoiceTime;

        if (clipToResume.length - startTime < 0.2f)
        {
            startTime = 0f;
        }
        else
        {
            startTime = Mathf.Clamp(startTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        }

        remainingDuration = Mathf.Max(0.1f, clipToResume.length - startTime);
        ClearInterruptedVoice();

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clipToResume;
        voiceAudioSource.time = startTime;
        voiceAudioSource.Play();
        return true;
    }

    private void ResumeInterruptedVoiceIfAny()
    {
        TryResumeInterruptedVoice(out _);
    }

    private void PauseOtherAudioSourcesInScene(bool recordPlayingSources)
    {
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
        ClearInterruptedVoice();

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

    private TTSManager EnsureTTSManager()
    {
        if (TTSManager.Instance != null)
            return TTSManager.Instance;

        TTSManager existing = FindFirstObjectByType<TTSManager>();
        if (existing != null)
            return existing;

        GameObject ttsObj = new GameObject("TTSManager_RuntimeFallback");
        ttsObj.transform.SetParent(null);
        DontDestroyOnLoad(ttsObj);
        TTSManager created = ttsObj.AddComponent<TTSManager>();
        created.dontDestroyOnLoad = true;
        return created;
    }

    private void SpeakTextSafely(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        TTSManager tts = EnsureTTSManager();
        if (tts != null)
        {
            tts.Speak(message);
        }
    }

    private void PlayRecordedVoiceOrSystemFallback(AudioClip recordedClip, string systemFallbackText)
    {
        if (recordedClip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = recordedClip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            return;
        }

        SpeakTextSafely(systemFallbackText);
    }

    private void StopFlow()
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }
    }

    private void StopResumeStayRoutine()
    {
        if (resumeStayRoutine != null)
        {
            StopCoroutine(resumeStayRoutine);
            resumeStayRoutine = null;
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

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseVoice();
        PauseOtherAudioSourcesInScene(recordPlayingSources: true);
        StopRepeatLessonAudioEverywhere();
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

        StopResumeStayRoutine();
        StopFlow();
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
            Debug.Log("[LessonController2WithBack] Cancelled stop: continuing paused voice without restarting.");

        StopResumeStayRoutine();
        resumeStayRoutine = StartCoroutine(ContinueAfterStayRoutine());
    }

    private IEnumerator ContinueAfterStayRoutine()
    {
        if (stayLessonAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = stayLessonAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float stayElapsed = 0f;
            while (stayElapsed < stayLessonAudio.length && !waitingForStopConfirmation && !sessionEnded)
            {
                stayElapsed += Time.deltaTime;
                yield return null;
            }
        }
        else if (!string.IsNullOrEmpty(stayOnLessonMessage))
        {
            SpeakTextSafely(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || sessionEnded)
            yield break;

        UnpausePausedAudioSources();

        float remainingDuration;
        bool resumedClip = TryResumeInterruptedVoice(out remainingDuration);
        if (resumedClip && voiceAudioSource != null)
        {
            float resumeElapsed = 0f;
            float maxWait = Mathf.Max(0.1f, remainingDuration + 0.15f);
            while ((voiceAudioSource.isPlaying || resumeElapsed < 0.08f) &&
                   resumeElapsed < maxWait &&
                   !waitingForStopConfirmation &&
                   !sessionEnded)
            {
                resumeElapsed += Time.deltaTime;
                yield return null;
            }

            if (waitingForStopConfirmation || sessionEnded)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (currentFlowStage == FlowStage.LessonPages)
        {
            int nextPageIndex = resumedClip ? currentLessonPageIndex + 1 : currentLessonPageIndex;
            RunFlow(BeginSceneFlow(nextPageIndex, false));
        }
        else if (currentFlowStage == FlowStage.LessonChoiceWait)
        {
            waitingForLessonChoice = true;
            RunFlow(PlayVoiceClip(repeatLessonAudio, noAudioFallbackDelay));
        }
        else if (currentFlowStage == FlowStage.WelcomeAndLetsLearn)
        {
            RunFlow(PlayWelcomeAndLetsLearn());
        }
        else
        {
            StartQuiz();
        }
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

        StopResumeStayRoutine();
        StopFlow();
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
        if (sessionEnded)
            return;

        StopFlow();
        flowRoutine = StartCoroutine(routine);
    }

    private IEnumerator BeginSceneFlow(int startPageIndex, bool skipCurrentPageAudioOnce)
    {
        waitingForLessonChoice = false;

        if (currentFlowStage == FlowStage.LessonPages)
        {
            yield return PlayLessonPages(startPageIndex, skipCurrentPageAudioOnce);

            if (sessionEnded || waitingForStopConfirmation)
                yield break;
        }

        if (currentFlowStage == FlowStage.WelcomeAndLetsLearn)
        {
            yield return PlayWelcomeAndLetsLearn();

            if (sessionEnded || waitingForStopConfirmation)
                yield break;
        }

        if (currentFlowStage != FlowStage.Finished)
        {
            currentFlowStage = FlowStage.Finished;
            StartQuiz();
        }
    }

    private IEnumerator PlayLessonPages(int startIndex = 0, bool skipCurrentPageAudioOnce = false)
    {
        currentFlowStage = FlowStage.LessonPages;

        for (int i = Mathf.Clamp(startIndex, 0, lessonPages.Count); i < lessonPages.Count; i++)
        {
            if (sessionEnded || waitingForStopConfirmation)
                yield break;

            currentLessonPageIndex = i;
            LessonPage page = lessonPages[i];

            if (logDebug)
                Debug.Log($"Lesson page: {page.title}");

            bool skipAudioThisIteration = (i == startIndex && skipCurrentPageAudioOnce);
            if (!skipAudioThisIteration)
            {
                yield return PlayVoiceClip(page.lessonAudio, noAudioFallbackDelay);
            }

            if (sessionEnded || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.LessonChoiceWait;
        waitingForLessonChoice = true;
        yield return PlayVoiceClip(repeatLessonAudio, noAudioFallbackDelay);

        while (waitingForLessonChoice && !sessionEnded && !waitingForStopConfirmation)
            yield return null;

        if (!sessionEnded && !waitingForStopConfirmation && currentFlowStage == FlowStage.LessonChoiceWait)
        {
            currentFlowStage = FlowStage.WelcomeAndLetsLearn;
        }
    }

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        currentFlowStage = FlowStage.WelcomeAndLetsLearn;

        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceClip(welcomeAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceClip(letsLearnAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
    }

    private IEnumerator StartQuizAfterLesson()
    {
        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        yield return PlayWelcomeAndLetsLearn();

        if (sessionEnded || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.Finished;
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
        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;
        RunFlow(BeginSceneFlow(0, false));
    }

    private void HandleNext()
    {
        if (sessionEnded || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        currentFlowStage = FlowStage.WelcomeAndLetsLearn;
        RunFlow(StartQuizAfterLesson());
    }

    private void HandleBack()
    {
        if (sessionEnded || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        StopResumeStayRoutine();
        StopFlow();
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
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float elapsed = 0f;
            float maxDuration = Mathf.Max(0.05f, clip.length + 0.1f);
            while ((voiceAudioSource.isPlaying || elapsed < 0.08f) &&
                   elapsed < maxDuration &&
                   !waitingForStopConfirmation &&
                   !sessionEnded)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}