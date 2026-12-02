
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Owns the lesson/practice side of the scene: intro pages, welcome audio,
/// per-lesson prompt, story playback, and moving between lessons.
///
/// Also owns the shared voice AudioSource (QuizController13 plays through it
/// via PlayVoice so only one script ever touches the AudioSource).
///
/// Audio-only: no UI, images, or typewriter text.
///
/// SKIP LESSON:
///   Space twice -> asks whether to skip.
///   Next        -> confirms skip and proceeds to the questions.
///   Repeat      -> replays the skip question.
///   Backspace   -> cancels skip, replays the story, then proceeds to questions.
///   Back        -> cancels skip, replays the story, then proceeds to questions.
///
/// Double Space is available throughout the entire lesson flow:
/// intro pages, welcome audio, lesson instructions, and story playback.
/// </summary>
public class LessonController13 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Data
    // -------------------------------------------------------------------------

    [Serializable]
    public class IntroLessonPage
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)]
        public string transcript;

        public AudioClip audio;
    }

    [Serializable]
    public class StoryLine
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)]
        public string transcript;

        public AudioClip audio;
    }

    [Serializable]
    public class LessonData
    {
        [Tooltip("For your own reference. Order MUST match QuizController13.lessonQuizzes.")]
        public string lessonName;

        [TextArea(2, 4)]
        public string promptTranscript;

        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Header("Story Section")]
        public List<StoryLine> storyLines = new List<StoryLine>();
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("References")]
    public QuizController13 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;

    [Header("Intro Lesson (plays BEFORE the Welcome Message)")]
    public List<IntroLessonPage> introLessonPages =
        new List<IntroLessonPage>();

    public float delayBetweenIntroPages = 0.5f;

    [Header("Lessons")]
    public List<LessonData> lessons = new List<LessonData>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float delayBetweenStoryLines = 0.5f;

    // -------------------------------------------------------------------------
    // Skip lesson settings
    // -------------------------------------------------------------------------

    [Header("Skip Lesson (press Space twice)")]

    [Tooltip("Audio asking whether the learner wants to skip the lesson.")]
    public AudioClip skipPromptAudio;

    [TextArea(2, 4)]
    public string skipPromptTranscript =
        "Do you want to skip the lesson? Press next to skip, or repeat to keep going.";

    [Tooltip("Optional audio played after the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Maximum seconds between the two Space presses.")]
    public float doubleSpaceWindow = 0.7f;

    // -------------------------------------------------------------------------
    // Debug
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Public API (used by QuizController13)
    // -------------------------------------------------------------------------

    public float DelayAfterVoice => delayAfterVoice;

    public int LessonCount =>
        lessons != null ? lessons.Count : 0;

    /// <summary>
    /// Plays one clip on the shared voice source and waits for it to finish.
    /// A null clip returns immediately.
    /// </summary>
    public IEnumerator PlayVoice(AudioClip clip, string transcript = null)
    {
        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
            Debug.Log($"[Voice] {transcript}");

        if (clip == null || voiceAudioSource == null)
            yield break;

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.Play();

        yield return new WaitForSeconds(clip.length);
    }

    public void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    /// <summary>
    /// Plays the story lines of the given lesson, one at a time.
    /// Also used by the quiz when the player presses Repeat.
    /// </summary>
    public IEnumerator PlayStory(int lessonIndex)
    {
        if (!IsValidLesson(lessonIndex))
            yield break;

        List<StoryLine> lines = lessons[lessonIndex].storyLines;

        if (lines == null)
            yield break;

        foreach (StoryLine line in lines)
        {
            if (line == null)
                continue;

            if (line.audio == null)
            {
                if (logDebug && !string.IsNullOrWhiteSpace(line.transcript))
                {
                    Debug.LogWarning(
                        $"[Lesson] Story line has a transcript but no audio, skipped: {line.transcript}"
                    );
                }

                continue;
            }

            yield return PlayVoice(line.audio, line.transcript);

            yield return new WaitForSeconds(delayBetweenStoryLines);
        }
    }

    /// <summary>
    /// Called by the quiz when every question of the current lesson is answered.
    /// </summary>
    public void AdvanceToNextLesson()
    {
        StartLesson(currentLessonIndex + 1);
    }

    /// <summary>
    /// Called by the quiz when the player chooses to play again.
    /// </summary>
    public void RestartFromFirstLesson()
    {
        StartLesson(0);
    }

    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private int currentLessonIndex = -1;

    private bool lessonPhaseActive = false;

    // True during intro pages, welcome audio, lesson instructions, and story.
    private bool sceneLessonFlowActive = false;

    private Coroutine flowRoutine;

    // Skip state
    private bool awaitingSkipConfirmation = false;

    private float lastSpaceTime = -10f;

    private int skipPromptFrame = -1;

    // -------------------------------------------------------------------------
    // Unity Events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnBack += HandleBack;
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
        BrailleMapping.OnBack -= HandleBack;
    }

    private void Start()
    {
        if (quizController == null)
        {
            Debug.LogError(
                "[LessonController13] quizController is not assigned."
            );
        }

        if (logDebug)
            Debug.Log("LessonController13 started.");

        RunFlow(BeginSceneFlow());
    }

    // -------------------------------------------------------------------------
    // Double Space detection
    // -------------------------------------------------------------------------

    private void Update()
    {
        // Backspace can cancel the skip question directly.
        if (Input.GetKeyDown(KeyCode.Backspace))
        {
            if (awaitingSkipConfirmation)
                CancelSkip();

            return;
        }

        if (!Input.GetKeyDown(KeyCode.Space))
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow)
        {
            lastSpaceTime = -10f;
            OnSpaceDoublePressed();
        }
        else
        {
            lastSpaceTime = now;
        }
    }

    // -------------------------------------------------------------------------
    // Flow helper
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        StopVoice();

        flowRoutine = StartCoroutine(routine);
    }

    // -------------------------------------------------------------------------
    // Scene flow
    // -------------------------------------------------------------------------

    private IEnumerator BeginSceneFlow()
    {
        // Enable double Space immediately, even during the intro pages.
        sceneLessonFlowActive = true;
        lessonPhaseActive = false;

        yield return PlayIntroLessonPages();

        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayVoice(welcomeAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayVoice(letsLearnAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        StartLesson(0);
    }

    private IEnumerator PlayIntroLessonPages()
    {
        if (introLessonPages == null)
            yield break;

        foreach (IntroLessonPage page in introLessonPages)
        {
            if (page == null || page.audio == null)
                continue;

            yield return PlayVoice(page.audio, page.transcript);

            yield return new WaitForSeconds(delayBetweenIntroPages);
        }
    }

    // -------------------------------------------------------------------------
    // Lesson sequence
    // -------------------------------------------------------------------------

    private void StartLesson(int index)
    {
        awaitingSkipConfirmation = false;
        skipPromptFrame = -1;

        if (index < 0 || index >= LessonCount)
        {
            lessonPhaseActive = false;
            sceneLessonFlowActive = false;

            if (quizController != null)
                quizController.BeginFinalResults();

            return;
        }

        currentLessonIndex = index;

        lessonPhaseActive = true;
        sceneLessonFlowActive = true;

        if (logDebug)
        {
            Debug.Log(
                $"Starting lesson {index}: {lessons[index].lessonName}"
            );
        }

        RunFlow(PlayLessonIntro(index));
    }

    private IEnumerator PlayLessonIntro(int index)
    {
        LessonData lesson = lessons[index];

        // Prompt
        yield return PlayVoice(
            lesson.introAudio,
            lesson.promptTranscript
        );

        yield return PlayVoice(lesson.instructionAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        // Story
        yield return PlayStory(index);

        yield return new WaitForSeconds(delayAfterVoice);

        HandOffToQuiz();
    }

    private void HandOffToQuiz()
    {
        lessonPhaseActive = false;
        sceneLessonFlowActive = false;
        awaitingSkipConfirmation = false;

        if (quizController != null)
            quizController.BeginQuestions(currentLessonIndex);
    }

    // -------------------------------------------------------------------------
    // Skip lesson: double Space
    // -------------------------------------------------------------------------

    private void OnSpaceDoublePressed()
    {
        if (awaitingSkipConfirmation)
            return;

        // Works throughout the complete lesson flow.
        if (!sceneLessonFlowActive)
            return;

        // During intro pages, currentLessonIndex is still -1.
        // That is allowed: the skip will start the first lesson's quiz.
        if (currentLessonIndex != -1 &&
            !IsValidLesson(currentLessonIndex))
            return;

        awaitingSkipConfirmation = true;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController13] Double Space detected. Asking to skip."
            );
        }

        StartSkipPrompt();
    }

    private void StartSkipPrompt()
    {
        // Stops the current intro, prompt, or story audio.
        RunFlow(AskSkipRoutine());

        // Prevents the same input frame from answering the question.
        skipPromptFrame = Time.frameCount;
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(
            skipPromptAudio,
            skipPromptTranscript
        );
    }

    /// <summary>
    /// Repeat replays the skip question.
    /// </summary>
    private void ReplaySkipPrompt()
    {
        if (!awaitingSkipConfirmation)
            return;

        if (logDebug)
            Debug.Log("[LessonController13] Replaying skip question.");

        StartSkipPrompt();
    }

    /// <summary>
    /// Next confirms skipping and proceeds to the questions.
    /// </summary>
    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
            Debug.Log("[LessonController13] Skip confirmed.");

        RunFlow(ConfirmSkipRoutine());
    }

    /// <summary>
    /// Wait one frame so the quiz does not receive the same Next press.
    /// </summary>
    private IEnumerator ConfirmSkipRoutine()
    {
        yield return null;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController13] Lesson skipped - going to the questions."
            );
        }

        // If skipping during intro pages, begin the first lesson's quiz.
        // Otherwise, begin the current lesson's quiz.
        if (currentLessonIndex == -1)
        {
            if (LessonCount > 0)
                currentLessonIndex = 0;
            else
            {
                sceneLessonFlowActive = false;

                if (quizController != null)
                    quizController.BeginFinalResults();

                yield break;
            }
        }

        HandOffToQuiz();
    }

    /// <summary>
    /// Backspace or Back cancels the skip question.
    /// </summary>
    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
            Debug.Log("[LessonController13] Skip cancelled.");

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        if (skipCancelledAudio != null)
            yield return PlayVoice(skipCancelledAudio);

        // If the learner skipped during the intro pages, restart the
        // scene introduction from its beginning.
        if (currentLessonIndex == -1)
        {
            yield return BeginSceneFlow();
            yield break;
        }

        // Otherwise, replay the current lesson's story.
        yield return RepeatStoryThenQuiz();
    }

    // -------------------------------------------------------------------------
    // Skip confirmation input handlers
    // -------------------------------------------------------------------------

    private void HandleNext()
    {
        if (!awaitingSkipConfirmation)
            return;

        if (Time.frameCount == skipPromptFrame)
            return;

        ConfirmSkip();
    }

    private void HandleBack()
    {
        if (!awaitingSkipConfirmation)
            return;

        if (Time.frameCount == skipPromptFrame)
            return;

        CancelSkip();
    }

    // -------------------------------------------------------------------------
    // Repeat handler
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // During skip confirmation, Repeat replays the skip question.
        if (awaitingSkipConfirmation)
        {
            ReplaySkipPrompt();
            return;
        }

        if (!lessonPhaseActive ||
            !IsValidLesson(currentLessonIndex))
            return;

        // During the lesson, Repeat replays the story and proceeds to quiz.
        RunFlow(RepeatStoryThenQuiz());
    }

    private IEnumerator RepeatStoryThenQuiz()
    {
        yield return PlayStory(currentLessonIndex);

        yield return new WaitForSeconds(delayAfterVoice);

        HandOffToQuiz();
    }

    // -------------------------------------------------------------------------
    // Validation
    // -------------------------------------------------------------------------

    private bool IsValidLesson(int index)
    {
        return lessons != null &&
               index >= 0 &&
               index < lessons.Count;
    }
}
