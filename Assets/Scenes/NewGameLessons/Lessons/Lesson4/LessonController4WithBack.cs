using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonController4WithBack : MonoBehaviour
{
    [Serializable]
    public class LessonPage
    {
        [TextArea(5, 10)]
        [Tooltip("Optional reference text for designers/testers. Not shown on screen - this is an audio-only experience. Useful for Debug logging when testing without audio clips assigned.")]
        public string lessonText;

        [Header("Audio")]
        public AudioClip lessonAudio;
    }

    [Serializable]
    public class LessonLetter
    {
        [Header("Identity")]
        [Tooltip("The letter this entry teaches (A-Z). The correct Braille pattern is derived from this automatically.")]
        public char letter = 'A';

        [Header("1. Introduction")]
        [Tooltip("e.g. 'This is Letter A.'")]
        [TextArea(2, 4)]
        public string introductionMessage;
        public AudioClip introAudio;

        [Header("2. Letter Sound")]
        [Tooltip("e.g. 'Letter A says \"Ahhh\".'")]
        [TextArea(2, 4)]
        public string letterSoundMessage;
        public AudioClip letterSoundAudio;

        [Header("3. Braille Dot Instruction")]
        [Tooltip("e.g. 'Letter A uses Dot 1.' Leave blank to auto-generate from the letter's pattern.")]
        [TextArea(2, 4)]
        public string brailleInstructionMessage;
        public AudioClip brailleInstructionAudio;

        [Header("4. Prompt")]
        [Tooltip("e.g. 'Now it's your turn. Can you type Letter A?'")]
        [TextArea(2, 4)]
        public string promptMessage;
        public AudioClip promptAudio;

        [Header("Feedback")]
        [TextArea(2, 4)]
        public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;
        public AudioClip wrongAudio;

        [Header("Support After N Mistakes")]
        [Tooltip("e.g. 'Remember, Letter A uses Dot 1. Press Dot 1, then submit.' Leave blank to auto-generate.")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;

        public string GetCorrectPattern()
        {
            char upper = char.ToUpperInvariant(letter);
            return QuizController4.BrailleAlphabetPatterns.TryGetValue(upper, out string pattern)
                ? pattern
                : "000000";
        }
    }

    [Header("Quiz Hand-off")]
    [Tooltip("Assign the QuizController4 that should take over once Lesson Mode is complete and the learner chooses Next.")]
    public QuizController4 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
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

    [Header("Lesson Mode -> Quiz Mode Transition")]
    [TextArea(2, 5)]
    public string lessonCompleteMessage =
        "Great job! You've practiced the whole alphabet. Press repeat to practice again, or press next to begin the quiz.";
    public AudioClip lessonCompleteAudio;

    [Header("Lesson Pages (Intro)")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Lesson Mode - Guided Practice A-Z (no scoring)")]
    [Tooltip("One entry per letter. Use the context menu 'Auto-Fill Lesson Letters A-Z' on this component to generate all 26 entries in order.")]
    public List<LessonLetter> lessonLetters = new List<LessonLetter>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [Tooltip("How long to wait after a line if no audio clip is assigned for it.")]
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    [ContextMenu("Auto-Fill Lesson Letters A-Z")]
    private void AutoFillLessonLetters()
    {
        lessonLetters.Clear();
        for (char c = 'A'; c <= 'Z'; c++)
        {
            lessonLetters.Add(new LessonLetter { letter = c });
        }
    }

    private bool lessonPhaseActive = true;
    private int currentLessonIndex = -1;
    private int currentMistakeCount = 0;

    private bool letterActive = false;
    private bool waitingForChoiceAnswer = false;
    private bool waitingForQuizTransition = false;
    private bool canAcceptQuizChoice = false;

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

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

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
            Debug.Log("LessonController4WithBack started.");

        lessonPhaseActive = true;
        RunFlow(BeginSceneFlow());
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
            Debug.Log($"[LessonController4WithBack] {stopLessonPromptMessage}");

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
        waitingForChoiceAnswer = false;
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;
        letterActive = false;
        lessonPhaseActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController4WithBack] Confirmed stop lesson - going to Game Menu.");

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
            Debug.Log("[LessonController4WithBack] Cancelled stop - staying on lesson and continuing audio.");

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

    private IEnumerator BeginSceneFlow()
    {
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;

        yield return PlayLessonPages();
    }

    private IEnumerator PlayLessonPages()
    {
        foreach (LessonPage page in lessonPages)
        {
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return PlayVoiceLine(page.lessonText, page.lessonAudio, noAudioFallbackDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLetterLesson(0);
    }

    private void StartLetterLesson(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= lessonLetters.Count)
        {
            RunFlow(CompleteLessonMode());
            return;
        }

        currentLessonIndex = index;
        currentMistakeCount = 0;
        letterActive = true;
        waitingForChoiceAnswer = false;
        waitingForQuizTransition = false;

        if (logDebug)
            Debug.Log($"[Lesson] Starting letter {index}: {lessonLetters[index].letter}");

        RunFlow(TeachAndAskLessonLetter(lessonLetters[index]));
    }

    private IEnumerator CompleteLessonMode()
    {
        letterActive = false;

        yield return PlayVoiceLine(lessonCompleteMessage, lessonCompleteAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(0.5f);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForQuizTransition = true;
        canAcceptQuizChoice = true;
    }

    private IEnumerator TeachAndAskLessonLetter(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string intro = !string.IsNullOrWhiteSpace(letter.introductionMessage)
            ? letter.introductionMessage
            : $"This is Letter {upper}.";

        yield return PlayVoiceLine(intro, letter.introAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        string soundMessage = !string.IsNullOrWhiteSpace(letter.letterSoundMessage)
            ? letter.letterSoundMessage
            : $"Letter {upper} makes its own sound.";

        yield return PlayVoiceLine(soundMessage, letter.letterSoundAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        string brailleMessage = !string.IsNullOrWhiteSpace(letter.brailleInstructionMessage)
            ? letter.brailleInstructionMessage
            : $"Letter {upper} uses {QuizController4.DescribeDots(letter.GetCorrectPattern())}.";

        yield return PlayVoiceLine(brailleMessage, letter.brailleInstructionAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        string prompt = !string.IsNullOrWhiteSpace(letter.promptMessage)
            ? letter.promptMessage
            : $"Now it's your turn. Can you type Letter {upper}?";

        yield return PlayVoiceLine(prompt, letter.promptAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForChoiceAnswer = true;
    }

    private void HandleLessonAnswer(string pattern)
    {
        if (!waitingForChoiceAnswer || returningToMenu || waitingForStopConfirmation) return;

        LessonLetter letter = lessonLetters[currentLessonIndex];
        waitingForChoiceAnswer = false;

        if (pattern == letter.GetCorrectPattern())
        {
            currentMistakeCount = 0;
            letterActive = false;

            RunFlow(HandleLessonCorrectAnswer(letter));
        }
        else
        {
            currentMistakeCount++;

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleLessonSupportThenRetry(letter));
            else
                RunFlow(HandleLessonWrongAnswer(letter));
        }
    }

    private IEnumerator HandleLessonCorrectAnswer(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string message = !string.IsNullOrWhiteSpace(letter.successMessage)
            ? letter.successMessage
            : $"Excellent! That is Letter {upper}.";

        AudioClip clip = letter.successAudio != null ? letter.successAudio : genericCorrectAudio;

        yield return PlayVoiceLine(message, clip, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLetterLesson(currentLessonIndex + 1);
    }

    private IEnumerator HandleLessonWrongAnswer(LessonLetter letter)
    {
        string message = !string.IsNullOrWhiteSpace(letter.wrongMessage)
            ? letter.wrongMessage
            : "That's not correct. Try again.";

        AudioClip clip = letter.wrongAudio != null ? letter.wrongAudio : genericTryAgainAudio;

        yield return PlayVoiceLine(message, clip, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForChoiceAnswer = true;
    }

    private IEnumerator HandleLessonSupportThenRetry(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string message = !string.IsNullOrWhiteSpace(letter.supportMessage)
            ? letter.supportMessage
            : $"Remember, Letter {upper} uses {QuizController4.DescribeDots(letter.GetCorrectPattern())}. Press the dot(s), then submit.";

        yield return PlayVoiceLine(message, letter.supportAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        waitingForChoiceAnswer = true;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!lessonPhaseActive || returningToMenu || waitingForStopConfirmation) return;
        if (!letterActive || waitingForQuizTransition) return;
        if (!waitingForChoiceAnswer) return;

        HandleLessonAnswer(submittedPattern);
    }

    private void HandleRepeat()
    {
        if (!lessonPhaseActive || returningToMenu || waitingForStopConfirmation) return;

        if (waitingForQuizTransition && canAcceptQuizChoice)
        {
            waitingForQuizTransition = false;
            canAcceptQuizChoice = false;
            StartLetterLesson(0);
            return;
        }

        if (!letterActive) return;
        if (currentLessonIndex < 0 || currentLessonIndex >= lessonLetters.Count) return;

        LessonLetter letter = lessonLetters[currentLessonIndex];

        letterActive = true;
        waitingForChoiceAnswer = false;
        currentMistakeCount = 0;

        RunFlow(TeachAndAskLessonLetter(letter));
    }

    private void HandleNext()
    {
        if (!lessonPhaseActive || returningToMenu || waitingForStopConfirmation) return;
        if (!(waitingForQuizTransition && canAcceptQuizChoice)) return;

        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;
        lessonPhaseActive = false;

        if (quizController != null)
            quizController.StartQuiz();
        else
            Debug.LogWarning("[LessonController4WithBack] No QuizController4 assigned - cannot start the quiz.");
    }

    private IEnumerator PlayVoiceLine(string debugMessage, AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Lesson VO] {debugMessage}");

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
            {
                yield return null;
            }
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}