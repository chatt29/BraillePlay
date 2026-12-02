
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives the non-quiz teaching portion of the experience:
///   - Informational lesson pages.
///   - Welcome and Let's Learn audio before the instrument lessons.
///   - Per-instrument introduction and sound effect.
///   - Advancing between instruments after quiz completion.
///
/// All communication is audio-based.
///
/// Skip functionality:
///   - Double Space opens skip confirmation.
///   - Next confirms skipping.
///   - Repeat replays the skip prompt.
///   - Backspace/Delete cancels skipping.
///   - Skipping is available during lesson pages and quiz introduction audio.
///   - Skipping is disabled once the first instrument quiz begins.
/// </summary>
public class LessonController3 : MonoBehaviour
{
    // ---------------------------------------------------------------
    // Data
    // ---------------------------------------------------------------

    [Serializable]
    public class LessonPage
    {
        [Header("Display")]
        public string title;

        [TextArea(5, 10)]
        public string lessonText;

        [Header("Audio")]
        public AudioClip lessonAudio;
    }

    [Serializable]
    public class InstrumentLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [Header("Category Labels")]
        [TextArea(2, 4)]
        public string question1Category = "LOUD OR SOFT";

        [TextArea(2, 4)]
        public string question2Category = "HIGH OR LOW PITCH";

        [Header("Introduction")]
        [TextArea(2, 4)]
        public string introductionMessage;

        public AudioClip introductionAudio;

        [Header("Instrument Sound Effect")]
        public AudioClip instrumentSoundEffect;

        [Header("Question 1 - Loud or Soft")]
        public QuizController3.VolumeQuestion volumeQuestion =
            new QuizController3.VolumeQuestion();

        [Header("Question 2 - High Pitch or Low Pitch")]
        public QuizController3.PitchQuestion pitchQuestion =
            new QuizController3.PitchQuestion();
    }

    // ---------------------------------------------------------------
    // Inspector fields
    // ---------------------------------------------------------------

    [Header("Companion Script")]
    public QuizController3 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioSource sfxAudioSource;

    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip lessonChoiceAudio;

    // ---------------------------------------------------------------
    // Skip Lesson
    // ---------------------------------------------------------------

    [Header("Skip Lesson")]

    [Tooltip("Played after a double Space press to ask whether the learner wants to skip.")]
    public AudioClip skipPromptAudio;

    [Tooltip("Optional audio played after the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Key that must be pressed twice quickly to trigger skip confirmation.")]
    public KeyCode skipKey = KeyCode.Space;

    [Tooltip("Maximum time allowed between the two key presses.")]
    public float doublePressWindow = 0.4f;

    // ---------------------------------------------------------------
    // Scene Text
    // ---------------------------------------------------------------

    [Header("Scene Text")]
    [TextArea(2, 5)]
    public string welcomeMessage = "Welcome to Instrument Sounds!";

    [TextArea(2, 5)]
    public string letsLearnMessage = "Let's identify some sounds.";

    [TextArea(2, 5)]
    public string lessonChoiceMessage =
        "You have finished the lesson pages. Press repeat to repeat them or press next to begin the quiz.";

    // ---------------------------------------------------------------
    // Lesson Pages
    // ---------------------------------------------------------------

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    // ---------------------------------------------------------------
    // Lesson Flow
    // ---------------------------------------------------------------

    [Header("Lesson Flow")]
    public List<InstrumentLesson> lessons =
        new List<InstrumentLesson>();

    public float delayAfterVoice = 0.35f;
    public float noAudioTextDelay = 2f;

    // ---------------------------------------------------------------
    // Debug
    // ---------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // ---------------------------------------------------------------
    // Private State
    // ---------------------------------------------------------------

    private int currentLessonIndex = -1;

    private bool waitingForLessonChoice = false;

    private Coroutine flowRoutine;

    private int currentPageIndex = 0;

    // True only after the first instrument lesson begins.
    // Skip is allowed before this point.
    private bool lessonPagesDone = false;

    // True while welcomeAudio and letsLearnAudio are playing.
    private bool isPlayingQuizIntro = false;

    // ---------------------------------------------------------------
    // Skip State
    // ---------------------------------------------------------------

    private bool waitingForSkipConfirm = false;

    private bool wasWaitingForLessonChoice = false;

    private bool wasPlayingQuizIntroBeforeSkip = false;

    private float lastSkipKeyTime = -10f;

    // Prevents two key events in the same frame from counting as a double press.
    private int lastSkipKeyFrame = -1;

    // ---------------------------------------------------------------
    // Unity Events
    // ---------------------------------------------------------------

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
            Debug.Log("LessonController3 started.");

        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete +=
                HandleLessonQuestionsComplete;

            quizController.OnQuizRepeatRequested +=
                HandleQuizRepeatRequested;

            quizController.ResetQuizScore();
        }

        RunFlow(PlayLessonPages());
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

        // Do not allow skipping after the first instrument quiz begins.
        if (lessonPagesDone)
            return;

        if (!Input.GetKeyDown(skipKey))
            return;

        // Prevent multiple key events in the same frame.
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

    private void OnDestroy()
    {
        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete -=
                HandleLessonQuestionsComplete;

            quizController.OnQuizRepeatRequested -=
                HandleQuizRepeatRequested;
        }
    }

    // ---------------------------------------------------------------
    // Coroutine Helper
    // ---------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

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

    /// <summary>
    /// Plays a clip and waits for its duration.
    /// If no clip is assigned, waits for the fallback duration.
    /// </summary>
    private IEnumerator PlayClipAndWait(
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

    // ---------------------------------------------------------------
    // Lesson Pages Flow
    // ---------------------------------------------------------------

    private IEnumerator PlayLessonPages(int startIndex = 0)
    {
        isPlayingQuizIntro = false;

        for (int i = startIndex; i < lessonPages.Count; i++)
        {
            currentPageIndex = i;

            if (logDebug)
            {
                Debug.Log(
                    $"[LessonController3] Playing lesson page {i + 1} of {lessonPages.Count}."
                );
            }

            yield return PlayClipAndWait(
                lessonPages[i].lessonAudio,
                noAudioTextDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        yield return AskLessonChoice();
    }

    private IEnumerator AskLessonChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayClipAndWait(
            lessonChoiceAudio,
            noAudioTextDelay
        );

        while (waitingForLessonChoice)
            yield return null;
    }

    // ---------------------------------------------------------------
    // Welcome and Quiz Introduction
    // ---------------------------------------------------------------

    private IEnumerator StartQuizAfterLesson()
    {
        isPlayingQuizIntro = true;

        waitingForLessonChoice = false;

        if (logDebug)
            Debug.Log("[LessonController3] Playing quiz introduction.");

        // Welcome audio.
        yield return PlayClipAndWait(
            welcomeAudio,
            noAudioTextDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Let's Learn audio.
        yield return PlayClipAndWait(
            letsLearnAudio,
            noAudioTextDelay
        );

        yield return new WaitForSeconds(delayAfterVoice);

        isPlayingQuizIntro = false;

        // Start the first instrument lesson.
        StartLesson(0);
    }

    // ---------------------------------------------------------------
    // Skip Lesson
    // ---------------------------------------------------------------

    private void RequestSkip()
    {
        if (waitingForSkipConfirm || lessonPagesDone)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController3] Skip requested. Asking for confirmation."
            );
        }

        // Save the current state before interrupting the lesson.
        wasWaitingForLessonChoice = waitingForLessonChoice;

        wasPlayingQuizIntroBeforeSkip = isPlayingQuizIntro;

        waitingForSkipConfirm = true;

        waitingForLessonChoice = false;

        // Stop the current lesson audio and play the confirmation prompt.
        RunFlow(PlaySkipPrompt());
    }

    private IEnumerator PlaySkipPrompt()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        yield return PlayClipAndWait(
            skipPromptAudio,
            noAudioTextDelay
        );
    }

    /// <summary>
    /// Next/Yes confirms skipping.
    /// Plays the welcome and Let's Learn audio before starting the quiz.
    /// </summary>
    private void ConfirmSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController3] Skip confirmed. Proceeding to quiz introduction."
            );
        }

        waitingForSkipConfirm = false;

        waitingForLessonChoice = false;

        // The quiz introduction remains skippable until StartLesson begins.
        isPlayingQuizIntro = false;

        StopFlow();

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
            Debug.Log("[LessonController3] Replaying skip confirmation prompt.");

        RunFlow(PlaySkipPrompt());
    }

    /// <summary>
    /// Backspace/Delete cancels skipping and resumes the interrupted flow.
    /// </summary>
    private void CancelSkip()
    {
        if (!waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController3] Skip cancelled. Resuming interrupted lesson."
            );
        }

        waitingForSkipConfirm = false;

        StopFlow();

        RunFlow(ResumeAfterSkipCancelled());
    }

    private IEnumerator ResumeAfterSkipCancelled()
    {
        // Optional cancellation announcement.
        if (skipCancelledAudio != null)
        {
            yield return PlayClipAndWait(
                skipCancelledAudio,
                noAudioTextDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // Resume the state that was interrupted.
        if (wasWaitingForLessonChoice)
        {
            if (logDebug)
                Debug.Log("[LessonController3] Resuming lesson choice prompt.");

            yield return AskLessonChoice();
        }
        else if (wasPlayingQuizIntroBeforeSkip)
        {
            if (logDebug)
                Debug.Log("[LessonController3] Restarting quiz introduction audio.");

            yield return StartQuizAfterLesson();
        }
        else
        {
            if (logDebug)
            {
                Debug.Log(
                    $"[LessonController3] Resuming lesson pages from page {currentPageIndex + 1}."
                );
            }

            yield return PlayLessonPages(currentPageIndex);
        }
    }

    // ---------------------------------------------------------------
    // Per-Instrument Flow
    // ---------------------------------------------------------------

    private void StartLesson(int index)
    {
        if (index < 0 || index >= lessons.Count)
        {
            lessonPagesDone = true;

            if (logDebug)
                Debug.Log("[LessonController3] All instrument lessons completed.");

            quizController?.FinalizeQuiz();

            return;
        }

        // Once the first instrument begins, disable the lesson skip feature.
        lessonPagesDone = true;

        currentLessonIndex = index;

        if (logDebug)
        {
            Debug.Log(
                $"Starting lesson {currentLessonIndex}: {lessons[currentLessonIndex].displayLabel}"
            );
        }

        RunFlow(
            PlayLessonFromBeginning(lessons[currentLessonIndex])
        );
    }

    private IEnumerator PlayLessonFromBeginning(InstrumentLesson lesson)
    {
        if (!string.IsNullOrWhiteSpace(lesson.introductionMessage) ||
            lesson.introductionAudio != null)
        {
            yield return PlayClipAndWait(
                lesson.introductionAudio,
                noAudioTextDelay
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        yield return PlayInstrumentSound(lesson);

        yield return new WaitForSeconds(delayAfterVoice);

        // Hand off to the quiz for this instrument's two questions.
        if (quizController != null)
        {
            quizController.BeginQuestions(lesson);
        }
        else
        {
            Debug.LogWarning(
                "[LessonController3] QuizController3 is not assigned."
            );
        }
    }

    private IEnumerator PlayInstrumentSound(InstrumentLesson lesson)
    {
        AudioSource source = sfxAudioSource != null
            ? sfxAudioSource
            : voiceAudioSource;

        if (source == null || lesson.instrumentSoundEffect == null)
            yield break;

        source.Stop();
        source.clip = lesson.instrumentSoundEffect;
        source.Play();

        yield return new WaitForSeconds(
            lesson.instrumentSoundEffect.length
        );
    }

    /// <summary>
    /// Called when QuizController3 signals both questions were answered correctly.
    /// </summary>
    private void HandleLessonQuestionsComplete()
    {
        StartLesson(currentLessonIndex + 1);
    }

    // ---------------------------------------------------------------
    // Repeat / Next Handlers
    // ---------------------------------------------------------------

    private void HandleRepeat()
    {
        // 1. During skip confirmation, Repeat replays the skip prompt.
        if (waitingForSkipConfirm)
        {
            ReplaySkipPrompt();
            return;
        }

        // 2. During the lesson choice prompt, Repeat restarts the lesson pages.
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            currentPageIndex = 0;

            RunFlow(PlayLessonPages());

            return;
        }

        // 3. At the final score prompt, Repeat means replay the whole quiz.
        if (quizController != null &&
            quizController.WaitingForRepeatChoice)
        {
            quizController.ConfirmRepeatChoice();
            return;
        }

        // 4. Ignore Repeat while transitioning to the next instrument.
        if (quizController == null ||
            !quizController.LessonActive)
        {
            return;
        }

        if (currentLessonIndex < 0 ||
            currentLessonIndex >= lessons.Count)
        {
            return;
        }

        // 5. Repeat the current instrument from its beginning.
        RunFlow(
            PlayLessonFromBeginning(lessons[currentLessonIndex])
        );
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
            waitingForLessonChoice = false;

            RunFlow(StartQuizAfterLesson());

            return;
        }

        // 3. At the final score prompt, Next means finish the quiz.
        if (quizController != null &&
            quizController.WaitingForRepeatChoice)
        {
            quizController.ConfirmFinishChoice();
        }
    }

    // ---------------------------------------------------------------
    // Quiz Repeat Event
    // ---------------------------------------------------------------

    /// <summary>
    /// Called when QuizController3 signals the learner chose to repeat
    /// the whole quiz from the final score prompt.
    /// </summary>
    private void HandleQuizRepeatRequested()
    {
        if (logDebug)
            Debug.Log("[LessonController3] Restarting quiz from the first instrument.");

        StartLesson(0);
    }
}
