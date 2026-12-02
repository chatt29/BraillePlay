using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonController11WithBack : MonoBehaviour
{
    public enum LessonPageType { InformationOnly, InteractivePractice }

    [Serializable]
    public class LessonInfoBeat
    {
        public AudioClip audio;
    }

    [Serializable]
    public class LessonPage
    {
        [Header("Editor Label (never shown to the player)")]
        public string title;

        [Header("Page Type")]
        [Tooltip("Information Only: plays the beats, then moves on automatically.\nInteractive Practice: plays the beats, then requires the learner to type 'Practice Word' correctly before moving on.")]
        public LessonPageType pageType = LessonPageType.InformationOnly;

        [Header("Information Beats (played in order)")]
        public List<LessonInfoBeat> informationBeats = new List<LessonInfoBeat>();

        [Header("Interactive Practice (only used if Page Type = Interactive Practice)")]
        [Tooltip("The word the learner must type, e.g. 'Ham'.")]
        public string practiceWord = "";

        [Tooltip("If true, the first letter must be preceded by the Braille capital indicator (Dot 6).")]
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
                    patterns.Add(BrailleCodes11.CapitalIndicatorPattern);

                char upper = char.ToUpperInvariant(c);
                patterns.Add(BrailleCodes11.AlphabetPatterns.TryGetValue(upper, out string pattern)
                    ? pattern
                    : "000000");

                isFirstLetter = false;
            }

            return patterns;
        }
    }

    [Header("Hand-off")]
    [Tooltip("Started when the learner presses Next after the lesson pages.")]
    public QuizController11 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip lessonChoiceAudio;
    public AudioClip genericCorrectAudio;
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

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float delayAfterCorrect = 0.75f;
    [Tooltip("Short pause used when an audio clip is missing, so the flow never stalls.")]
    public float missingAudioDelay = 0.5f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private bool lessonRunning = false;
    private bool waitingForLessonChoice = false;
    private bool waitingForPagePracticeAnswer = false;
    private bool pageWaitingForCapitalIndicator = true;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool wasVoicePlayingBeforePrompt = false;

    private int currentPageIndex = -1;
    private int pagePracticeMistakeCount = 0;
    private readonly List<string> currentPagePracticeTypedPatterns = new List<string>();
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;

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

        if (logDebug) Debug.Log("LessonController11WithBack started.");

        lessonRunning = true;
        waitingForLessonChoice = false;
        waitingForPagePracticeAnswer = false;

        StartLessonPage(0);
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
        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            CaptureAndPauseVoice();
            PauseOtherAudioSourcesInScene();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene();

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
            Debug.Log($"[LessonController11WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseVoice();
        PauseOtherAudioSourcesInScene();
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
        waitingForPagePracticeAnswer = false;
        lessonRunning = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController11WithBack] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizController != null)
        {
            quizController.enabled = false;
            quizController.ConfirmStopFromLesson();
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("GameMenu");
        }
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController11WithBack] Cancelled stop - staying on lesson and continuing audio.");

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

            float elapsed = 0f;
            while (elapsed < stayLessonAudio.length && !waitingForStopConfirmation && !returningToMenu)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
        else if (TTSManager.Instance != null && !string.IsNullOrEmpty(stayOnLessonMessage))
        {
            TTSManager.Instance.Speak(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();
        ResumeInterruptedVoiceIfAny();
    }

    private void CaptureAndPauseVoice()
    {
        if (voiceAudioSource != null && voiceAudioSource.isPlaying && voiceAudioSource.clip != null)
        {
            if (!wasVoicePlayingBeforePrompt)
            {
                interruptedVoiceClip = voiceAudioSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, Mathf.Max(0f, interruptedVoiceClip.length - 0.05f));
                wasVoicePlayingBeforePrompt = true;
            }
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedVoice()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        wasVoicePlayingBeforePrompt = false;
    }

    private void ResumeInterruptedVoiceIfAny()
    {
        if (!wasVoicePlayingBeforePrompt || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedVoice();
            return;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        ClearInterruptedVoice();

        voiceAudioSource.clip = clipToResume;
        voiceAudioSource.time = timeToResume;
        voiceAudioSource.Play();
    }

    private void PauseOtherAudioSourcesInScene()
    {
        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceAudioSource)
                continue;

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

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null)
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
        if (recordedClip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = recordedClip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            return;
        }

        if (TTSManager.Instance != null && !string.IsNullOrEmpty(systemFallbackText))
        {
            TTSManager.Instance.Speak(systemFallbackText);
        }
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

    private void StartLessonPage(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= lessonPages.Count)
        {
            RunFlow(FinishLessonPagesAndWaitForChoice());
            return;
        }

        currentPageIndex = index;
        waitingForPagePracticeAnswer = false;
        pagePracticeMistakeCount = 0;
        currentPagePracticeTypedPatterns.Clear();

        if (logDebug)
            Debug.Log($"Starting lesson page {index}: {lessonPages[index].title}");

        RunFlow(PlayLessonPage(lessonPages[index]));
    }

    private IEnumerator PlayLessonPage(LessonPage page)
    {
        foreach (LessonInfoBeat beat in page.informationBeats)
        {
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return PlayVoice(beat.audio);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (page.pageType == LessonPageType.InteractivePractice)
            yield return AskPagePracticeInput(page);
        else
            StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator AskPagePracticeInput(LessonPage page)
    {
        yield return PlayVoice(page.promptAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentPagePracticeTypedPatterns.Clear();
        pageWaitingForCapitalIndicator = true;
        waitingForPagePracticeAnswer = true;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!lessonRunning || waitingForStopConfirmation || returningToMenu) return;

        if (waitingForPagePracticeAnswer)
            HandlePagePracticeLetterInput(submittedPattern);
    }

    private void HandlePagePracticeLetterInput(string pattern)
    {
        if (!waitingForPagePracticeAnswer) return;

        LessonPage page = lessonPages[currentPageIndex];
        List<string> targetPatterns = page.GetTargetPatterns();

        if (pageWaitingForCapitalIndicator)
        {
            if (pattern != BrailleCodes11.CapitalIndicatorPattern)
            {
                waitingForPagePracticeAnswer = false;
                pagePracticeMistakeCount++;

                if (pagePracticeMistakeCount >= mistakesBeforeSupport)
                    RunFlow(HandlePagePracticeSupportThenRetry(page));
                else
                    RunFlow(HandlePagePracticeWrongAnswer(page));

                return;
            }

            pageWaitingForCapitalIndicator = false;
            currentPagePracticeTypedPatterns.Add(pattern);
            return;
        }

        currentPagePracticeTypedPatterns.Add(pattern);

        if (currentPagePracticeTypedPatterns.Count < targetPatterns.Count)
            return;

        waitingForPagePracticeAnswer = false;

        bool isCorrect = true;
        for (int i = 0; i < targetPatterns.Count; i++)
        {
            if (currentPagePracticeTypedPatterns[i] != targetPatterns[i])
            {
                isCorrect = false;
                break;
            }
        }

        if (isCorrect)
        {
            pagePracticeMistakeCount = 0;
            RunFlow(HandlePagePracticeCorrectAnswer(page));
        }
        else
        {
            pagePracticeMistakeCount++;

            if (pagePracticeMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandlePagePracticeSupportThenRetry(page));
            else
                RunFlow(HandlePagePracticeWrongAnswer(page));
        }
    }

    private IEnumerator HandlePagePracticeCorrectAnswer(LessonPage page)
    {
        yield return PlayVoice(page.successAudio != null ? page.successAudio : genericCorrectAudio);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(LessonPage page)
    {
        yield return PlayVoice(page.wrongAudio != null ? page.wrongAudio : genericTryAgainAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        pageWaitingForCapitalIndicator = true;
        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(LessonPage page)
    {
        yield return PlayVoice(page.supportAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            pagePracticeMistakeCount = 0;

        pageWaitingForCapitalIndicator = true;
        yield return AskPagePracticeInput(page);
    }

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;
        yield return PlayVoice(lessonChoiceAudio);
    }

    private void HandleRepeat()
    {
        if (!lessonRunning || waitingForStopConfirmation || returningToMenu) return;

        if (waitingForPagePracticeAnswer)
        {
            LessonPage page = lessonPages[currentPageIndex];
            pagePracticeMistakeCount = 0;
            RunFlow(AskPagePracticeInput(page));
            return;
        }

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            StartLessonPage(0);
        }
    }

    private void HandleNext()
    {
        if (!lessonRunning || !waitingForLessonChoice || waitingForStopConfirmation || returningToMenu) return;

        waitingForLessonChoice = false;
        lessonRunning = false;
        StopResumeStayRoutine();
        StopFlow();

        if (quizController != null)
            quizController.BeginQuiz();
        else
            Debug.LogWarning("[LessonController11WithBack] No QuizController11 assigned - the quiz cannot start.");
    }

    private IEnumerator PlayVoice(AudioClip clip)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (clip == null || voiceAudioSource == null)
        {
            if (logDebug) Debug.LogWarning("[LessonController11WithBack] Missing audio clip or AudioSource.");
            yield return new WaitForSeconds(missingAudioDelay);
            yield break;
        }

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
        }
    }
}