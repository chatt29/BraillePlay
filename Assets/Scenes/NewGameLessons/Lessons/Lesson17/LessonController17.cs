
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lesson 17 - "Miki and Nikki".
///
/// Flow:
/// Intro Lesson Pages -> Welcome Audio -> Lesson Prompt -> Story
/// -> Optional Recap -> Let's Learn -> Quiz
///
/// Skip flow:
/// Space twice -> Skip confirmation
/// Next / Enter -> Confirm skip -> Play Let's Learn -> Start quiz
/// Repeat / R -> Replay skip confirmation
/// Backspace -> Cancel skip
///
/// Skipping during intro pages or welcome audio starts the quiz
/// for Lesson 1 after playing the Let's Learn audio.
///
/// Audio-only: no UI, images, typewriter text, or TTS.
/// </summary>
public class LessonController17 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // DATA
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
        [Tooltip("Order MUST match QuizController17.lessonQuizzes.")]
        public string lessonName;

        [TextArea(2, 4)]
        public string promptTranscript;

        [Tooltip("Today's story introduction.")]
        public AudioClip introAudio;

        [Tooltip("Instructions before the story.")]
        public AudioClip instructionAudio;

        [Header("Story Section")]
        public List<StoryLine> storyLines =
            new List<StoryLine>();

        [Header("Story Recap (optional)")]
        [Tooltip("A short spoken summary of what happened in the story.")]
        public AudioClip recapAudio;

        [TextArea(2, 4)]
        public string recapTranscript;
    }

    // -------------------------------------------------------------------------
    // INSPECTOR
    // -------------------------------------------------------------------------

    [Header("References")]
    public QuizController17 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;

    public AudioClip welcomeAudio;

    [Tooltip("Played after the story and before the quiz confirmation.")]
    public AudioClip letsLearnAudio;

    [Header("Intro Lesson (before Welcome Message)")]
    public List<IntroLessonPage> introLessonPages =
        new List<IntroLessonPage>();

    public float delayBetweenIntroPages = 0.5f;

    [Header("Lessons")]
    public List<LessonData> lessons =
        new List<LessonData>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    public float delayBetweenStoryLines = 0.5f;

    // -------------------------------------------------------------------------
    // SKIP LESSON SETTINGS
    // -------------------------------------------------------------------------

    [Header("Skip Lesson (press Space twice)")]

    [Tooltip("Played after double Space is detected.")]
    public AudioClip skipPromptAudio;

    [TextArea(2, 4)]
    public string skipPromptTranscript =
        "Do you want to skip the lesson? Press next to skip, repeat to hear this question again, or backspace to continue the lesson.";

    [Tooltip("Optional audio played when the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Maximum seconds between the two Space presses.")]
    public float doubleSpaceWindow = 0.4f;

    // -------------------------------------------------------------------------
    // DEBUG
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // PUBLIC API (USED BY QuizController17)
    // -------------------------------------------------------------------------

    public float DelayAfterVoice => delayAfterVoice;

    public int LessonCount =>
        lessons != null ? lessons.Count : 0;

    /// <summary>
    /// Plays one clip on the shared voice source and waits for it to finish.
    /// </summary>
    public IEnumerator PlayVoice(
        AudioClip clip,
        string transcript = null)
    {
        if (logDebug &&
            !string.IsNullOrWhiteSpace(transcript))
        {
            Debug.Log($"[Voice] {transcript}");
        }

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
    /// Plays the story lines of the given lesson.
    /// Also used by QuizController17 when the learner presses Repeat.
    /// </summary>
    public IEnumerator PlayStory(int lessonIndex)
    {
        if (!IsValidLesson(lessonIndex))
            yield break;

        List<StoryLine> lines =
            lessons[lessonIndex].storyLines;

        if (lines == null)
            yield break;

        foreach (StoryLine line in lines)
        {
            if (line == null)
                continue;

            if (line.audio == null)
            {
                if (logDebug &&
                    !string.IsNullOrWhiteSpace(line.transcript))
                {
                    Debug.LogWarning(
                        "[Lesson] Story line has transcript but no audio: " +
                        line.transcript
                    );
                }

                continue;
            }

            yield return PlayVoice(
                line.audio,
                line.transcript
            );

            yield return new WaitForSeconds(
                delayBetweenStoryLines
            );
        }
    }

    /// <summary>
    /// Called by the quiz when every question of the current lesson
    /// is answered correctly.
    /// </summary>
    public void AdvanceToNextLesson()
    {
        StartLesson(currentLessonIndex + 1);
    }

    /// <summary>
    /// Restarts at Lesson 1.
    /// Intro pages and welcome audio are not replayed.
    /// </summary>
    public void RestartFromFirstLesson()
    {
        StartLesson(0);
    }

    // -------------------------------------------------------------------------
    // STATE
    // -------------------------------------------------------------------------

    private int currentLessonIndex = -1;

    // True while the intro or lesson sequence is active.
    private bool sceneLessonFlowActive = false;

    // True while a lesson is playing or waiting for input.
    private bool lessonPhaseActive = false;

    // True while waiting for Next after Let's Learn.
    private bool awaitingQuizConfirmation = false;

    // True while waiting for the skip confirmation response.
    private bool awaitingSkipConfirmation = false;

    private Coroutine flowRoutine;

    // Double Space detection.
    private float lastSpaceTime = -10f;

    private int lastSpaceFrame = -1;

    // -------------------------------------------------------------------------
    // UNITY EVENTS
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
        if (quizController == null)
        {
            Debug.LogError(
                "[LessonController17] quizController is not assigned."
            );
        }

        if (voiceAudioSource == null)
        {
            Debug.LogError(
                "[LessonController17] voiceAudioSource is not assigned."
            );
        }

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Started."
            );
        }

        // Allows double Space to work immediately,
        // including during intro pages and welcome audio.
        sceneLessonFlowActive = true;

        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        // Double Space detection.
        if (Input.GetKeyDown(KeyCode.Space))
        {
            HandleSpacePress();
        }

        // Backspace cancels the skip confirmation.
        if (Input.GetKeyDown(KeyCode.Backspace))
        {
            if (awaitingSkipConfirmation)
            {
                CancelSkip();
            }
        }
    }

    // -------------------------------------------------------------------------
    // FLOW HELPER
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

    private void StopFlow()
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }
    }

    // -------------------------------------------------------------------------
    // SCENE FLOW
    // -------------------------------------------------------------------------

    private IEnumerator BeginSceneFlow()
    {
        sceneLessonFlowActive = true;
        lessonPhaseActive = false;

        awaitingQuizConfirmation = false;
        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Playing intro lesson pages."
            );
        }

        // Intro lesson pages.
        yield return PlayIntroLessonPages();

        yield return new WaitForSeconds(delayAfterVoice);

        // Welcome audio.
        yield return PlayVoice(welcomeAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        // Start Lesson 1.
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

            yield return PlayVoice(
                page.audio,
                page.transcript
            );

            yield return new WaitForSeconds(
                delayBetweenIntroPages
            );
        }
    }

    // -------------------------------------------------------------------------
    // LESSON SEQUENCE
    // Prompt -> Story -> Recap -> Let's Learn -> Quiz
    // -------------------------------------------------------------------------

    private void StartLesson(int index)
    {
        awaitingSkipConfirmation = false;

        if (index < 0 || index >= LessonCount)
        {
            sceneLessonFlowActive = false;
            lessonPhaseActive = false;

            awaitingQuizConfirmation = false;

            if (quizController != null)
            {
                quizController.BeginFinalResults();
            }
            else
            {
                Debug.LogError(
                    "[LessonController17] Cannot begin final results. " +
                    "QuizController17 is missing."
                );
            }

            return;
        }

        currentLessonIndex = index;

        sceneLessonFlowActive = true;
        lessonPhaseActive = true;

        awaitingQuizConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                $"[LessonController17] Starting lesson {index}: " +
                lessons[index].lessonName
            );
        }

        RunFlow(PlayLessonIntro(index));
    }

    private IEnumerator PlayLessonIntro(int index)
    {
        LessonData lesson = lessons[index];

        // Lesson prompt.
        yield return PlayVoice(
            lesson.introAudio,
            lesson.promptTranscript
        );

        // Lesson instructions.
        yield return PlayVoice(
            lesson.instructionAudio
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Story.
        yield return PlayStory(index);

        yield return new WaitForSeconds(delayAfterVoice);

        // Optional recap.
        if (lesson.recapAudio != null)
        {
            yield return PlayVoice(
                lesson.recapAudio,
                lesson.recapTranscript
            );

            yield return new WaitForSeconds(
                delayAfterVoice
            );
        }

        // Let's Learn audio.
        yield return LetsLearnThenWait();
    }

    /// <summary>
    /// Plays the Let's Learn audio, then waits for Next or Repeat.
    /// </summary>
    private IEnumerator LetsLearnThenWait()
    {
        awaitingQuizConfirmation = true;

        yield return PlayVoice(letsLearnAudio);

        // Waits for HandleNext or HandleRepeat.
    }

    // -------------------------------------------------------------------------
    // QUIZ HANDOFF
    // -------------------------------------------------------------------------

    private void HandOffToQuiz()
    {
        lessonPhaseActive = false;
        sceneLessonFlowActive = false;

        awaitingQuizConfirmation = false;
        awaitingSkipConfirmation = false;

        if (quizController != null)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController17] Starting quiz for lesson " +
                    currentLessonIndex
                );
            }

            quizController.BeginQuestions(currentLessonIndex);
        }
        else
        {
            Debug.LogError(
                "[LessonController17] Cannot start quiz. " +
                "QuizController17 is missing."
            );
        }
    }

    // -------------------------------------------------------------------------
    // SKIP LESSON - DOUBLE SPACE
    // -------------------------------------------------------------------------

    private void HandleSpacePress()
    {
        if (awaitingSkipConfirmation)
            return;

        if (!sceneLessonFlowActive)
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow &&
            lastSpaceFrame != Time.frameCount)
        {
            lastSpaceTime = -10f;
            lastSpaceFrame = -1;

            OnSpaceDoublePressed();
        }
        else
        {
            lastSpaceTime = now;
            lastSpaceFrame = Time.frameCount;
        }
    }

    private void OnSpaceDoublePressed()
    {
        if (awaitingSkipConfirmation)
            return;

        if (!sceneLessonFlowActive)
            return;

        awaitingSkipConfirmation = true;

        // Next now confirms skipping instead of starting the quiz normally.
        awaitingQuizConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Double Space detected. " +
                "Asking whether to skip."
            );
        }

        // Stop the current intro, welcome, story, recap, or other audio.
        RunFlow(AskSkipRoutine());
    }

    /// <summary>
    /// Plays the skip confirmation audio.
    /// The learner may respond while the audio is playing.
    /// </summary>
    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(
            skipPromptAudio,
            skipPromptTranscript
        );
    }

    // -------------------------------------------------------------------------
    // CONFIRM SKIP
    // -------------------------------------------------------------------------

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Skip confirmed. " +
                "Playing Let's Learn audio before starting the quiz."
            );
        }

        // If skipping during intro pages or welcome audio,
        // begin with Lesson 1.
        if (currentLessonIndex < 0)
        {
            currentLessonIndex = 0;
        }

        // Validate the current lesson.
        if (!IsValidLesson(currentLessonIndex))
        {
            Debug.LogError(
                "[LessonController17] Cannot skip: current lesson is invalid."
            );

            sceneLessonFlowActive = false;
            lessonPhaseActive = false;

            return;
        }

        // Play Let's Learn before starting the quiz.
        RunFlow(SkipToQuizRoutine());
    }

    /// <summary>
    /// Plays the complete Let's Learn audio before starting the quiz.
    /// Used when the learner confirms skipping.
    /// </summary>
    private IEnumerator SkipToQuizRoutine()
    {
        sceneLessonFlowActive = true;
        lessonPhaseActive = true;

        awaitingQuizConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Playing Let's Learn audio."
            );
        }

        // Wait until the Let's Learn audio finishes.
        yield return PlayVoice(letsLearnAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Let's Learn audio completed. " +
                "Starting quiz."
            );
        }

        // Automatically start the quiz.
        HandOffToQuiz();
    }

    // -------------------------------------------------------------------------
    // CANCEL SKIP
    // -------------------------------------------------------------------------

    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController17] Skip cancelled."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        // Optional cancellation audio.
        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(skipCancelledAudio);

            yield return new WaitForSeconds(
                delayAfterVoice
            );
        }

        // If skipping was cancelled during the intro or welcome audio,
        // restart the scene flow from the beginning.
        if (currentLessonIndex < 0)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController17] Restarting intro lesson flow."
                );
            }

            yield return BeginSceneFlow();

            yield break;
        }

        // Otherwise, replay the current story and Let's Learn audio.
        yield return RepeatStoryThenWait();
    }

    // -------------------------------------------------------------------------
    // INPUT
    // -------------------------------------------------------------------------

    /// <summary>
    /// Repeat/R:
    /// - During skip confirmation: replay the skip question.
    /// - During a lesson: replay the current story.
    /// </summary>
    private void HandleRepeat()
    {
        // Repeat replays the skip confirmation.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController17] Replaying skip confirmation."
                );
            }

            RunFlow(AskSkipRoutine());

            return;
        }

        if (!lessonPhaseActive ||
            !IsValidLesson(currentLessonIndex))
        {
            return;
        }

        RunFlow(RepeatStoryThenWait());
    }

    private IEnumerator RepeatStoryThenWait()
    {
        awaitingQuizConfirmation = false;

        // Replay the current story.
        yield return PlayStory(currentLessonIndex);

        yield return new WaitForSeconds(delayAfterVoice);

        // Play Let's Learn again and wait for Next.
        yield return LetsLearnThenWait();
    }

    /// <summary>
    /// Next/Enter:
    /// - During skip confirmation: confirm skip.
    /// - During Let's Learn: start the quiz.
    /// </summary>
    private void HandleNext()
    {
        if (awaitingSkipConfirmation)
        {
            ConfirmSkip();
            return;
        }

        if (!lessonPhaseActive ||
            !awaitingQuizConfirmation)
        {
            return;
        }

        awaitingQuizConfirmation = false;

        RunFlow(HandOffNextFrame());
    }

    /// <summary>
    /// Wait one frame so the quiz does not receive the same Next press.
    /// </summary>
    private IEnumerator HandOffNextFrame()
    {
        yield return null;

        HandOffToQuiz();
    }

    // -------------------------------------------------------------------------
    // VALIDATION
    // -------------------------------------------------------------------------

    private bool IsValidLesson(int index)
    {
        return lessons != null &&
               index >= 0 &&
               index < lessons.Count;
    }
}
