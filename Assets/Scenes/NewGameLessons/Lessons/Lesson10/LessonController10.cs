
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// LESSON / PRACTICE portion of the scene (audio-only).
///
<<<<<<< HEAD
/// Owns: intro pages -> welcome -> "let's learn" -> for each lesson:
///       prompt audio -> story lines.
///
/// Hands off to QuizController10 once a lesson's story is done,
/// and starts the next lesson when the quiz reports that lesson is complete.
///
/// Communication:
///   Lesson -> Quiz : quizController.StartLessonQuiz(index)
///                    quizController.BeginFinalResults()
///                    quizController.PlayRepeatQuestionConfirmPrompt()
///   Quiz -> Lesson : LessonQuizCompleted, StoryReplayRequested,
///                    StoryReplayCancelled, RestartRequested (C# events)
///
/// Skip Lesson:
///   Press Space twice quickly -> "Do you want to skip the lesson?"
///     Next                 -> Yes, skip to the quiz
///     Backspace / Back     -> No, continue the lesson
///     Repeat               -> Replay the skip question
=======
/// Flow:
/// Intro pages -> Welcome -> Let's Learn -> Lessons -> Quizzes.
///
/// Skip Lesson:
///   Space twice quickly -> Skip confirmation
///   Next               -> Confirm skip
///   Backspace / Back   -> Cancel skip
///   Repeat             -> Replay skip question
///
/// Skipping is available from the beginning of the scene,
/// including intro pages, welcome audio, and Let's Learn audio.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
///
/// All scoring belongs to QuizController10.
/// </summary>
public class LessonController10 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Data Classes
    // -------------------------------------------------------------------------

    [Serializable]
    public class IntroLessonPage
    {
        [TextArea(2, 4)]
        public string pageText;

        public AudioClip pageAudio;
    }

    [Serializable]
    public class StoryLine
    {
        [TextArea(2, 4)]
        public string storyText;

        public AudioClip storyAudio;
    }

    [Serializable]
    public class BrailleLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [Header("Intro (transcript + audio)")]
        [TextArea(2, 4)]
        public string promptMessage;

        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Header("1. Story Section")]
        public List<StoryLine> storyLines = new List<StoryLine>();
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("Quiz Controller (required)")]
    public QuizController10 quizController;

    [Header("Audio")]
    [Tooltip("Assign the SAME AudioSource that QuizController10 uses.")]
    public AudioSource voiceAudioSource;

    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;

    [Header("Intro Lesson")]
    public List<IntroLessonPage> introLessonPages =
        new List<IntroLessonPage>();

    public float delayBetweenIntroPages = 0.5f;

<<<<<<< HEAD
    [Header("Scene Transcripts (never displayed — debug log only)")]
=======
    [Header("Scene Transcripts (debug log only)")]
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4

    [TextArea(2, 5)]
    public string welcomeMessage = "Welcome to Braille Sounds Around!";

    [TextArea(2, 5)]
    public string letsLearnMessage = "Let's identify some sounds.";

    [Header("Lesson Flow")]
    public List<BrailleLesson> lessons = new List<BrailleLesson>();

    public float delayAfterVoice = 0.35f;

    [Tooltip("How long to pause when a step has no audio clip assigned.")]
    public float noAudioDelay = 2f;

    public float delayBetweenStoryLines = 0.5f;

    // -------------------------------------------------------------------------
    // Skip Lesson Settings
    // -------------------------------------------------------------------------

    [Header("Skip Lesson (press Space twice)")]

<<<<<<< HEAD
    [Tooltip("Enable or disable the double-Space skip shortcut.")]
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    public bool enableDoubleSpaceSkip = true;

    [Tooltip("Maximum seconds between two Space presses.")]
    public float doubleSpaceWindow = 0.4f;

    [TextArea(2, 4)]
    public string skipPromptMessage =
        "Do you want to skip the lesson? Press next to skip, or press back to continue the lesson.";

<<<<<<< HEAD
    [Tooltip("Recorded audio asking whether the learner wants to skip.")]
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    public AudioClip skipPromptAudio;

    [TextArea(2, 4)]
    public string skipCancelledMessage =
        "Okay, continuing the lesson.";

    [Tooltip("Optional audio played when the learner chooses No.")]
    public AudioClip skipCancelledAudio;

    [TextArea(2, 4)]
    public string skipConfirmedMessage =
        "Skipping the lesson. Starting the quiz.";

    [Tooltip("Optional audio played when the learner chooses Yes.")]
    public AudioClip skipConfirmedAudio;

    // -------------------------------------------------------------------------
    // Debug
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Private State
    // -------------------------------------------------------------------------

    private int currentLessonIndex = -1;

<<<<<<< HEAD
    // True while the lesson portion is active.
=======
    // True while the actual lesson is playing.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private bool lessonPhaseActive = false;

    // True from the beginning of the scene until the quiz handoff.
    // This allows skipping during intro pages and welcome audio.
    private bool sceneLessonFlowActive = false;

    private Coroutine flowRoutine;

<<<<<<< HEAD
    // Skip lesson state.
=======
    // Skip state.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private float lastSpaceTime = -10f;

    private bool awaitingSkipConfirmation = false;

<<<<<<< HEAD
    // Prevents the same input that opened the question from answering it.
    private int skipPromptFrame = -1;

=======
    // Prevents the input that opened the question from answering it.
    private int skipPromptFrame = -1;

    // Prevents another skip request while a confirmed skip is transitioning.
    private bool skipTransitioning = false;

>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    // -------------------------------------------------------------------------
    // Unity Events
    // -------------------------------------------------------------------------

    private void Awake()
    {
        if (voiceAudioSource == null)
            voiceAudioSource = GetComponent<AudioSource>();
    }

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
<<<<<<< HEAD

        // Backspace and Back both mean NO during skip confirmation.
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        BrailleMapping.OnDeleteOrNo += HandleNo;
        BrailleMapping.OnBack += HandleNo;

        if (quizController != null)
        {
            quizController.LessonQuizCompleted += HandleLessonQuizCompleted;
            quizController.StoryReplayRequested += HandleStoryReplayRequested;
            quizController.StoryReplayCancelled += HandleStoryReplayCancelled;
            quizController.RestartRequested += HandleQuizRestartRequested;
        }
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
<<<<<<< HEAD

=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        BrailleMapping.OnDeleteOrNo -= HandleNo;
        BrailleMapping.OnBack -= HandleNo;

        if (quizController != null)
        {
            quizController.LessonQuizCompleted -= HandleLessonQuizCompleted;
            quizController.StoryReplayRequested -= HandleStoryReplayRequested;
            quizController.StoryReplayCancelled -= HandleStoryReplayCancelled;
            quizController.RestartRequested -= HandleQuizRestartRequested;
        }

        StopFlow();
    }

    private void Start()
    {
        if (quizController == null)
        {
            Debug.LogError(
<<<<<<< HEAD
                "[LessonController10] No QuizController10 assigned - the lesson cannot hand off to the quiz."
=======
                "[LessonController10] No QuizController10 assigned."
            );

            return;
        }

        if (lessons == null || lessons.Count == 0)
        {
            Debug.LogError(
                "[LessonController10] No lessons assigned. " +
                "Please add at least one lesson in the Inspector."
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
            );

            return;
        }

        if (quizController.LessonQuizCount != lessons.Count)
        {
            Debug.LogWarning(
                $"[LessonController10] Lesson count ({lessons.Count}) does not match " +
<<<<<<< HEAD
                $"QuizController10 lesson quiz count ({quizController.LessonQuizCount}). " +
                "Quizzes are matched to lessons by list index."
=======
                $"QuizController10 lesson quiz count ({quizController.LessonQuizCount})."
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
            );
        }

        if (logDebug)
            Debug.Log("[LessonController10] Scene started.");

        // IMPORTANT:
        // Enable the skip shortcut immediately, even before the first
        // intro page or welcome audio begins.
        sceneLessonFlowActive = true;

        RunFlow(BeginSceneFlow());
    }

    // -------------------------------------------------------------------------
    // DOUBLE SPACE DETECTION
<<<<<<< HEAD
    // -------------------------------------------------------------------------

    private void Update()
    {
        if (!enableDoubleSpaceSkip)
            return;

        if (!lessonPhaseActive)
            return;

        if (awaitingSkipConfirmation)
            return;

        // Ignore Space while the final lesson results are being handled.
        if (currentLessonIndex < 0 || currentLessonIndex >= lessons.Count)
            return;

        if (!Input.GetKeyDown(KeyCode.Space))
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow)
        {
            lastSpaceTime = -10f;

            RequestSkipConfirmation();
        }
        else
        {
            lastSpaceTime = now;
        }
    }

    /// <summary>
    /// Opens the skip confirmation question after two Space presses.
    /// </summary>
    private void RequestSkipConfirmation()
    {
        if (!lessonPhaseActive || awaitingSkipConfirmation)
            return;

        if (currentLessonIndex < 0 || currentLessonIndex >= lessons.Count)
            return;

        awaitingSkipConfirmation = true;

        // Remember the frame so the same input cannot answer the question.
        skipPromptFrame = Time.frameCount;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController10] Space x2 - asking whether to skip the lesson."
            );
        }

        // Interrupt the current lesson audio and coroutine.
        StopVoice();
        RunFlow(AskSkipRoutine());
    }

    /// <summary>
    /// Plays the skip confirmation question.
    /// The learner can answer while the audio is playing.
    /// </summary>
    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(skipPromptMessage, skipPromptAudio);
    }

    // -------------------------------------------------------------------------
    // CONFIRM SKIP (NEXT = YES)
    // -------------------------------------------------------------------------

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
            Debug.Log("[LessonController10] Skip confirmed.");

        RunFlow(ConfirmSkipRoutine());
    }

    private IEnumerator ConfirmSkipRoutine()
    {
        StopVoice();

        if (skipConfirmedAudio != null)
        {
            yield return PlayVoice(
                skipConfirmedMessage,
                skipConfirmedAudio
            );
        }

        yield return new WaitForSeconds(delayAfterVoice);

        if (logDebug)
            Debug.Log("[LessonController10] Lesson skipped - going to the quiz.");

        lessonPhaseActive = false;

        // Start the quiz belonging to the current lesson.
        quizController.StartLessonQuiz(currentLessonIndex);
    }

    // -------------------------------------------------------------------------
    // CANCEL SKIP (BACKSPACE / BACK = NO)
    // -------------------------------------------------------------------------

    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
            Debug.Log("[LessonController10] Skip cancelled - continuing the lesson.");

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        StopVoice();

        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(
                skipCancelledMessage,
                skipCancelledAudio
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // Resume the current lesson from its beginning.
        // This ensures the learner does not miss any interrupted audio.
        if (currentLessonIndex >= 0 &&
            currentLessonIndex < lessons.Count)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController10] Resuming current lesson from the beginning."
                );
            }

            StartLesson(currentLessonIndex);
        }
    }

    // -------------------------------------------------------------------------
    // Coroutine Helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Stops the current flow coroutine and any audio it was playing.
    /// </summary>
=======
    // -------------------------------------------------------------------------

    private void Update()
    {
        if (!enableDoubleSpaceSkip)
            return;

        // Use sceneLessonFlowActive instead of lessonPhaseActive.
        // This allows Space twice during the intro and welcome audio.
        if (!sceneLessonFlowActive)
            return;

        if (awaitingSkipConfirmation || skipTransitioning)
            return;

        if (!Input.GetKeyDown(KeyCode.Space))
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow)
        {
            lastSpaceTime = -10f;

            RequestSkipConfirmation();
        }
        else
        {
            lastSpaceTime = now;
        }
    }

    /// <summary>
    /// Opens the skip confirmation after two Space presses.
    /// Works during intro pages, welcome audio, and lessons.
    /// </summary>
    private void RequestSkipConfirmation()
    {
        if (!sceneLessonFlowActive)
            return;

        if (awaitingSkipConfirmation || skipTransitioning)
            return;

        awaitingSkipConfirmation = true;

        skipPromptFrame = Time.frameCount;

        if (logDebug)
        {
            string location = currentLessonIndex < 0
                ? "scene introduction"
                : $"lesson {currentLessonIndex + 1}";

            Debug.Log(
                $"[LessonController10] Space x2 detected during {location}. " +
                "Opening skip confirmation."
            );
        }

        // Interrupt the current audio and coroutine.
        StopVoice();

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(skipPromptMessage, skipPromptAudio);
    }

    // -------------------------------------------------------------------------
    // CONFIRM SKIP (NEXT = YES)
    // -------------------------------------------------------------------------

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;
        skipTransitioning = true;

        if (logDebug)
            Debug.Log("[LessonController10] Skip confirmed.");

        RunFlow(ConfirmSkipRoutine());
    }

    private IEnumerator ConfirmSkipRoutine()
    {
        StopVoice();

        if (skipConfirmedAudio != null)
        {
            yield return PlayVoice(
                skipConfirmedMessage,
                skipConfirmedAudio
            );
        }

        yield return new WaitForSeconds(delayAfterVoice);

        // If the learner skips during the introduction,
        // begin with the first lesson's quiz.
        int targetLessonIndex = currentLessonIndex < 0
            ? 0
            : currentLessonIndex;

        if (targetLessonIndex >= lessons.Count)
        {
            Debug.LogError(
                "[LessonController10] Invalid lesson index when confirming skip."
            );

            skipTransitioning = false;
            yield break;
        }

        if (logDebug)
        {
            Debug.Log(
                $"[LessonController10] Skipping to quiz for lesson " +
                $"{targetLessonIndex + 1}."
            );
        }

        currentLessonIndex = targetLessonIndex;

        lessonPhaseActive = false;
        sceneLessonFlowActive = false;
        awaitingSkipConfirmation = false;
        skipTransitioning = false;

        // Start the quiz belonging to the selected lesson.
        quizController.StartLessonQuiz(currentLessonIndex);
    }

    // -------------------------------------------------------------------------
    // CANCEL SKIP (BACKSPACE / BACK = NO)
    // -------------------------------------------------------------------------

    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController10] Skip cancelled. " +
                "Continuing the interrupted flow."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        StopVoice();

        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(
                skipCancelledMessage,
                skipCancelledAudio
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // If the learner cancelled during the scene introduction,
        // restart the introduction from the beginning.
        if (currentLessonIndex < 0)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController10] Restarting scene introduction."
                );
            }

            sceneLessonFlowActive = true;
            lessonPhaseActive = false;

            yield return BeginSceneFlow();

            yield break;
        }

        // Otherwise, restart the current lesson from the beginning.
        if (currentLessonIndex >= 0 &&
            currentLessonIndex < lessons.Count)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController10] Resuming current lesson from the beginning."
                );
            }

            StartLesson(currentLessonIndex);
        }
    }

    // -------------------------------------------------------------------------
    // COROUTINE HELPERS
    // -------------------------------------------------------------------------

>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void StopFlow()
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        StopVoice();
    }

<<<<<<< HEAD
    /// <summary>
    /// Replaces whatever flow is running with a new one.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void RunFlow(IEnumerator routine)
    {
        StopFlow();
        flowRoutine = StartCoroutine(routine);
    }

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    // -------------------------------------------------------------------------
    // SCENE FLOW
    // -------------------------------------------------------------------------

    private IEnumerator BeginSceneFlow()
    {
        sceneLessonFlowActive = true;
        lessonPhaseActive = false;
        skipTransitioning = false;

        // Intro pages.
        yield return PlayIntroLessonPages();

        yield return new WaitForSeconds(delayAfterVoice);

        // Welcome message.
        yield return PlayVoice(welcomeMessage, welcomeAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        // Let's Learn message.
        yield return PlayVoice(letsLearnMessage, letsLearnAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        // Begin the first lesson.
        StartLesson(0);
    }

<<<<<<< HEAD
    /// <summary>
    /// Plays each intro page one at a time.
    /// Empty page slots are skipped.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private IEnumerator PlayIntroLessonPages()
    {
        if (introLessonPages == null)
            yield break;

        foreach (IntroLessonPage page in introLessonPages)
        {
            if (page == null)
                continue;

            if (string.IsNullOrWhiteSpace(page.pageText) &&
                page.pageAudio == null)
                continue;

            yield return PlayVoice(page.pageText, page.pageAudio);

            yield return new WaitForSeconds(delayBetweenIntroPages);
        }
    }

    // -------------------------------------------------------------------------
<<<<<<< HEAD
    // Start Lesson
=======
    // START LESSON
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    // -------------------------------------------------------------------------

    private void StartLesson(int index)
    {
        awaitingSkipConfirmation = false;
<<<<<<< HEAD
=======
        skipTransitioning = false;
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        lastSpaceTime = -10f;

        if (index < 0 || index >= lessons.Count)
        {
            // All lessons completed.
            lessonPhaseActive = false;
<<<<<<< HEAD
=======
            sceneLessonFlowActive = false;
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4

            StopFlow();

            quizController.BeginFinalResults();

            return;
        }

        currentLessonIndex = index;

        lessonPhaseActive = true;
        sceneLessonFlowActive = true;

        if (logDebug)
        {
            Debug.Log(
                $"[LessonController10] Starting lesson {currentLessonIndex}: " +
                $"{lessons[currentLessonIndex].displayLabel}"
            );
        }

        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex]));
    }

    // -------------------------------------------------------------------------
<<<<<<< HEAD
    // Lesson Sequence
    //
    // 1. Prompt Message (intro + instruction audio)
    // 2. Story Section — one line + audio at a time
    // 3. Hand off to QuizController10
=======
    // LESSON SEQUENCE
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    // -------------------------------------------------------------------------

    private IEnumerator PlayLessonFromBeginning(BrailleLesson lesson)
    {
<<<<<<< HEAD
        // Step 1: Prompt Message + audio.
=======
        // Step 1: Prompt.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        yield return PlayPrompt(lesson);

        yield return new WaitForSeconds(delayAfterVoice);

<<<<<<< HEAD
        // Step 2: Story Section.
=======
        // Step 2: Story.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        yield return PlayStory(lesson);

        yield return new WaitForSeconds(delayAfterVoice);

<<<<<<< HEAD
        // Step 3: Hand off to the quiz.
        lessonPhaseActive = false;
=======
        // Step 3: Hand off to quiz.
        lessonPhaseActive = false;
        sceneLessonFlowActive = false;
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4

        quizController.StartLessonQuiz(currentLessonIndex);
    }

<<<<<<< HEAD
    /// <summary>
    /// Prompt Message: intro audio followed by instruction audio.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private IEnumerator PlayPrompt(BrailleLesson lesson)
    {
        string transcript = !string.IsNullOrWhiteSpace(lesson.promptMessage)
            ? lesson.promptMessage
            : lesson.displayLabel;

        LogTranscript(transcript);

        yield return PlayClip(lesson.introAudio);

        yield return PlayClip(lesson.instructionAudio);
    }

<<<<<<< HEAD
    /// <summary>
    /// Plays each story line one at a time and waits for its audio to finish.
    /// Empty slots are skipped.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private IEnumerator PlayStory(BrailleLesson lesson)
    {
        if (lesson.storyLines == null)
            yield break;

        foreach (StoryLine line in lesson.storyLines)
        {
            if (line == null)
                continue;

            if (string.IsNullOrWhiteSpace(line.storyText) &&
                line.storyAudio == null)
                continue;

            yield return PlayVoice(line.storyText, line.storyAudio);

            yield return new WaitForSeconds(delayBetweenStoryLines);
        }
    }

    // -------------------------------------------------------------------------
<<<<<<< HEAD
    // Repeat Handling
    // -------------------------------------------------------------------------

    /// <summary>
    /// Repeat during skip confirmation replays the question.
    /// Repeat during the lesson replays the current story.
    /// </summary>
    private void HandleRepeat()
    {
        // If the skip question is open, Repeat asks the question again.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
                Debug.Log("[LessonController10] Repeating skip confirmation question.");
=======
    // REPEAT HANDLING
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // Repeat during skip confirmation replays the question.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController10] Repeating skip confirmation question."
                );
            }
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4

            RunFlow(AskSkipRoutine());

            return;
        }

<<<<<<< HEAD
=======
        if (skipTransitioning)
            return;

>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        if (!lessonPhaseActive)
            return;

        if (currentLessonIndex < 0 ||
            currentLessonIndex >= lessons.Count)
            return;

<<<<<<< HEAD
        // Repeat during the lesson replays the story,
        // then continues to the quiz as before.
=======
        // Repeat during the lesson replays the story.
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
        RunFlow(
            ReplayStoryThenStartQuiz(lessons[currentLessonIndex])
        );
    }

    private IEnumerator ReplayStoryThenStartQuiz(BrailleLesson lesson)
    {
        yield return PlayStory(lesson);

        yield return new WaitForSeconds(delayAfterVoice);

        lessonPhaseActive = false;
<<<<<<< HEAD
=======
        sceneLessonFlowActive = false;
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4

        quizController.StartLessonQuiz(currentLessonIndex);
    }

    // -------------------------------------------------------------------------
<<<<<<< HEAD
    // Input Handlers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Next = YES when the skip confirmation question is open.
    /// </summary>
    private void HandleNext()
    {
        if (!lessonPhaseActive)
            return;

        if (!awaitingSkipConfirmation)
            return;

        // Prevent the same input that opened the question from confirming it.
        if (Time.frameCount == skipPromptFrame)
            return;

        ConfirmSkip();
    }

    /// <summary>
    /// Backspace / Back = NO when the skip confirmation question is open.
    /// </summary>
    private void HandleNo()
    {
        if (!lessonPhaseActive)
            return;

        if (!awaitingSkipConfirmation)
            return;

        // Prevent the same input that opened the question from cancelling it.
        if (Time.frameCount == skipPromptFrame)
            return;

        CancelSkip();
    }

    // -------------------------------------------------------------------------
    // Quiz -> Lesson Event Handlers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Every question of a lesson was answered correctly.
    /// Start the next lesson.
    /// </summary>
=======
    // INPUT HANDLERS
    // -------------------------------------------------------------------------

    /// <summary>
    /// Next = YES during skip confirmation.
    /// </summary>
    private void HandleNext()
    {
        if (!sceneLessonFlowActive)
            return;

        if (!awaitingSkipConfirmation)
            return;

        // Prevent the same input frame from answering the question.
        if (Time.frameCount == skipPromptFrame)
            return;

        ConfirmSkip();
    }

    /// <summary>
    /// Backspace / Back = NO during skip confirmation.
    /// </summary>
    private void HandleNo()
    {
        if (!sceneLessonFlowActive)
            return;

        if (!awaitingSkipConfirmation)
            return;

        // Prevent the same input frame from cancelling the question.
        if (Time.frameCount == skipPromptFrame)
            return;

        CancelSkip();
    }

    // -------------------------------------------------------------------------
    // QUIZ -> LESSON EVENT HANDLERS
    // -------------------------------------------------------------------------

>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void HandleLessonQuizCompleted(int lessonIndex)
    {
        StartLesson(lessonIndex + 1);
    }

<<<<<<< HEAD
    /// <summary>
    /// The player pressed Repeat during the quiz.
    /// Replay the requested story, then ask the quiz to play its
    /// "Press Next to continue" confirmation.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void HandleStoryReplayRequested(int lessonIndex)
    {
        if (lessonIndex < 0 || lessonIndex >= lessons.Count)
        {
            quizController.PlayRepeatQuestionConfirmPrompt();
            return;
        }

        RunFlow(ReplayStoryForQuiz(lessons[lessonIndex]));
    }

    private IEnumerator ReplayStoryForQuiz(BrailleLesson lesson)
    {
        yield return PlayStory(lesson);

        yield return new WaitForSeconds(delayAfterVoice);

        quizController.PlayRepeatQuestionConfirmPrompt();
    }

<<<<<<< HEAD
    /// <summary>
    /// The player pressed Next while the story replay was playing.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void HandleStoryReplayCancelled()
    {
        StopFlow();
    }

<<<<<<< HEAD
    /// <summary>
    /// The player chose to restart the whole lesson sequence.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private void HandleQuizRestartRequested()
    {
        StartLesson(0);
    }

    // -------------------------------------------------------------------------
<<<<<<< HEAD
    // Audio Helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Plays a clip and waits for it to finish.
    /// Skips silently if there is no clip.
    /// </summary>
=======
    // AUDIO HELPERS
    // -------------------------------------------------------------------------

>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private IEnumerator PlayClip(AudioClip clip)
    {
        if (clip == null || voiceAudioSource == null)
            yield break;

        voiceAudioSource.Stop();

        voiceAudioSource.clip = clip;

        voiceAudioSource.Play();

        yield return new WaitForSeconds(clip.length);
    }

<<<<<<< HEAD
    /// <summary>
    /// Plays a clip and waits for it to finish.
    /// If no clip is assigned, waits noAudioDelay instead.
    /// The transcript is only logged, never displayed.
    /// </summary>
=======
>>>>>>> ab94183a4ed45dbddd021b5f006e1379e84bd3f4
    private IEnumerator PlayVoice(string transcript, AudioClip clip)
    {
        LogTranscript(transcript);

        if (clip != null && voiceAudioSource != null)
        {
            yield return PlayClip(clip);
        }
        else
        {
            yield return new WaitForSeconds(noAudioDelay);
        }
    }

    private void LogTranscript(string transcript)
    {
        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
        {
            Debug.Log($"[LessonController10] {transcript}");
        }
    }
}
