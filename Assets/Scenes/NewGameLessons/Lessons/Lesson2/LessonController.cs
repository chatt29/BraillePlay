
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Handles the lesson / practice portion of the scene.
///
/// Flow:
///   1. Play each lesson page's audio in order.
///   2. Ask whether to repeat the lesson pages or move on.
///   3. Play welcome + Let's Learn audio.
///   4. Hand off control to QuizController.
///
/// Skip functionality:
///   - Press Space twice quickly to request skipping.
///   - Next confirms skipping.
///   - Repeat replays the skip prompt.
///   - Backspace/Delete cancels skipping.
///   - Cancellation resumes the interrupted lesson.
///   - Skip is available during lesson pages, lesson choice,
///     welcome audio, and Let's Learn audio.
///   - Skip is disabled once the quiz starts.
/// </summary>
public class LessonController : MonoBehaviour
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

    // -------------------------------------------------------------------------
    // Inspector Fields
    // -------------------------------------------------------------------------

    [Header("Quiz Link")]
    [Tooltip("Assign the QuizController that should take over once the lesson is finished.")]
    public QuizController quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;

    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;

    [FormerlySerializedAs("lessonChoiceAudio")]
    public AudioClip repeatLessonAudio;

    // -------------------------------------------------------------------------
    // Skip Lesson
    // -------------------------------------------------------------------------

    [Header("Skip Lesson")]
    [Tooltip("Played after a double key press to ask whether the learner wants to skip.")]
    public AudioClip skipPromptAudio;

    [Tooltip("Optional audio played when the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Key that must be pressed twice quickly to trigger skip confirmation.")]
    public KeyCode skipKey = KeyCode.Space;

    [Tooltip("Maximum time allowed between the two key presses.")]
    public float doublePressWindow = 0.4f;

    // -------------------------------------------------------------------------
    // Lesson Pages
    // -------------------------------------------------------------------------

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    // -------------------------------------------------------------------------
    // Timing
    // -------------------------------------------------------------------------

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    [FormerlySerializedAs("noAudioTextDelay")]
    public float noAudioFallbackDelay = 2f;

    // -------------------------------------------------------------------------
    // Debug
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Private State
    // -------------------------------------------------------------------------

    private bool waitingForLessonChoice = false;

    private Coroutine flowRoutine;

    private int currentPageIndex = 0;

    // Becomes true after the quiz begins.
    private bool lessonPagesDone = false;

    // True while welcomeAudio and letsLearnAudio are playing.
    private bool playingQuizIntroduction = false;

    // -------------------------------------------------------------------------
    // Skip State
    // -------------------------------------------------------------------------

    private bool waitingForSkipConfirm = false;

    private bool wasWaitingForLessonChoice = false;

    private bool wasPlayingQuizIntroduction = false;

    private float lastSkipKeyTime = -10f;

    // Prevents duplicate key events in the same frame.
    private int lastSkipKeyFrame = -1;

    // -------------------------------------------------------------------------
    // Unity Events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("[LessonController] Started.");

        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        // Backspace/Delete cancels an active skip confirmation.
        if (waitingForSkipConfirm)
        {
            if (Input.GetKeyDown(KeyCode.Backspace) ||
                Input.GetKeyDown(KeyCode.Delete))
            {
                CancelSkip();
            }

            return;
        }

        // Do not allow skipping after the quiz has started.
        if (lessonPagesDone)
            return;

        if (!Input.GetKeyDown(skipKey))
            return;

        // Prevent two Space inputs in the same frame from counting as a double press.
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
        waitingForLessonChoice = false;
        playingQuizIntroduction = false;

        yield return PlayLessonPages();

        yield return PlayWelcomeAndLetsLearn();

        StartQuiz();
    }

    // -------------------------------------------------------------------------
    // Lesson Pages
    // -------------------------------------------------------------------------

    private IEnumerator PlayLessonPages(int startIndex = 0)
    {
        playingQuizIntroduction = false;

        for (int i = startIndex; i < lessonPages.Count; i++)
        {
            currentPageIndex = i;

            LessonPage page = lessonPages[i];

            if (logDebug)
            {
                Debug.Log(
                    $"[LessonController] Playing lesson page {i + 1} of {lessonPages.Count}: {page.title}"
                );
            }

            yield return PlayVoiceClip(
                page.lessonAudio,
                noAudioFallbackDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        yield return AskLessonChoice();
    }

    private IEnumerator AskLessonChoice()
    {
        waitingForLessonChoice = true;

        if (logDebug)
            Debug.Log("[LessonController] Waiting for Repeat or Next.");

        yield return PlayVoiceClip(
            repeatLessonAudio,
            noAudioFallbackDelay
        );

        while (waitingForLessonChoice)
            yield return null;
    }

    // -------------------------------------------------------------------------
    // Welcome and Let's Learn
    // -------------------------------------------------------------------------

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        playingQuizIntroduction = true;

        waitingForLessonChoice = false;

        if (logDebug)
            Debug.Log("[LessonController] Playing welcome audio.");

        yield return PlayVoiceClip(
            welcomeAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        if (logDebug)
            Debug.Log("[LessonController] Playing Let's Learn audio.");

        yield return PlayVoiceClip(
            letsLearnAudio,
            noAudioFallbackDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        playingQuizIntroduction = false;
    }

    private IEnumerator StartQuizAfterLesson()
    {
        yield return PlayWelcomeAndLetsLearn();

        StartQuiz();
    }

    // -------------------------------------------------------------------------
    // Start Quiz
    // -------------------------------------------------------------------------

    private void StartQuiz()
    {
        if (quizController == null)
        {
            Debug.LogWarning(
                "[LessonController] No QuizController assigned. Cannot start the quiz."
            );

            return;
        }

        // Disable skip before handing control to the quiz.
        lessonPagesDone = true;
        playingQuizIntroduction = false;
        waitingForLessonChoice = false;
        waitingForSkipConfirm = false;

        if (logDebug)
            Debug.Log("[LessonController] Starting quiz.");

        quizController.StartQuiz(0);
    }

    // -------------------------------------------------------------------------
    // Skip Lesson
    // -------------------------------------------------------------------------

    private void RequestSkip()
    {
        if (waitingForSkipConfirm || lessonPagesDone)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController] Skip requested. Asking for confirmation."
            );
        }

        // Save the current state before interrupting the lesson.
        wasWaitingForLessonChoice = waitingForLessonChoice;
        wasPlayingQuizIntroduction = playingQuizIntroduction;

        waitingForSkipConfirm = true;

        // Stop waiting for the lesson choice while confirmation is active.
        waitingForLessonChoice = false;

        RunFlow(PlaySkipPrompt());
    }

    private IEnumerator PlaySkipPrompt()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        yield return PlayVoiceClip(
            skipPromptAudio,
            noAudioFallbackDelay
        );
    }

    /// <summary>
    /// Next/Yes confirms skipping.
    /// The welcome and Let's Learn audio play before the quiz starts.
    /// </summary>
    private void ConfirmSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController] Skip confirmed. Proceeding to quiz introduction."
            );
        }

        waitingForSkipConfirm = false;
        waitingForLessonChoice = false;

        StopFlow();

        // Continue with the quiz introduction before handing off to the quiz.
        RunFlow(StartQuizAfterLesson());
    }

    /// <summary>
    /// Repeat replays the skip confirmation prompt.
    /// </summary>
    private void ReplaySkipPrompt()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
            Debug.Log("[LessonController] Replaying skip confirmation prompt.");

        RunFlow(PlaySkipPrompt());
    }

    /// <summary>
    /// Backspace/Delete cancels skipping and resumes the interrupted lesson.
    /// </summary>
    private void CancelSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController] Skip cancelled. Resuming interrupted lesson."
            );
        }

        waitingForSkipConfirm = false;

        StopFlow();

        RunFlow(ResumeAfterSkipCancelled());
    }

    private IEnumerator ResumeAfterSkipCancelled()
    {
        // Play optional cancellation announcement.
        if (skipCancelledAudio != null)
        {
            yield return PlayVoiceClip(
                skipCancelledAudio,
                noAudioFallbackDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // Resume the flow that was interrupted.
        if (wasWaitingForLessonChoice)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController] Resuming the lesson choice prompt."
                );
            }

            yield return AskLessonChoice();
        }
        else if (wasPlayingQuizIntroduction)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController] Restarting welcome and Let's Learn audio."
                );
            }

            yield return PlayWelcomeAndLetsLearn();

            StartQuiz();
        }
        else
        {
            if (logDebug)
            {
                Debug.Log(
                    $"[LessonController] Resuming lesson pages from page {currentPageIndex + 1}."
                );
            }

            yield return PlayLessonPages(currentPageIndex);
        }
    }

    // -------------------------------------------------------------------------
    // Input Handling
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // 1. During skip confirmation, Repeat replays the skip prompt.
        if (waitingForSkipConfirm)
        {
            ReplaySkipPrompt();
            return;
        }

        // 2. Repeat during the lesson choice prompt restarts all lesson pages.
        if (waitingForLessonChoice)
        {
            if (logDebug)
                Debug.Log("[LessonController] Repeating lesson pages.");

            waitingForLessonChoice = false;

            currentPageIndex = 0;

            RunFlow(PlayLessonPages());

            return;
        }
    }

    private void HandleNext()
    {
        // 1. During skip confirmation, Next means Yes.
        if (waitingForSkipConfirm)
        {
            ConfirmSkip();
            return;
        }

        // 2. At the lesson choice prompt, Next begins the quiz introduction.
        if (waitingForLessonChoice)
        {
            if (logDebug)
                Debug.Log("[LessonController] Moving to quiz introduction.");

            waitingForLessonChoice = false;

            RunFlow(StartQuizAfterLesson());

            return;
        }
    }

    // -------------------------------------------------------------------------
    // Audio Helper
    // -------------------------------------------------------------------------

    /// <summary>
    /// Plays a single audio clip and waits for its length.
    /// If no clip is assigned, waits for the fallback duration.
    /// </summary>
    private IEnumerator PlayVoiceClip(
        AudioClip clip,
        float fallbackWait
    )
    {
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
