using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

public class LessonController1WithBack : MonoBehaviour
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

    [Header("Quiz Link")]
    [Tooltip("Assign the QuizController1 that should take over once the lesson pages are finished.")]
    public QuizController1 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    [FormerlySerializedAs("lessonChoiceAudio")]
    public AudioClip repeatLessonAudio;

    [Header("Back & Long-Press Scene")]
    [Tooltip("Scene loaded when user confirms stopping the lesson on long press. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional audio cue played right before returning to the game menu after confirmation.")]
    public AudioClip backToMenuAudio;
    public KeyCode backKey = KeyCode.Backspace;

    [Tooltip("Seconds Backspace must be held to trigger the stop-lesson prompt.")]
    public float longPressDuration = 1.5f;

    [Header("Long-Press Stop Lesson Prompt")]
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;

    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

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
        WelcomeAndLetsLearn,
        LessonChoiceWait,
        Finished
    }

    private bool waitingForLessonChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool hasSavedInterruptedVoice = false;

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

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleYesOrNextEvent;
        BrailleMapping.OnSubmit -= HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo -= HandleNoEvent;

        UnsubscribeBackDetector();
    }

    private void TrySubscribeBackDetector()
    {
        if (subscribedToBackDetector)
            return;

        if (LongPressBackDetector.Instance != null)
        {
            LongPressBackDetector.Instance.OnLongPressBack += HandleLongPressBack;
            subscribedToBackDetector = true;
        }
    }

    private void UnsubscribeBackDetector()
    {
        if (!subscribedToBackDetector)
            return;

        if (LongPressBackDetector.Instance != null)
        {
            LongPressBackDetector.Instance.OnLongPressBack -= HandleLongPressBack;
        }

        subscribedToBackDetector = false;
    }

    private void KeepQuizControllerDormant()
    {
        if (quizController != null && currentFlowStage != FlowStage.Finished)
        {
            if (quizController.enabled)
                quizController.enabled = false;

            AudioSource[] quizSources = quizController.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < quizSources.Length; i++)
            {
                if (quizSources[i] != null && quizSources[i] != voiceAudioSource)
                {
                    quizSources[i].Stop();
                }
            }
        }
    }

    private void Start()
    {
        TrySubscribeBackDetector();
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("LessonController1WithBack started.");

        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;

        KeepQuizControllerDormant();
        RunFlow(BeginSceneFlow(0, false));
    }

    private void Update()
    {
        TrySubscribeBackDetector();
        KeepQuizControllerDormant();

        if (returningToMenu)
            return;

        if (confirmCooldownTimer > 0f)
        {
            confirmCooldownTimer -= Time.unscaledDeltaTime;
        }

        if (waitingForStopConfirmation)
        {
            HandleStopConfirmationInput();

            if (Input.GetKeyDown(backKey))
            {
                ResumePausedAudioFromBackspace();
                return;
            }

            return;
        }

        HandleBackKeyHold();
    }

    private void StopRepeatLessonAudioEverywhere()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip == repeatLessonAudio)
        {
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

    private void HandleBackKeyHold()
    {
        if (waitingForStopConfirmation || returningToMenu)
            return;

        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            CaptureAndPauseVoice();
            PauseOtherAudioSourcesInScene();
            StopRepeatLessonAudioEverywhere();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene();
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
        if (returningToMenu || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        ConfirmStopLessonAndGoToMenu();
    }

    private void HandleYesOrNextEvent()
    {
        if (returningToMenu)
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
        if (returningToMenu || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        CancelStopLessonStay();
    }

    private void RunFlow(IEnumerator routine)
    {
        if (returningToMenu)
            return;

        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        flowRoutine = StartCoroutine(routine);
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

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private bool IsSystemPromptClip(AudioClip clip)
    {
        return clip == null || clip == stopLessonPromptAudio || clip == stayLessonAudio || clip == backToMenuAudio;
    }

    private void CaptureAndPauseVoice()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip != null)
        {
            if (!hasSavedInterruptedVoice && !IsSystemPromptClip(voiceAudioSource.clip))
            {
                float maxTime = Mathf.Max(0f, voiceAudioSource.clip.length - 0.05f);
                interruptedVoiceClip = voiceAudioSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, maxTime);
                hasSavedInterruptedVoice = true;
            }
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedVoice()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        hasSavedInterruptedVoice = false;
    }

    private bool TryResumeInterruptedVoice(out float remainingDuration)
    {
        remainingDuration = 0f;

        if (!hasSavedInterruptedVoice || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedVoice();
            return false;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float clipLength = Mathf.Max(0.1f, clipToResume.length);
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipLength - 0.05f));
        remainingDuration = Mathf.Max(0.1f, clipLength - timeToResume);
        ClearInterruptedVoice();

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clipToResume;
        voiceAudioSource.time = timeToResume;
        voiceAudioSource.Play();
        return true;
    }

    private void ResumeInterruptedVoiceIfAny()
    {
        TryResumeInterruptedVoice(out _);
    }

    private bool IsQuizAudioSource(AudioSource source)
    {
        if (source == null || quizController == null)
            return false;

        return source.transform == quizController.transform ||
               source.transform.IsChildOf(quizController.transform);
    }

    private void PauseOtherAudioSourcesInScene()
    {
        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceAudioSource)
                continue;

            if (IsQuizAudioSource(source) && currentFlowStage != FlowStage.Finished)
            {
                source.Stop();
                continue;
            }

            if (source.isPlaying)
            {
                if (!pausedSources.Contains(source))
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
        StopVoice();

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
                if (IsQuizAudioSource(source) && currentFlowStage != FlowStage.Finished)
                {
                    source.Stop();
                    continue;
                }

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

    private void SetStopConfirmPanelActive(bool active)
    {
        if (stopLessonConfirmPanel != null)
        {
            stopLessonConfirmPanel.SetActive(active);
        }
    }

    private IEnumerator BeginSceneFlow(int startPageIndex, bool skipCurrentPageAudioOnce)
    {
        waitingForLessonChoice = false;
        KeepQuizControllerDormant();

        if (currentFlowStage == FlowStage.LessonPages)
        {
            yield return PlayLessonPages(startPageIndex, skipCurrentPageAudioOnce);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        if (currentFlowStage == FlowStage.WelcomeAndLetsLearn)
        {
            yield return PlayWelcomeAndLetsLearn();

            if (returningToMenu || waitingForStopConfirmation)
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
            if (returningToMenu || waitingForStopConfirmation)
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

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.LessonChoiceWait;
        waitingForLessonChoice = true;

        yield return PlayVoiceClip(repeatLessonAudio, noAudioFallbackDelay);

        while (waitingForLessonChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;

        if (!returningToMenu && !waitingForStopConfirmation)
        {
            currentFlowStage = FlowStage.WelcomeAndLetsLearn;
        }
    }

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        currentFlowStage = FlowStage.WelcomeAndLetsLearn;

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceClip(welcomeAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceClip(letsLearnAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
    }

    private IEnumerator StartQuizAfterLesson()
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayWelcomeAndLetsLearn();

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.Finished;
        StartQuiz();
    }

    private void StartQuiz()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (quizController == null)
        {
            Debug.LogWarning("[LessonController1WithBack] No QuizController1 assigned - cannot start the quiz.");
            return;
        }

        enabled = false;
        quizController.enabled = true;
        quizController.StartQuiz(0);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;
        RunFlow(BeginSceneFlow(0, false));
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        currentFlowStage = FlowStage.WelcomeAndLetsLearn;
        RunFlow(StartQuizAfterLesson());
    }

    private void HandleLongPressBack()
    {
        RequestStopLessonConfirmation();
    }

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu)
            return;

        if (waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);
        backHeld = false;
        backHoldTimer = 0f;
        longPressTriggered = false;

        if (logDebug)
            Debug.Log($"[LessonController1WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseVoice();
        PauseOtherAudioSourcesInScene();
        StopRepeatLessonAudioEverywhere();
        SetStopConfirmPanelActive(true);
        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ResumePausedAudioFromBackspace()
    {
        if (returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        backHeld = false;
        backHoldTimer = 0f;
        longPressTriggered = false;

        SetStopConfirmPanelActive(false);
        KeepQuizControllerDormant();

        if (logDebug)
            Debug.Log("[LessonController1WithBack] Backspace pressed again - continuing paused audio.");

        StopResumeStayRoutine();

        if (voiceAudioSource != null && voiceAudioSource.clip == stopLessonPromptAudio)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        UnpausePausedAudioSources();

        float remainingDuration;
        bool resumedClip = TryResumeInterruptedVoice(out remainingDuration);
        resumeStayRoutine = StartCoroutine(ContinueAfterResume(resumedClip, remainingDuration));
    }

    private IEnumerator WaitUntilAudioTrulyFinishes(AudioClip expectedClip, float fallbackRemaining)
    {
        float elapsed = 0f;
        float remainingAtStart = expectedClip != null && voiceAudioSource != null
            ? Mathf.Max(0.1f, expectedClip.length - voiceAudioSource.time)
            : Mathf.Max(0.2f, fallbackRemaining);
        float targetDuration = Mathf.Max(fallbackRemaining, remainingAtStart);
        float safetyLimit = targetDuration + 2.0f;

        while (elapsed < safetyLimit && !waitingForStopConfirmation && !returningToMenu)
        {
            KeepQuizControllerDormant();

            if (voiceAudioSource != null && expectedClip != null)
            {
                if (voiceAudioSource.clip != expectedClip)
                {
                    break;
                }

                bool reachedEnd = voiceAudioSource.time >= Mathf.Max(0f, expectedClip.length - 0.08f);
                if (!voiceAudioSource.isPlaying && (reachedEnd || elapsed >= targetDuration - 0.1f))
                {
                    break;
                }
            }
            else if (elapsed >= targetDuration)
            {
                break;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (returningToMenu)
            return;

        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForLessonChoice = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log($"[LessonController1WithBack] Confirmed stop lesson - going to '{mainMenuSceneName}'.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizController != null)
            quizController.enabled = false;

        StartCoroutine(ReturnToGameMenuRoutine());
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController1WithBack] Cancelled stop - staying on lesson and continuing audio from paused spot.");

        StopResumeStayRoutine();
        resumeStayRoutine = StartCoroutine(ContinueAfterStayRoutine());
    }

    private IEnumerator ContinueAfterStayRoutine()
    {
        KeepQuizControllerDormant();

        if (stayLessonAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = stayLessonAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            yield return WaitUntilAudioTrulyFinishes(stayLessonAudio, stayLessonAudio.length);
        }
        else if (!string.IsNullOrEmpty(stayOnLessonMessage))
        {
            SpeakTextSafely(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();

        float remainingDuration;
        bool resumedClip = TryResumeInterruptedVoice(out remainingDuration);
        yield return ContinueAfterResume(resumedClip, remainingDuration);
    }

    private IEnumerator ContinueAfterResume(bool resumedClip, float remainingDuration)
    {
        KeepQuizControllerDormant();

        if (resumedClip && voiceAudioSource != null)
        {
            AudioClip resumedClipRef = voiceAudioSource.clip;
            yield return WaitUntilAudioTrulyFinishes(resumedClipRef, remainingDuration);

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        bool skipCurrentPageAudioOnce = resumedClip && currentFlowStage == FlowStage.LessonPages;
        int resumePageIndex = currentFlowStage == FlowStage.LessonPages ? currentLessonPageIndex : 0;
        RunFlow(BeginSceneFlow(resumePageIndex, skipCurrentPageAudioOnce));
    }

    private IEnumerator ReturnToGameMenuRoutine()
    {
        StopVoice();

        if (backToMenuAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = backToMenuAudio;
            voiceAudioSource.Play();
            yield return new WaitForSeconds(backToMenuAudio.length);
        }

        if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            Debug.LogWarning("[LessonController1WithBack] mainMenuSceneName is empty - cannot load game menu.");
        }
    }

    private IEnumerator PlayVoiceClip(AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            yield return WaitUntilAudioTrulyFinishes(clip, clip.length);
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}