using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonController12WithBack : MonoBehaviour
{
    public event Action OnLessonPagesFinished;

    public enum LessonPageType { InformationOnly, InteractivePractice }

    [Serializable]
    public class LessonInfoBeat
    {
        [Tooltip("Developer reference only: what the audio says. Never shown or spoken.")]
        [TextArea(2, 4)]
        public string transcript;

        public AudioClip audio;
    }

    [Serializable]
    public class LessonPage
    {
        [Header("Identity")]
        [Tooltip("Developer label used in the Inspector and debug logs only.")]
        public string title;

        [Header("Page Type")]
        [Tooltip("Information Only: plays the beats below, then moves on automatically.\nInteractive Practice: plays the beats below, then requires the learner to type 'Practice Word' correctly before moving on.")]
        public LessonPageType pageType = LessonPageType.InformationOnly;

        [Header("Information Beats (played in order)")]
        [Tooltip("Each beat is one audio clip, played in sequence. For an Interactive Practice page, these play BEFORE the practice prompt below.")]
        public List<LessonInfoBeat> informationBeats = new List<LessonInfoBeat>();

        [Header("Interactive Practice (used only if Page Type = Interactive Practice)")]
        [Tooltip("The word the learner must type, e.g. 'Bell'.")]
        public string practiceWord = "";

        [Tooltip("If true, the first letter must be typed as a capital: preceded by the Braille capital indicator (Dot 6), followed by the remaining letters.")]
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
                    patterns.Add(LessonController12.BrailleCapitalIndicatorPattern);

                char upper = char.ToUpperInvariant(c);
                patterns.Add(LessonController12.BrailleAlphabetPatterns.TryGetValue(upper, out string pattern) ? pattern : "000000");

                isFirstLetter = false;
            }

            return patterns;
        }
    }

    [Header("Quiz Hand-off")]
    public QuizController12 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Tooltip("Played after the last page: 'Press repeat to repeat the lesson or next to begin the quiz.'")]
    public AudioClip lessonChoiceAudio;

    [Header("Back & Long-Press")]
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Lesson Pages (Information Only / Interactive Practice)")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [Tooltip("Silent wait used when an audio clip is missing, so the flow keeps its pacing.")]
    public float noAudioTextDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentPageIndex = -1;
    private int pagePracticeMistakeCount = 0;

    private bool waitingForPagePracticeAnswer = false;
    private bool waitingForLessonChoice = false;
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

        if (logDebug)
            Debug.Log("LessonController12WithBack started.");

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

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
            Debug.Log($"[LessonController12WithBack] {stopLessonPromptMessage}");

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
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController12WithBack] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizController != null)
        {
            quizController.enabled = false;
            quizController.ConfirmStopFromLesson();
        }

        UnityEngine.SceneManagement.SceneManager.LoadScene("GameMenu");
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController12WithBack] Cancelled stop - staying on lesson and continuing audio.");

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

    private IEnumerator PlayVoice(float fallbackWait, params AudioClip[] clips)
    {
        bool playedAny = false;

        if (voiceAudioSource != null && clips != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;

                voiceAudioSource.Stop();
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();
                playedAny = true;

                while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                {
                    yield return null;
                }
            }
        }

        if (!playedAny && fallbackWait > 0f && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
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

            yield return PlayVoice(noAudioTextDelay, beat.audio);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            yield return AskPagePracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex + 1);
        }
    }

    private IEnumerator AskPagePracticeInput(LessonPage page)
    {
        yield return PlayVoice(noAudioTextDelay, page.promptAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        ResetPagePracticeInput(page);
        waitingForPagePracticeAnswer = true;
    }

    private void ResetPagePracticeInput(LessonPage page)
    {
        currentPagePracticeTypedPatterns.Clear();
        pageWaitingForCapitalIndicator = page.requireCapitalFirstLetter;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!waitingForPagePracticeAnswer || waitingForStopConfirmation || returningToMenu)
            return;

        HandlePagePracticeLetterInput(submittedPattern);
    }

    private void HandlePagePracticeLetterInput(string pattern)
    {
        LessonPage page = lessonPages[currentPageIndex];
        List<string> targetPatterns = page.GetTargetPatterns();

        if (pageWaitingForCapitalIndicator)
        {
            if (pattern != LessonController12.BrailleCapitalIndicatorPattern)
            {
                waitingForPagePracticeAnswer = false;
                RegisterPagePracticeMistake(page);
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
            RegisterPagePracticeMistake(page);
        }
    }

    private void RegisterPagePracticeMistake(LessonPage page)
    {
        pagePracticeMistakeCount++;

        if (pagePracticeMistakeCount >= mistakesBeforeSupport)
            RunFlow(HandlePagePracticeSupportThenRetry(page));
        else
            RunFlow(HandlePagePracticeWrongAnswer(page));
    }

    private IEnumerator HandlePagePracticeCorrectAnswer(LessonPage page)
    {
        AudioClip clip = page.successAudio != null ? page.successAudio : genericCorrectAudio;

        yield return PlayVoice(noAudioTextDelay, clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(LessonPage page)
    {
        AudioClip clip = page.wrongAudio != null ? page.wrongAudio : genericTryAgainAudio;

        yield return PlayVoice(noAudioTextDelay, clip);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(LessonPage page)
    {
        yield return PlayVoice(noAudioTextDelay, page.supportAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            pagePracticeMistakeCount = 0;

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayVoice(noAudioTextDelay, lessonChoiceAudio);
    }

    private void HandleRepeat()
    {
        if (waitingForStopConfirmation || returningToMenu)
            return;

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
        if (!waitingForLessonChoice || waitingForStopConfirmation || returningToMenu)
            return;

        waitingForLessonChoice = false;

        StopResumeStayRoutine();
        StopFlow();
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (logDebug)
            Debug.Log("LessonController12WithBack: lesson pages finished, handing over to the quiz.");

        OnLessonPagesFinished?.Invoke();

        if (quizController != null)
            quizController.BeginQuiz();
    }
}