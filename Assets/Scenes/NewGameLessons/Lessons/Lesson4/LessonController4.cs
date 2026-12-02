
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// LessonController4
///
/// Skip behavior:
///   - Press Space twice quickly to open skip confirmation.
///   - Next/Yes confirms skipping.
///   - The Lesson Repeat Audio plays before the quiz starts.
///   - Repeat replays the skip question.
///   - Backspace/Delete cancels and resumes the interrupted lesson.
/// </summary>
public class LessonController4 : MonoBehaviour
{
    [Serializable]
    public class LessonPage
    {
        [TextArea(5, 10)]
        [Tooltip("Optional reference text for designers/testers.")]
        public string lessonText;

        [Header("Audio")]
        public AudioClip lessonAudio;
    }

    // -------------------------------------------------------------------------
    // Lesson Letter Data
    // -------------------------------------------------------------------------

    [Serializable]
    public class LessonLetter
    {
        [Header("Identity")]
        [Tooltip("The letter this entry teaches (A-Z).")]
        public char letter = 'A';

        [Header("1. Introduction")]
        [TextArea(2, 4)]
        public string introductionMessage;
        public AudioClip introAudio;

        [Header("2. Letter Sound")]
        [TextArea(2, 4)]
        public string letterSoundMessage;
        public AudioClip letterSoundAudio;

        [Header("3. Braille Dot Instruction")]
        [TextArea(2, 4)]
        public string brailleInstructionMessage;
        public AudioClip brailleInstructionAudio;

        [Header("4. Prompt")]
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
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;

        /// <summary>
        /// Gets the correct 6-dot Braille pattern from QuizController4.
        /// </summary>
        public string GetCorrectPattern()
        {
            char upper = char.ToUpperInvariant(letter);

            return QuizController4.BrailleAlphabetPatterns.TryGetValue(
                upper,
                out string pattern
            ) ? pattern : "000000";
        }
    }

    private enum LessonStage
    {
        IntroPages,
        LetterPractice,
        Complete
    }

    // -------------------------------------------------------------------------
    // Quiz Hand-off
    // -------------------------------------------------------------------------

    [Header("Quiz Hand-off")]
    [Tooltip("Assign the QuizController4 that takes over after the lesson.")]
    public QuizController4 quizController;

    // -------------------------------------------------------------------------
    // Audio
    // -------------------------------------------------------------------------

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Lesson Mode -> Quiz Mode Transition")]
    [TextArea(2, 5)]
    public string lessonCompleteMessage =
        "Great job! You've practiced the whole alphabet. Press repeat to practice again, or press next to begin the quiz.";

    public AudioClip lessonCompleteAudio;

    // -------------------------------------------------------------------------
    // Skip Lesson
    // -------------------------------------------------------------------------

    [Header("Skip Lesson")]
    [TextArea(2, 4)]
    public string skipPromptMessage =
        "Do you want to skip the lesson? Press next for yes, or repeat for no.";

    [Tooltip("Played after a double Space press.")]
    public AudioClip skipPromptAudio;

    [Tooltip("Played after the learner cancels the skip.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Played after the learner confirms skipping, before the quiz starts.")]
    public AudioClip lessonRepeatAudio;

    [Tooltip("Key that must be pressed twice quickly to trigger skip confirmation.")]
    public KeyCode skipKey = KeyCode.Space;

    [Tooltip("Maximum time allowed between the two key presses.")]
    public float doublePressWindow = 0.4f;

    // -------------------------------------------------------------------------
    // Lesson Flow
    // -------------------------------------------------------------------------

    [Header("Lesson Pages (Intro)")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Lesson Mode - Guided Practice A-Z (no scoring)")]
    [Tooltip("Use the component context menu 'Auto-Fill Lesson Letters A-Z' to generate all 26 entries.")]
    public List<LessonLetter> lessonLetters = new List<LessonLetter>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    [Tooltip("How long to wait after a line if no audio clip is assigned.")]
    public float noAudioFallbackDelay = 2f;

    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Editor Utility
    // -------------------------------------------------------------------------

    [ContextMenu("Auto-Fill Lesson Letters A-Z")]
    private void AutoFillLessonLetters()
    {
        lessonLetters.Clear();

        for (char c = 'A'; c <= 'Z'; c++)
        {
            lessonLetters.Add(new LessonLetter { letter = c });
        }
    }

    // -------------------------------------------------------------------------
    // Private State
    // -------------------------------------------------------------------------

    private bool lessonPhaseActive = true;

    private LessonStage stage = LessonStage.IntroPages;
    private int currentPageIndex = 0;

    private int currentLessonIndex = -1;
    private int currentMistakeCount = 0;

    private bool letterActive = false;
    private bool waitingForChoiceAnswer = false;
    private bool waitingForQuizTransition = false;
    private bool canAcceptQuizChoice = false;

    // Skip state
    private bool waitingForSkipConfirm = false;
    private float lastSkipKeyTime = -10f;
    private int lastSkipKeyFrame = -1;

    // State saved when skip confirmation opens.
    private bool wasLetterActiveBeforeSkip = false;
    private bool wasWaitingForAnswerBeforeSkip = false;

    private Coroutine flowRoutine;

    // -------------------------------------------------------------------------
    // Unity Events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("LessonController4 started.");

        lessonPhaseActive = true;
        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        if (!lessonPhaseActive)
            return;

        // Backspace/Delete cancels a pending skip confirmation.
        if (waitingForSkipConfirm)
        {
            if (Input.GetKeyDown(KeyCode.Backspace) ||
                Input.GetKeyDown(KeyCode.Delete))
            {
                CancelSkip();
            }

            return;
        }

        if (!Input.GetKeyDown(skipKey))
            return;

        // Prevent two key events in the same frame from counting as a double press.
        if (lastSkipKeyFrame == Time.frameCount)
            return;

        lastSkipKeyFrame = Time.frameCount;

        float now = Time.unscaledTime;

        if (now - lastSkipKeyTime <= doublePressWindow)
        {
            lastSkipKeyTime = -10f;
            RequestSkip();
        }
        else
        {
            lastSkipKeyTime = now;
        }
    }

    // -------------------------------------------------------------------------
    // Coroutine Helper
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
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

    // -------------------------------------------------------------------------
    // Scene Flow
    // -------------------------------------------------------------------------

    private IEnumerator BeginSceneFlow()
    {
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;

        yield return PlayLessonPages();
    }

    private IEnumerator PlayLessonPages(int startIndex = 0)
    {
        stage = LessonStage.IntroPages;

        for (int i = startIndex; i < lessonPages.Count; i++)
        {
            currentPageIndex = i;

            LessonPage page = lessonPages[i];

            yield return PlayVoiceLine(
                page.lessonText,
                page.lessonAudio,
                noAudioFallbackDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        StartLetterLesson(0);
    }

    private void StartLetterLesson(int index)
    {
        if (index < 0 || index >= lessonLetters.Count)
        {
            RunFlow(CompleteLessonMode());
            return;
        }

        stage = LessonStage.LetterPractice;
        currentLessonIndex = index;
        currentMistakeCount = 0;

        letterActive = true;
        waitingForChoiceAnswer = false;
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;

        if (logDebug)
        {
            Debug.Log(
                $"[Lesson] Starting letter {index}: {lessonLetters[index].letter}"
            );
        }

        RunFlow(TeachAndAskLessonLetter(lessonLetters[index]));
    }

    private IEnumerator CompleteLessonMode()
    {
        stage = LessonStage.Complete;
        letterActive = false;
        waitingForChoiceAnswer = false;

        yield return PlayVoiceLine(
            lessonCompleteMessage,
            lessonCompleteAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(0.5f);

        waitingForQuizTransition = true;
        canAcceptQuizChoice = true;
    }

    // -------------------------------------------------------------------------
    // Skip Lesson
    // -------------------------------------------------------------------------

    private void RequestSkip()
    {
        if (!lessonPhaseActive || waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController4] Skip requested. Waiting for confirmation."
            );
        }

        // Save the current lesson state so it can be resumed if skip is cancelled.
        wasLetterActiveBeforeSkip = letterActive;
        wasWaitingForAnswerBeforeSkip = waitingForChoiceAnswer;

        waitingForSkipConfirm = true;

        // Disable normal lesson and quiz-choice input while confirming.
        waitingForChoiceAnswer = false;
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;

        RunFlow(PlaySkipPrompt());
    }

    private IEnumerator PlaySkipPrompt()
    {
        yield return PlayVoiceLine(
            skipPromptMessage,
            skipPromptAudio,
            noAudioFallbackDelay
        );
    }

    /// <summary>
    /// Confirms skipping. The lesson repeat audio plays before the quiz starts.
    /// </summary>
    private void ConfirmSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController4] Skip confirmed. Playing lesson repeat audio before quiz."
            );
        }

        waitingForSkipConfirm = false;

        // Disable lesson input while the transition audio plays.
        lessonPhaseActive = false;
        letterActive = false;
        waitingForChoiceAnswer = false;
        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;

        StopFlow();

        // Play the transition audio, then start the quiz.
        RunFlow(PlayLessonRepeatThenStartQuiz());
    }

    private IEnumerator PlayLessonRepeatThenStartQuiz()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (lessonRepeatAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = lessonRepeatAudio;
            voiceAudioSource.Play();

            yield return new WaitForSeconds(lessonRepeatAudio.length);
        }
        else
        {
            if (logDebug)
            {
                Debug.LogWarning(
                    "[LessonController4] Lesson Repeat Audio or Voice Audio Source is missing. Proceeding to quiz."
                );
            }
        }

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (quizController != null)
        {
            if (logDebug)
                Debug.Log("[LessonController4] Lesson repeat audio finished. Starting quiz.");

            quizController.StartQuiz();
        }
        else
        {
            Debug.LogWarning(
                "[LessonController4] No QuizController4 assigned. Cannot start the quiz."
            );
        }

        flowRoutine = null;
    }

    private void ReplaySkipPrompt()
    {
        if (!waitingForSkipConfirm)
            return;

        RunFlow(PlaySkipPrompt());
    }

    private void CancelSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
            Debug.Log("[LessonController4] Skip cancelled. Resuming lesson.");

        waitingForSkipConfirm = false;

        RunFlow(ResumeAfterSkipCancelled());
    }

    private IEnumerator ResumeAfterSkipCancelled()
    {
        if (skipCancelledAudio != null)
        {
            yield return PlayVoiceLine(
                "Resuming the lesson.",
                skipCancelledAudio,
                noAudioFallbackDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        switch (stage)
        {
            case LessonStage.IntroPages:
                if (lessonPages.Count > 0)
                {
                    int resumePage = Mathf.Clamp(
                        currentPageIndex,
                        0,
                        lessonPages.Count - 1
                    );

                    yield return PlayLessonPages(resumePage);
                }
                else
                {
                    StartLetterLesson(0);
                }
                break;

            case LessonStage.LetterPractice:
                ResumeLetterPractice();
                break;

            case LessonStage.Complete:
                yield return CompleteLessonMode();
                break;
        }
    }

    private void ResumeLetterPractice()
    {
        if (currentLessonIndex < 0 ||
            currentLessonIndex >= lessonLetters.Count)
        {
            StartLetterLesson(0);
            return;
        }

        // If the learner was already waiting for an answer,
        // replay only the current letter's prompt.
        if (wasWaitingForAnswerBeforeSkip)
        {
            letterActive = true;
            waitingForChoiceAnswer = false;

            RunFlow(
                ReplayCurrentLetterPrompt(lessonLetters[currentLessonIndex])
            );

            return;
        }

        // If the learner was still hearing the teaching sequence,
        // replay the current letter's teaching sequence.
        if (wasLetterActiveBeforeSkip)
        {
            letterActive = true;
            waitingForChoiceAnswer = false;
            currentMistakeCount = 0;

            RunFlow(
                TeachAndAskLessonLetter(lessonLetters[currentLessonIndex])
            );

            return;
        }

        // The learner had already answered correctly and was transitioning
        // to the next letter.
        StartLetterLesson(currentLessonIndex + 1);
    }

    private IEnumerator ReplayCurrentLetterPrompt(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string prompt = !string.IsNullOrWhiteSpace(letter.promptMessage)
            ? letter.promptMessage
            : $"Now it's your turn. Can you type Letter {upper}?";

        yield return PlayVoiceLine(
            prompt,
            letter.promptAudio,
            noAudioFallbackDelay
        );

        waitingForChoiceAnswer = true;
    }

    // -------------------------------------------------------------------------
    // Lesson Mode Letter Sequence
    // -------------------------------------------------------------------------

    private IEnumerator TeachAndAskLessonLetter(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        // Step 1: Introduction
        string intro = !string.IsNullOrWhiteSpace(letter.introductionMessage)
            ? letter.introductionMessage
            : $"This is Letter {upper}.";

        yield return PlayVoiceLine(
            intro,
            letter.introAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Step 2: Letter Sound
        string soundMessage = !string.IsNullOrWhiteSpace(letter.letterSoundMessage)
            ? letter.letterSoundMessage
            : $"Letter {upper} makes its own sound.";

        yield return PlayVoiceLine(
            soundMessage,
            letter.letterSoundAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Step 3: Braille Dot Instruction
        string brailleMessage = !string.IsNullOrWhiteSpace(
            letter.brailleInstructionMessage
        )
            ? letter.brailleInstructionMessage
            : $"Letter {upper} uses {QuizController4.DescribeDots(letter.GetCorrectPattern())}.";

        yield return PlayVoiceLine(
            brailleMessage,
            letter.brailleInstructionAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Step 4: Prompt
        string prompt = !string.IsNullOrWhiteSpace(letter.promptMessage)
            ? letter.promptMessage
            : $"Now it's your turn. Can you type Letter {upper}?";

        yield return PlayVoiceLine(
            prompt,
            letter.promptAudio,
            noAudioFallbackDelay
        );

        // Step 5: Wait for the Braille answer.
        waitingForChoiceAnswer = true;
    }

    private void HandleLessonAnswer(string pattern)
    {
        if (!waitingForChoiceAnswer)
            return;

        if (currentLessonIndex < 0 ||
            currentLessonIndex >= lessonLetters.Count)
            return;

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
            {
                RunFlow(HandleLessonSupportThenRetry(letter));
            }
            else
            {
                RunFlow(HandleLessonWrongAnswer(letter));
            }
        }
    }

    private IEnumerator HandleLessonCorrectAnswer(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string message = !string.IsNullOrWhiteSpace(letter.successMessage)
            ? letter.successMessage
            : $"Excellent! That is Letter {upper}.";

        AudioClip clip = letter.successAudio != null
            ? letter.successAudio
            : genericCorrectAudio;

        yield return PlayVoiceLine(
            message,
            clip,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterCorrect);

        StartLetterLesson(currentLessonIndex + 1);
    }

    private IEnumerator HandleLessonWrongAnswer(LessonLetter letter)
    {
        string message = !string.IsNullOrWhiteSpace(letter.wrongMessage)
            ? letter.wrongMessage
            : "That's not correct. Try again.";

        AudioClip clip = letter.wrongAudio != null
            ? letter.wrongAudio
            : genericTryAgainAudio;

        yield return PlayVoiceLine(
            message,
            clip,
            noAudioFallbackDelay
        );

        waitingForChoiceAnswer = true;
    }

    private IEnumerator HandleLessonSupportThenRetry(LessonLetter letter)
    {
        char upper = char.ToUpperInvariant(letter.letter);

        string message = !string.IsNullOrWhiteSpace(letter.supportMessage)
            ? letter.supportMessage
            : $"Remember, Letter {upper} uses {QuizController4.DescribeDots(letter.GetCorrectPattern())}. Press the dot(s), then submit.";

        yield return PlayVoiceLine(
            message,
            letter.supportAudio,
            noAudioFallbackDelay
        );

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        waitingForChoiceAnswer = true;
    }

    // -------------------------------------------------------------------------
    // Input Handling
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!lessonPhaseActive)
            return;

        if (waitingForSkipConfirm)
            return;

        if (!letterActive || waitingForQuizTransition)
            return;

        if (!waitingForChoiceAnswer)
            return;

        HandleLessonAnswer(submittedPattern);
    }

    private void HandleRepeat()
    {
        if (!lessonPhaseActive)
            return;

        // Repeat during skip confirmation replays the skip question.
        if (waitingForSkipConfirm)
        {
            ReplaySkipPrompt();
            return;
        }

        // Repeat at the completion prompt restarts alphabet practice.
        if (waitingForQuizTransition && canAcceptQuizChoice)
        {
            waitingForQuizTransition = false;
            canAcceptQuizChoice = false;

            StartLetterLesson(0);
            return;
        }

        // Ignore Repeat while transitioning after a correct answer.
        if (!letterActive)
            return;

        if (currentLessonIndex < 0 ||
            currentLessonIndex >= lessonLetters.Count)
            return;

        LessonLetter letter = lessonLetters[currentLessonIndex];

        letterActive = true;
        waitingForChoiceAnswer = false;
        currentMistakeCount = 0;

        RunFlow(TeachAndAskLessonLetter(letter));
    }

    private void HandleNext()
    {
        if (!lessonPhaseActive)
            return;

        // Next during skip confirmation means Yes.
        if (waitingForSkipConfirm)
        {
            ConfirmSkip();
            return;
        }

        if (!(waitingForQuizTransition && canAcceptQuizChoice))
            return;

        waitingForQuizTransition = false;
        canAcceptQuizChoice = false;
        lessonPhaseActive = false;

        if (quizController != null)
        {
            quizController.StartQuiz();
        }
        else
        {
            Debug.LogWarning(
                "[LessonController4] No QuizController4 assigned. Cannot start the quiz."
            );
        }
    }

    // -------------------------------------------------------------------------
    // Voice Line Playback (audio-only)
    // -------------------------------------------------------------------------

    private IEnumerator PlayVoiceLine(
        string debugMessage,
        AudioClip clip,
        float fallbackWait
    )
    {
        if (logDebug && !string.IsNullOrEmpty(debugMessage))
        {
            Debug.Log($"[Lesson VO] {debugMessage}");
        }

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
