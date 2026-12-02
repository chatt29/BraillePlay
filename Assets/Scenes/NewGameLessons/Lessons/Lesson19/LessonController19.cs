
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lesson 19 - "Miki and Nikki".
///
/// Flow:
/// Intro Lesson Pages -> Welcome Audio -> Lesson Prompt -> Story
/// -> Optional Recap -> Let's Learn -> Quiz
///
/// Skip flow:
/// Space twice -> Skip confirmation
/// Next / Enter -> Confirm skip -> Play Let's Learn -> Start quiz
/// Repeat / R -> Replay skip confirmation
/// Backspace -> Cancel skip and resume the lesson
///
/// Skipping during intro or welcome starts the quiz for Lesson 1
/// after playing the Let's Learn audio.
///
/// Audio-only: no UI, images, typewriter text, or TTS.
/// </summary>
public class LessonController19 : MonoBehaviour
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
        [Tooltip("Order MUST match QuizController19.lessonQuizzes.")]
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
        public AudioClip recapAudio;

        [TextArea(2, 4)]
        public string recapTranscript;
    }

    // -------------------------------------------------------------------------
    // INSPECTOR
    // -------------------------------------------------------------------------

    [Header("References")]
    public QuizController19 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;

    [Tooltip("Played after the story and before quiz confirmation.")]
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

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // PUBLIC API (USED BY QuizController19)
    // -------------------------------------------------------------------------

    public float DelayAfterVoice => delayAfterVoice;

    public int LessonCount =>
        lessons != null ? lessons.Count : 0;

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

    public void AdvanceToNextLesson()
    {
        StartLesson(currentLessonIndex + 1);
    }

    public void RestartFromFirstLesson()
    {
        StartLesson(0);
    }

    // -------------------------------------------------------------------------
    // STATE
    // -------------------------------------------------------------------------

    private int currentLessonIndex = -1;

    // True while the scene's lesson flow is active,
    // including intro pages and welcome audio.
    private bool sceneLessonFlowActive = false;

    private bool lessonPhaseActive = false;

    private bool awaitingQuizConfirmation = false;

    private bool awaitingSkipConfirmation = false;

    private Coroutine flowRoutine;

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
                "[LessonController19] quizController is not assigned."
            );
        }

        if (voiceAudioSource == null)
        {
            Debug.LogError(
                "[LessonController19] voiceAudioSource is not assigned."
            );
        }

        if (logDebug)
        {
            Debug.Log(
                "[LessonController19] Started."
            );
        }

        sceneLessonFlowActive = true;

        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        // Detect double Space anywhere during the lesson scene flow.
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
                "[LessonController19] Playing intro lesson pages."
            );
        }

        yield return PlayIntroLessonPages();

        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayVoice(welcomeAudio);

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
                    "[LessonController19] Cannot begin final results. " +
                    "QuizController19 is missing."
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
                $"[LessonController19] Starting lesson {index}: " +
                lessons[index].lessonName
            );
        }

        RunFlow(PlayLessonIntro(index));
    }

    private IEnumerator PlayLessonIntro(int index)
    {
        LessonData lesson = lessons[index];

        // Lesson introduction and instructions.
        yield return PlayVoice(
            lesson.introAudio,
            lesson.promptTranscript
        );

        yield return PlayVoice(
            lesson.instructionAudio
        );

        yield return new WaitForSeconds(delayAfterVoice);

        // Story.
        yield return PlayStory(index);

        yield return new WaitForSeconds(delayAfterVoice);

        // Optional story recap.
        if (lesson.recapAudio != null)
        {
            yield return PlayVoice(
                lesson.recapAudio,
                lesson.recapTranscript
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // Let's Learn audio and wait for Next.
        yield return LetsLearnThenWait();
    }

    private IEnumerator LetsLearnThenWait()
    {
        awaitingQuizConfirmation = true;

        yield return PlayVoice(letsLearnAudio);

        // Waits for Next/Enter or Repeat/R.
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
                    "[LessonController19] Starting quiz for lesson " +
                    currentLessonIndex
                );
            }

            quizController.BeginQuestions(currentLessonIndex);
        }
        else
        {
            Debug.LogError(
                "[LessonController19] Cannot start quiz. " +
                "QuizController19 is missing."
            );
        }
    }

    private IEnumerator HandOffNextFrame()
    {
        yield return null;

        HandOffToQuiz();
    }

    // -------------------------------------------------------------------------
    // SKIP LESSON
    // -------------------------------------------------------------------------

    private void HandleSpacePress()
    {
        if (awaitingSkipConfirmation || !sceneLessonFlowActive)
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
        if (awaitingSkipConfirmation || !sceneLessonFlowActive)
            return;

        awaitingSkipConfirmation = true;
        awaitingQuizConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController19] Double Space detected. " +
                "Asking whether to skip."
            );
        }

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(
            skipPromptAudio,
            skipPromptTranscript
        );
    }

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController19] Skip confirmed."
            );
        }

        // If skipping during intro or welcome audio,
        // use the first lesson as the quiz destination.
        if (currentLessonIndex < 0)
        {
            currentLessonIndex = 0;
        }

        // Validate the lesson before starting its quiz.
        if (!IsValidLesson(currentLessonIndex))
        {
            Debug.LogError(
                "[LessonController19] Cannot skip: current lesson is invalid. " +
                "Current Index: " + currentLessonIndex +
                ", Lesson Count: " + LessonCount
            );

            sceneLessonFlowActive = false;
            lessonPhaseActive = false;

            return;
        }

        RunFlow(SkipToQuizRoutine());
    }

    private IEnumerator SkipToQuizRoutine()
    {
        sceneLessonFlowActive = true;
        lessonPhaseActive = true;
        awaitingQuizConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController19] Playing Let's Learn audio before quiz."
            );
        }

        // Always play Let's Learn after skipping.
        yield return PlayVoice(letsLearnAudio);

        yield return new WaitForSeconds(delayAfterVoice);

        if (logDebug)
        {
            Debug.Log(
                "[LessonController19] Let's Learn audio completed. " +
                "Starting quiz."
            );
        }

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
                "[LessonController19] Skip cancelled."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(skipCancelledAudio);

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // If the skip was cancelled during intro or welcome,
        // restart the scene's intro flow.
        if (currentLessonIndex < 0)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController19] Restarting intro flow."
                );
            }

            yield return BeginSceneFlow();

            yield break;
        }

        // Otherwise, replay the current lesson's story.
        yield return RepeatStoryThenWait();
    }

    // -------------------------------------------------------------------------
    // INPUT
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // Repeat during skip confirmation replays the question.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController19] Replaying skip confirmation."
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

        yield return PlayStory(currentLessonIndex);

        yield return new WaitForSeconds(delayAfterVoice);

        yield return LetsLearnThenWait();
    }

    private void HandleNext()
    {
        // Next during skip confirmation confirms skipping.
        if (awaitingSkipConfirmation)
        {
            ConfirmSkip();

            return;
        }

        if (!lessonPhaseActive || !awaitingQuizConfirmation)
            return;

        awaitingQuizConfirmation = false;

        RunFlow(HandOffNextFrame());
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
