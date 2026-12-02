using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BrailleAlphabet7
{
    /// <summary>Braille capital indicator (Dot 6), typed immediately before a capitalized letter.</summary>
    public const string CapitalIndicator = "000001";

    private static readonly Dictionary<char, string> Patterns = new Dictionary<char, string>
    {
        { 'A', "100000" }, { 'B', "110000" }, { 'C', "100100" }, { 'D', "100110" },
        { 'E', "100010" }, { 'F', "110100" }, { 'G', "110110" }, { 'H', "110010" },
        { 'I', "010100" }, { 'J', "010110" }, { 'K', "101000" }, { 'L', "111000" },
        { 'M', "101100" }, { 'N', "101110" }, { 'O', "101010" }, { 'P', "111100" },
        { 'Q', "111110" }, { 'R', "111010" }, { 'S', "011100" }, { 'T', "011110" },
        { 'U', "101001" }, { 'V', "111001" }, { 'W', "010111" }, { 'X', "101101" },
        { 'Y', "101111" }, { 'Z', "101011" },
    };

    /// <summary>Looks up the 6-dot pattern for a letter. Case-insensitive.</summary>
    public static bool TryGetPattern(char letter, out string pattern)
    {
        return Patterns.TryGetValue(char.ToUpperInvariant(letter), out pattern);
    }
}

public class LessonController7WithBack : MonoBehaviour
{
    public enum LessonPageType { InformationOnly, InteractivePractice }

    [Serializable]
    public class LessonPage
    {
        [Tooltip("Editor/debug label only. Never shown or spoken.")]
        public string title;

        [Header("Page Type")]
        [Tooltip("Information Only: plays the beats below, then moves on automatically.\nInteractive Practice: plays the beats below, then requires the learner to type 'Practice Word' correctly before moving on.")]
        public LessonPageType pageType = LessonPageType.InformationOnly;

        [Header("Information Beats (played in order)")]
        [Tooltip("Each clip is one 'beat', played one after another. For an Interactive Practice page these play BEFORE the practice prompt below.")]
        public List<AudioClip> informationAudio = new List<AudioClip>();

        [Header("Interactive Practice (used only if Page Type = Interactive Practice)")]
        [Tooltip("The word the learner must type, e.g. 'Bell'.")]
        public string practiceWord = "";

        [Tooltip("If true, the first letter must be typed as a capital - preceded by the Braille capital indicator (Dot 6) - followed by the remaining letters in lowercase.")]
        public bool requireCapitalFirstLetter = true;

        public AudioClip promptAudio;
        public AudioClip successAudio;
        public AudioClip wrongAudio;
        public AudioClip supportAudio;

        public List<string> GetTargetPatterns()
        {
            var patterns = new List<string>();
            if (string.IsNullOrEmpty(practiceWord)) return patterns;

            bool isFirstLetter = true;

            foreach (char c in practiceWord)
            {
                if (!char.IsLetter(c)) continue;

                if (isFirstLetter && requireCapitalFirstLetter)
                    patterns.Add(BrailleAlphabet7.CapitalIndicator);

                patterns.Add(BrailleAlphabet7.TryGetPattern(c, out string pattern) ? pattern : "000000");

                isFirstLetter = false;
            }

            return patterns;
        }
    }

    private enum FlowStage
    {
        LessonPageBeats,
        PracticePrompt,
        WaitingPracticeAnswer,
        LessonEndChoice,
        Finished
    }

    [Header("Hand-off to the Quiz")]
    [Tooltip("Started when the learner chooses 'Next' after the lesson pages.")]
    public QuizController7 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    [Tooltip("Played after the last page: 'Press repeat to repeat the lesson or next to begin the quiz.'")]
    public AudioClip lessonChoiceAudio;
    [Tooltip("Used when a practice page has no success audio of its own.")]
    public AudioClip genericCorrectAudio;
    [Tooltip("Used when a practice page has no wrong-answer audio of its own.")]
    public AudioClip genericTryAgainAudio;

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

    [Header("Lesson Pages (Information Only / Interactive Practice)")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [Tooltip("How long to pause when a step has no audio clip assigned, so the flow never stalls.")]
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private FlowStage currentFlowStage = FlowStage.LessonPageBeats;
    private int currentPageIndex = -1;
    private int currentBeatIndex = 0;

    private bool waitingForLessonChoice = false;
    private bool waitingForPracticeAnswer = false;
    private bool waitingForCapitalIndicator = false;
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

    private int practiceMistakeCount = 0;
    private readonly List<string> typedPatterns = new List<string>();
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;

    private bool IsInputOrFlowBlocked =>
        returningToMenu || waitingForStopConfirmation || backHeld || longPressTriggered;

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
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
            Debug.Log("[LessonController7WithBack] Started.");

        if (quizController == null)
            Debug.LogWarning("[LessonController7WithBack] No QuizController7 assigned - the quiz cannot start after the lesson.");

        BeginLesson();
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
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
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
            StopFlow();
            CaptureAndPauseAudio();
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
        }

        if (Input.GetKey(backKey))
        {
            if (backHeld)
            {
                StopFlow();
                CaptureAndPauseAudio();
                PauseOtherAudioSourcesInScene(recordPlayingSources: true);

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
                ResumeCurrentStageFlow(resumedClip: false, resumedClipRef: null);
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
        longPressTriggered = true;
        waitingForPracticeAnswer = false;
        waitingForLessonChoice = false;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log($"[LessonController7WithBack] {stopLessonPromptMessage}");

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
        waitingForLessonChoice = false;
        waitingForPracticeAnswer = false;
        backHeld = false;
        longPressTriggered = false;
        currentFlowStage = FlowStage.Finished;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController7WithBack] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizController != null)
        {
            quizController.enabled = false;
            quizController.ConfirmStopFromLesson();
        }

        StartCoroutine(ReturnToGameMenuRoutine());
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        backHeld = false;
        longPressTriggered = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController7WithBack] Cancelled stop - staying on lesson and continuing audio.");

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
            while (stayElapsed < stayLessonAudio.length && !IsInputOrFlowBlocked)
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

        if (IsInputOrFlowBlocked)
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
                   !IsInputOrFlowBlocked)
            {
                resumeElapsed += Time.deltaTime;
                yield return null;
            }

            if (IsInputOrFlowBlocked)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (IsInputOrFlowBlocked)
            yield break;

        ResumeCurrentStageFlow(resumedClip, resumedClipRef);
    }

    private void ResumeCurrentStageFlow(bool resumedClip, AudioClip resumedClipRef)
    {
        if (IsInputOrFlowBlocked)
            return;

        if (currentFlowStage == FlowStage.LessonPageBeats)
        {
            if (currentPageIndex >= 0 && currentPageIndex < lessonPages.Count)
            {
                LessonPage page = lessonPages[currentPageIndex];
                int safeBeatIndex = Mathf.Clamp(currentBeatIndex, 0, page.informationAudio.Count);

                bool resumedBeatClip = resumedClip &&
                                       safeBeatIndex < page.informationAudio.Count &&
                                       resumedClipRef == page.informationAudio[safeBeatIndex];
                int nextBeat = resumedBeatClip ? safeBeatIndex + 1 : safeBeatIndex;

                RunFlow(ContinueLessonPageFlow(page, nextBeat, false));
            }
            else
            {
                StartLessonPage(0);
            }
        }
        else if (currentFlowStage == FlowStage.PracticePrompt)
        {
            if (currentPageIndex >= 0 && currentPageIndex < lessonPages.Count)
            {
                LessonPage page = lessonPages[currentPageIndex];
                bool resumedPromptClip = resumedClip && resumedClipRef == page.promptAudio;

                if (resumedPromptClip)
                {
                    ResetPracticeAttemptState(page);
                    currentFlowStage = FlowStage.WaitingPracticeAnswer;
                    waitingForPracticeAnswer = true;
                }
                else
                {
                    RunFlow(AskPracticeInput(page));
                }
            }
            else
            {
                StartLessonPage(0);
            }
        }
        else if (currentFlowStage == FlowStage.WaitingPracticeAnswer)
        {
            if (currentPageIndex >= 0 && currentPageIndex < lessonPages.Count)
            {
                LessonPage page = lessonPages[currentPageIndex];
                bool isSuccessClip = resumedClip &&
                                     (resumedClipRef == page.successAudio || resumedClipRef == genericCorrectAudio);
                bool isRetryClip = resumedClip &&
                                   (resumedClipRef == page.wrongAudio ||
                                    resumedClipRef == genericTryAgainAudio ||
                                    resumedClipRef == page.supportAudio);

                if (isSuccessClip)
                {
                    RunFlow(AdvanceAfterResumedSuccess());
                }
                else if (isRetryClip)
                {
                    RunFlow(AskPracticeInput(page));
                }
                else
                {
                    currentFlowStage = FlowStage.WaitingPracticeAnswer;
                    waitingForPracticeAnswer = true;
                }
            }
            else
            {
                StartLessonPage(0);
            }
        }
        else if (currentFlowStage == FlowStage.LessonEndChoice)
        {
            currentFlowStage = FlowStage.LessonEndChoice;
            waitingForLessonChoice = true;
        }
        else
        {
            StartLessonPage(0);
        }
    }

    private IEnumerator AdvanceAfterResumedSuccess()
    {
        yield return new WaitForSeconds(delayAfterCorrect);
        if (IsInputOrFlowBlocked)
            yield break;
        StartLessonPage(currentPageIndex + 1);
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

    public void BeginLesson()
    {
        if (IsInputOrFlowBlocked)
            return;

        waitingForLessonChoice = false;
        waitingForPracticeAnswer = false;
        currentFlowStage = FlowStage.LessonPageBeats;

        StartLessonPage(0);
    }

    private void RunFlow(IEnumerator routine)
    {
        if (IsInputOrFlowBlocked)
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

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private IEnumerator PlayVoice(AudioClip clip, string context)
    {
        if (IsInputOrFlowBlocked)
            yield break;

        if (clip == null || voiceAudioSource == null)
        {
            if (logDebug)
                Debug.LogWarning($"[LessonController7WithBack] No audio for: {context}");

            yield return new WaitForSeconds(noAudioFallbackDelay);
            yield break;
        }

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        float elapsed = 0f;
        float maxDuration = Mathf.Max(0.05f, clip.length + 0.1f);
        while ((voiceAudioSource.isPlaying || elapsed < 0.08f) &&
               elapsed < maxDuration &&
               !IsInputOrFlowBlocked)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private static AudioClip ClipOrFallback(AudioClip preferred, AudioClip fallback)
    {
        return preferred != null ? preferred : fallback;
    }

    private void ResetPracticeAttemptState(LessonPage page)
    {
        typedPatterns.Clear();
        waitingForCapitalIndicator = page != null && page.requireCapitalFirstLetter;
    }

    private void StartLessonPage(int index)
    {
        if (IsInputOrFlowBlocked)
            return;

        if (index < 0 || index >= lessonPages.Count)
        {
            RunFlow(FinishLessonPagesAndWaitForChoice());
            return;
        }

        currentPageIndex = index;
        currentBeatIndex = 0;
        currentFlowStage = FlowStage.LessonPageBeats;
        waitingForLessonChoice = false;
        waitingForPracticeAnswer = false;
        practiceMistakeCount = 0;
        typedPatterns.Clear();

        if (logDebug)
            Debug.Log($"[LessonController7WithBack] Starting lesson page {index}: {lessonPages[index].title}");

        RunFlow(ContinueLessonPageFlow(lessonPages[index], 0, false));
    }

    private IEnumerator ContinueLessonPageFlow(LessonPage page, int startBeatIndex, bool skipCurrentBeatAudioOnce)
    {
        currentFlowStage = FlowStage.LessonPageBeats;

        for (int i = Mathf.Clamp(startBeatIndex, 0, page.informationAudio.Count); i < page.informationAudio.Count; i++)
        {
            if (IsInputOrFlowBlocked)
                yield break;

            currentBeatIndex = i;

            bool skipThisBeatAudio = (i == startBeatIndex && skipCurrentBeatAudioOnce);
            if (!skipThisBeatAudio)
            {
                yield return PlayVoice(page.informationAudio[i], $"page {currentPageIndex} ({page.title}), beat {i}");
            }

            if (IsInputOrFlowBlocked)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (IsInputOrFlowBlocked)
            yield break;

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            if (page.GetTargetPatterns().Count == 0)
            {
                Debug.LogWarning($"[LessonController7WithBack] Page {currentPageIndex} ({page.title}) is Interactive Practice but has no practice word - skipping practice.");
                StartLessonPage(currentPageIndex + 1);
                yield break;
            }

            yield return AskPracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex + 1);
        }
    }

    private IEnumerator AskPracticeInput(LessonPage page)
    {
        currentFlowStage = FlowStage.PracticePrompt;
        waitingForPracticeAnswer = false;
        ResetPracticeAttemptState(page);

        yield return PlayVoice(page.promptAudio, $"practice prompt, page {currentPageIndex} ({page.title})");

        if (IsInputOrFlowBlocked)
            yield break;

        currentFlowStage = FlowStage.WaitingPracticeAnswer;
        waitingForPracticeAnswer = true;
    }

    private void HandlePracticeChord(string pattern)
    {
        if (IsInputOrFlowBlocked || currentPageIndex < 0 || currentPageIndex >= lessonPages.Count)
            return;

        LessonPage page = lessonPages[currentPageIndex];
        List<string> targetPatterns = page.GetTargetPatterns();

        if (waitingForCapitalIndicator)
        {
            if (pattern != BrailleAlphabet7.CapitalIndicator)
            {
                RegisterWrongPracticeAnswer(page);
                return;
            }

            waitingForCapitalIndicator = false;
            typedPatterns.Add(pattern);
            return;
        }

        typedPatterns.Add(pattern);

        if (typedPatterns.Count < targetPatterns.Count)
            return;

        waitingForPracticeAnswer = false;

        bool isCorrect = true;
        for (int i = 0; i < targetPatterns.Count; i++)
        {
            if (typedPatterns[i] != targetPatterns[i])
            {
                isCorrect = false;
                break;
            }
        }

        if (isCorrect)
        {
            practiceMistakeCount = 0;
            RunFlow(HandlePracticeCorrect(page));
        }
        else
        {
            RegisterWrongPracticeAnswer(page);
        }
    }

    private void RegisterWrongPracticeAnswer(LessonPage page)
    {
        waitingForPracticeAnswer = false;
        practiceMistakeCount++;

        if (practiceMistakeCount >= mistakesBeforeSupport)
            RunFlow(HandlePracticeSupportThenRetry(page));
        else
            RunFlow(HandlePracticeWrong(page));
    }

    private IEnumerator HandlePracticeCorrect(LessonPage page)
    {
        currentFlowStage = FlowStage.WaitingPracticeAnswer;
        AudioClip clip = ClipOrFallback(page.successAudio, genericCorrectAudio);

        yield return PlayVoice(clip, $"practice success, page {currentPageIndex} ({page.title})");
        yield return new WaitForSeconds(delayAfterCorrect);

        if (IsInputOrFlowBlocked)
            yield break;

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePracticeWrong(LessonPage page)
    {
        currentFlowStage = FlowStage.WaitingPracticeAnswer;
        AudioClip clip = ClipOrFallback(page.wrongAudio, genericTryAgainAudio);

        yield return PlayVoice(clip, $"practice wrong answer, page {currentPageIndex} ({page.title})");

        if (IsInputOrFlowBlocked)
            yield break;

        yield return AskPracticeInput(page);
    }

    private IEnumerator HandlePracticeSupportThenRetry(LessonPage page)
    {
        currentFlowStage = FlowStage.WaitingPracticeAnswer;
        yield return PlayVoice(page.supportAudio, $"practice support, page {currentPageIndex} ({page.title})");

        if (IsInputOrFlowBlocked)
            yield break;

        if (resetMistakesAfterSupport)
            practiceMistakeCount = 0;

        yield return AskPracticeInput(page);
    }

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        currentFlowStage = FlowStage.LessonEndChoice;
        waitingForLessonChoice = true;

        yield return PlayVoice(lessonChoiceAudio, "lesson choice");
    }

    private IEnumerator ReturnToGameMenuRoutine()
    {
        if (backToMenuAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = backToMenuAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float elapsed = 0f;
            while (elapsed < backToMenuAudio.length)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }

        if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            Debug.LogWarning("[LessonController7WithBack] mainMenuSceneName is empty - cannot load game menu.");
        }
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (IsInputOrFlowBlocked || !waitingForPracticeAnswer)
            return;

        HandlePracticeChord(submittedPattern);
    }

    private void HandleRepeat()
    {
        if (IsInputOrFlowBlocked)
            return;

        if (waitingForPracticeAnswer)
        {
            practiceMistakeCount = 0;
            RunFlow(AskPracticeInput(lessonPages[currentPageIndex]));
            return;
        }

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            StopVoice();
            StartLessonPage(0);
        }
    }

    private void HandleNext()
    {
        if (IsInputOrFlowBlocked || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        currentFlowStage = FlowStage.Finished;
        StopFlow();
        StopVoice();

        if (quizController != null)
            quizController.BeginQuiz();
        else
            Debug.LogError("[LessonController7WithBack] Cannot start the quiz: no QuizController7 assigned.");
    }
}