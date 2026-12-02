using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class LessonController5WithBack : MonoBehaviour
{
    [Serializable]
    public class LessonPage
    {
        [Header("Content (design-time reference only — not displayed)")]
        public string title;

        [TextArea(5, 10)]
        public string lessonText;

        [Header("Audio (what the learner actually hears)")]
        public AudioClip lessonAudio;
    }

    private enum FlowStage
    {
        LessonPages,
        LessonEndChoice,
        Finished
    }

    [Header("Linked Quiz Script")]
    [Tooltip("Assign the QuizManager that should take over once the lesson ends.")]
    public QuizManager quizManager;

    [Header("Audio Source")]
    [Tooltip("Can be the same AudioSource assigned to QuizManager.")]
    public AudioSource voiceAudioSource;

    [Header("Phase Audio")]
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip endOfLessonAudio;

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

    [Header("Phase Text (design-time reference only — not displayed)")]
    [TextArea(2, 5)]
    public string endOfLessonPromptMessage = "You have completed the lesson. Press Space to begin the Quiz, or press R to rewatch the lesson.";

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Flow Delays")]
    public float delayAfterVoice = 0.35f;
    public float noAudioFallbackDelay = 2f;

    [Header("Debug")]
    public bool logDebug = true;

    private FlowStage currentFlowStage = FlowStage.LessonPages;
    private int currentLessonPageIndex = 0;

    private bool waitingForLessonEndChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioSource interruptedAudioSource = null;
    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool hasInterruptedVoice = false;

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

    private void Start()
    {
        TrySubscribeBackDetector();
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("LessonController5WithBack initialized.");

        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;
        RunFlow(PlayLessonPages(0, false));
    }

    private void Update()
    {
        TrySubscribeBackDetector();

        if (returningToMenu)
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

    private void StopEndOfLessonAudioEverywhere()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip == endOfLessonAudio)
        {
            if (interruptedVoiceClip == endOfLessonAudio)
            {
                ClearInterruptedAudio();
            }

            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source.clip == endOfLessonAudio)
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
            CaptureAndPauseAudio();
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopEndOfLessonAudioEverywhere();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopEndOfLessonAudioEverywhere();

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
                ResumeInterruptedAudioIfAny();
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

    private void HandleLongPressBack()
    {
        RequestStopLessonConfirmation();
    }

    private void CaptureAndPauseAudio()
    {
        if (hasInterruptedVoice)
            return;

        if (voiceAudioSource != null && voiceAudioSource.clip != null)
        {
            float maxTime = Mathf.Max(0f, voiceAudioSource.clip.length - 0.05f);
            interruptedAudioSource = voiceAudioSource;
            interruptedVoiceClip = voiceAudioSource.clip;
            interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, maxTime);
            hasInterruptedVoice = true;
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedAudio()
    {
        interruptedAudioSource = null;
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        hasInterruptedVoice = false;
    }

    private bool TryResumeInterruptedAudio(out float remainingDuration, out AudioClip resumedClipRef, out AudioSource resumedSourceRef)
    {
        remainingDuration = 0f;
        resumedClipRef = null;
        resumedSourceRef = null;

        if (!hasInterruptedVoice || interruptedVoiceClip == null || interruptedAudioSource == null)
        {
            ClearInterruptedAudio();
            return false;
        }

        AudioSource targetSource = interruptedAudioSource;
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
        resumedClipRef = clipToResume;
        resumedSourceRef = targetSource;
        ClearInterruptedAudio();

        targetSource.Stop();
        targetSource.clip = clipToResume;
        targetSource.time = startTime;
        targetSource.Play();
        return true;
    }

    private void ResumeInterruptedAudioIfAny()
    {
        TryResumeInterruptedAudio(out _, out _, out _);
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
        ClearInterruptedAudio();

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

    private void SetStopConfirmPanelActive(bool active)
    {
        if (stopLessonConfirmPanel != null)
        {
            stopLessonConfirmPanel.SetActive(active);
        }
    }

    private void RunFlow(IEnumerator routine)
    {
        if (returningToMenu)
            return;

        StopFlow();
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

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        waitingForLessonEndChoice = false;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log($"[LessonController5WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseAudio();
        PauseOtherAudioSourcesInScene(recordPlayingSources: true);
        StopEndOfLessonAudioEverywhere();
        SetStopConfirmPanelActive(true);
        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (returningToMenu)
            return;

        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForLessonEndChoice = false;
        currentFlowStage = FlowStage.Finished;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController5WithBack] Confirmed stop lesson - returning to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizManager != null)
        {
            quizManager.ConfirmStopFromLesson();
        }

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
            Debug.Log("[LessonController5WithBack] Cancelled stop - staying on lesson and continuing audio.");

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
            while (stayElapsed < stayLessonAudio.length && !waitingForStopConfirmation && !returningToMenu)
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

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();

        float remainingDuration;
        AudioClip resumedClipRef;
        AudioSource resumedSourceRef;
        bool resumedClip = TryResumeInterruptedAudio(out remainingDuration, out resumedClipRef, out resumedSourceRef);

        if (resumedClip && resumedSourceRef != null)
        {
            float resumeElapsed = 0f;
            float maxWait = Mathf.Max(0.1f, remainingDuration + 0.15f);
            while ((resumedSourceRef.isPlaying || resumeElapsed < 0.08f) &&
                   resumeElapsed < maxWait &&
                   !waitingForStopConfirmation &&
                   !returningToMenu)
            {
                resumeElapsed += Time.deltaTime;
                yield return null;
            }

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (currentFlowStage == FlowStage.LessonPages)
        {
            int nextPageIndex = resumedClip ? currentLessonPageIndex + 1 : currentLessonPageIndex;
            RunFlow(PlayLessonPages(nextPageIndex, false));
        }
        else if (currentFlowStage == FlowStage.LessonEndChoice)
        {
            waitingForLessonEndChoice = true;
            if (!resumedClip || resumedClipRef != endOfLessonAudio)
            {
                RunFlow(PlayClipAndWait(endOfLessonAudio, noAudioFallbackDelay));
            }
        }
        else
        {
            if (quizManager != null)
                quizManager.BeginQuizPhase();
        }
    }

    private IEnumerator PlayLessonPages(int startIndex = 0, bool skipCurrentPageAudioOnce = false)
    {
        currentFlowStage = FlowStage.LessonPages;
        waitingForLessonEndChoice = false;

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
                yield return PlayClipAndWait(page.lessonAudio, noAudioFallbackDelay);
            }

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.LessonEndChoice;
        waitingForLessonEndChoice = true;
        yield return PlayClipAndWait(endOfLessonAudio, noAudioFallbackDelay);
    }

    private IEnumerator ReturnToGameMenuRoutine()
    {
        if (backToMenuAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = backToMenuAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            yield return new WaitForSeconds(backToMenuAudio.length);
        }

        if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            Debug.LogWarning("[LessonController5WithBack] mainMenuSceneName is empty - cannot load game menu.");
        }
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation || !waitingForLessonEndChoice)
            return;

        waitingForLessonEndChoice = false;
        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;
        RunFlow(PlayLessonPages(0, false));
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation || !waitingForLessonEndChoice)
            return;

        waitingForLessonEndChoice = false;
        currentFlowStage = FlowStage.Finished;

        if (quizManager != null)
            quizManager.BeginQuizPhase();
        else
            Debug.LogWarning("[LessonController5WithBack] No QuizManager assigned — cannot start the quiz phase.");
    }

    private IEnumerator PlayClipAndWait(AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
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
                   !returningToMenu)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
        else if (fallbackWait > 0f)
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}