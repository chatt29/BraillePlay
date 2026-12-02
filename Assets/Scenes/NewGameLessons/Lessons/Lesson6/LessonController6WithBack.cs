using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class LessonController6WithBack : MonoBehaviour
{
    [Serializable]
    public class IntroLessonPage
    {
        [TextArea(2, 4)]
        [Tooltip("Kept for editor bookkeeping only; nothing renders this on screen.")]
        public string pageText;

        public AudioClip pageAudio;
    }

    [Serializable]
    public class StoryLine
    {
        [TextArea(2, 4)]
        [Tooltip("Kept for editor bookkeeping only; nothing renders this on screen.")]
        public string storyText;

        public AudioClip storyAudio;
    }

    [Serializable]
    public class BrailleLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [Header("Intro Messages")]
        [TextArea(2, 4)]
        public string promptMessage;

        [TextArea(2, 4)]
        [Tooltip("Currently unused by the flow; carried over from the original script for parity.")]
        public string repeatMessage;

        [Header("Intro Audio")]
        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Tooltip("Currently unused by the flow; carried over from the original script for parity.")]
        public AudioClip repeatAudio;

        [Header("1. Story Section (4 lines)")]
        public List<StoryLine> storyLines = new List<StoryLine>();

        [Header("2. Question Section (5 questions)")]
        public List<QuizManager6.QuizQuestion> questions = new List<QuizManager6.QuizQuestion>();

        [Header("Support After Mistakes")]
        [TextArea(2, 4)]
        public string supportMessage;

        public AudioClip supportAudio;
    }

    private enum FlowStage
    {
        IntroPages,
        WelcomeAndLetsLearn,
        Finished
    }

    [Header("Quiz Link")]
    [Tooltip("Assign the QuizManager6 that should take over once the intro is finished. If left empty, Awake() will try GetComponent<QuizManager6>() on this same GameObject.")]
    public QuizManager6 quizManager;

    [Header("Audio")]
    [Tooltip("Shared AudioSource. Must be the SAME AudioSource assigned on QuizManager6 so voice lines never overlap.")]
    public AudioSource voiceAudioSource;

    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;

    [Tooltip("End-of-quiz clips. QuizManager6 uses these if its own copies are left empty.")]
    public AudioClip genericCompletedAudio;
    public AudioClip repeatQuestionAudio;

    [Header("Back & Long-Press")]
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Back & Long-Press Scene")]
    [Tooltip("Scene loaded when user confirms stopping the lesson on long press. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional audio cue played right before returning to the game menu after confirmation.")]
    public AudioClip backToMenuAudio;

    [Header("Intro Lesson (plays BEFORE the Welcome Message)")]
    public List<IntroLessonPage> introLessonPages = new List<IntroLessonPage>();
    public float delayBetweenIntroPages = 0.5f;

    [Header("Scene Text (documentation only - nothing displays these on screen)")]
    [TextArea(2, 5)]
    public string welcomeMessage = "Welcome to Braille Sounds Around!";

    [TextArea(2, 5)]
    public string letsLearnMessage = "Let's identify some sounds.";

    [TextArea(2, 5)]
    public string completedMessage = "Great job! You finished the lesson.";

    [TextArea(2, 5)]
    public string repeatQuestionMessage = "You finished the lesson. Do you want to repeat again? Press R to repeat or Next to finish.";

    [Header("Lesson Flow")]
    public List<BrailleLesson> lessons = new List<BrailleLesson>();
    public float delayAfterVoice = 0.35f;
    public float noAudioFallbackDelay = 2f;
    [Tooltip("Pause between story lines. QuizManager6 reads this value when it plays the story.")]
    public float delayBetweenStoryLines = 0.5f;

    [Header("Debug")]
    public bool logDebug = true;

    private FlowStage currentFlowStage = FlowStage.IntroPages;
    private int currentIntroPageIndex = 0;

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

    private void Awake()
    {
        if (quizManager == null)
            quizManager = GetComponent<QuizManager6>();

        if (voiceAudioSource != null)
        {
            voiceAudioSource.playOnAwake = false;
            voiceAudioSource.loop = false;
        }
    }

    private void OnEnable()
    {
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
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
            Debug.Log("LessonController6WithBack started.");

        if (quizManager == null)
        {
            Debug.LogError("[LessonController6WithBack] No QuizManager6 assigned/found - quiz flow cannot run.");
            return;
        }

        currentFlowStage = FlowStage.IntroPages;
        currentIntroPageIndex = 0;
        RunFlow(BeginSceneFlow(0, false));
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
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);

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

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log($"[LessonController6WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseAudio();
        PauseOtherAudioSourcesInScene(recordPlayingSources: true);
        SetStopConfirmPanelActive(true);
        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (returningToMenu)
            return;

        returningToMenu = true;
        waitingForStopConfirmation = false;
        currentFlowStage = FlowStage.Finished;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController6WithBack] Confirmed stop lesson - returning to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizManager != null)
        {
            quizManager.enabled = false;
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
            Debug.Log("[LessonController6WithBack] Cancelled stop - staying on lesson and continuing audio.");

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
                stayElapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }
        else if (!string.IsNullOrEmpty(stayOnLessonMessage))
        {
            SpeakTextSafely(stayOnLessonMessage);
            yield return WaitUnscaled(1.2f);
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
                resumeElapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return WaitUnscaled(delayAfterVoice);
        }

        if (currentFlowStage == FlowStage.IntroPages)
        {
            int nextPageIndex = resumedClip ? currentIntroPageIndex + 1 : currentIntroPageIndex;
            RunFlow(BeginSceneFlow(nextPageIndex, false));
        }
        else if (currentFlowStage == FlowStage.WelcomeAndLetsLearn)
        {
            bool skipWelcome = resumedClip && resumedClipRef == welcomeAudio;
            bool skipLetsLearn = resumedClip && resumedClipRef == letsLearnAudio;
            RunFlow(ContinueWelcomeAndStartQuiz(skipWelcome, skipLetsLearn));
        }
        else
        {
            StartQuiz();
        }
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

    private IEnumerator BeginSceneFlow(int startIntroPageIndex, bool skipCurrentPageAudioOnce)
    {
        if (currentFlowStage == FlowStage.IntroPages)
        {
            yield return PlayIntroLessonPages(startIntroPageIndex, skipCurrentPageAudioOnce);

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return WaitUnscaled(delayAfterVoice);

            if (waitingForStopConfirmation || returningToMenu)
                yield break;
        }

        yield return ContinueWelcomeAndStartQuiz(false, false);
    }

    private IEnumerator ContinueWelcomeAndStartQuiz(bool skipWelcome, bool skipLetsLearn)
    {
        currentFlowStage = FlowStage.WelcomeAndLetsLearn;

        if (!skipWelcome)
        {
            yield return PlayVoiceLine(welcomeMessage, welcomeAudio, noAudioFallbackDelay);
            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return WaitUnscaled(delayAfterVoice);
            if (waitingForStopConfirmation || returningToMenu)
                yield break;
        }

        if (!skipLetsLearn)
        {
            yield return PlayVoiceLine(letsLearnMessage, letsLearnAudio, noAudioFallbackDelay);
            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return WaitUnscaled(delayAfterVoice);
            if (waitingForStopConfirmation || returningToMenu)
                yield break;
        }

        currentFlowStage = FlowStage.Finished;
        StartQuiz();
    }

    private IEnumerator PlayIntroLessonPages(int startIndex = 0, bool skipCurrentPageAudioOnce = false)
    {
        currentFlowStage = FlowStage.IntroPages;

        if (introLessonPages == null) yield break;

        for (int i = Mathf.Clamp(startIndex, 0, introLessonPages.Count); i < introLessonPages.Count; i++)
        {
            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            IntroLessonPage page = introLessonPages[i];
            if (page == null) continue;
            if (string.IsNullOrWhiteSpace(page.pageText) && page.pageAudio == null) continue;

            currentIntroPageIndex = i;

            bool skipAudioThisIteration = (i == startIndex && skipCurrentPageAudioOnce);
            if (!skipAudioThisIteration)
            {
                yield return PlayVoiceLine(page.pageText, page.pageAudio, noAudioFallbackDelay);
            }

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return WaitUnscaled(delayBetweenIntroPages);
        }
    }

    private void StartQuiz()
    {
        if (waitingForStopConfirmation || returningToMenu)
            return;

        if (quizManager == null)
        {
            Debug.LogWarning("[LessonController6WithBack] No QuizManager6 assigned - cannot start the quiz.");
            return;
        }

        quizManager.StartQuiz(0);
    }

    private IEnumerator ReturnToGameMenuRoutine()
    {
        if (backToMenuAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = backToMenuAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float grace = 0f;
            while (!voiceAudioSource.isPlaying && grace < 1f)
            {
                grace += Time.unscaledDeltaTime;
                yield return null;
            }

            while (voiceAudioSource.isPlaying)
                yield return null;
        }

        if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            Debug.LogWarning("[LessonController6WithBack] mainMenuSceneName is empty - cannot load game menu.");
        }
    }

    private IEnumerator WaitUnscaled(float duration)
    {
        if (duration <= 0f)
            yield break;

        float elapsed = 0f;
        while (elapsed < duration && !returningToMenu && !waitingForStopConfirmation)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private IEnumerator PlayVoiceLine(string debugMessage, AudioClip clip, float fallbackWait)
    {
        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Lesson6 VO] {debugMessage}");

        if (voiceAudioSource != null && (clip != null || voiceAudioSource.isPlaying))
        {
            if (clip != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.loop = false;
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();

                float grace = 0f;
                while (!voiceAudioSource.isPlaying && grace < 1f && !waitingForStopConfirmation && !returningToMenu)
                {
                    grace += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                yield return null;
        }
        else if (fallbackWait > 0f)
        {
            yield return WaitUnscaled(fallbackWait);
        }
    }
}