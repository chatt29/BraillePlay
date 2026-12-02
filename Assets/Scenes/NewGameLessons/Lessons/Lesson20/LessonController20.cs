using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lesson 20 - "Words Showing Order of Events".
/// Flow:  Intro Lesson Pages -> Welcome Audio -> Lesson (prompt, story, optional recap)
///        -> Let's Learn Audio -> wait for Next/Enter (go to quiz) or Repeat/R (hear the story again)
///        -> QuizController20.
/// Owns the lesson side of the scene: intro pages, welcome audio, per-lesson
/// prompt, story playback, an optional spoken recap (so the learner can check
/// what happened in the story), and moving between lessons.
/// Also owns the shared voice AudioSource (QuizController20 plays through it
/// via PlayVoice so only one script ever touches the AudioSource).
/// Audio-only: no UI, images, typewriter text, or TTS.
/// Public API is identical to LessonController13, so the quiz side stays compatible.
/// </summary>
public class LessonController20 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Data
    // -------------------------------------------------------------------------

    [Serializable]
    public class IntroLessonPage
    {
        [Tooltip("Optional note for authors / debug log only. Never shown to the player.")]
        [TextArea(2, 4)] public string transcript;
        public AudioClip audio;
    }

    [Serializable]
    public class StoryLine
    {
        [Tooltip("Optional note for authors / debug log only. Never shown to the player.")]
        [TextArea(2, 4)] public string transcript;
        public AudioClip audio;
    }

    [Serializable]
    public class LessonData
    {
        [Tooltip("For your own reference. Order MUST match QuizController20.lessonQuizzes.")]
        public string lessonName;

        [TextArea(2, 4)] public string promptTranscript;
        [Tooltip("e.g. \"Today we will learn words that show the order of events.\"")]
        public AudioClip introAudio;
        [Tooltip("e.g. \"Listen carefully for what happens first, next, then, and last.\"")]
        public AudioClip instructionAudio;

        [Header("Story Section")]
        public List<StoryLine> storyLines = new List<StoryLine>();

        [Header("Story Recap (optional, played once after the story, NOT on Repeat)")]
        [Tooltip("e.g. a short spoken summary of what happened in the story.")]
        public AudioClip recapAudio;
        [TextArea(2, 4)] public string recapTranscript;
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("References")]
    public QuizController20 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    [Tooltip("Played after each lesson's story. The player then presses Next/Enter to start the quiz, or Repeat/R to hear the story again.")]
    public AudioClip letsLearnAudio;

    [Header("Intro Lesson (plays BEFORE the Welcome Message)")]
    public List<IntroLessonPage> introLessonPages = new List<IntroLessonPage>();
    public float delayBetweenIntroPages = 0.5f;

    [Header("Lessons")]
    public List<LessonData> lessons = new List<LessonData>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float delayBetweenStoryLines = 0.5f;

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Public API (used by QuizController20)
    // -------------------------------------------------------------------------

    public float DelayAfterVoice => delayAfterVoice;
    public int LessonCount => lessons != null ? lessons.Count : 0;

    /// <summary>Plays one clip on the shared voice source and waits for it to finish.
    /// A null clip returns immediately. Yield this from any coroutine.</summary>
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

    /// <summary>Plays the story lines of the given lesson, one at a time.
    /// Also used by the quiz when the player presses Repeat after a wrong answer.</summary>
    public IEnumerator PlayStory(int lessonIndex)
    {
        if (!IsValidLesson(lessonIndex)) yield break;

        List<StoryLine> lines = lessons[lessonIndex].storyLines;
        if (lines == null) yield break;

        foreach (StoryLine line in lines)
        {
            if (line == null) continue;

            if (line.audio == null)
            {
                if (logDebug && !string.IsNullOrWhiteSpace(line.transcript))
                    Debug.LogWarning($"[Lesson] Story line has a transcript but no audio, skipped: {line.transcript}");
                continue;
            }

            yield return PlayVoice(line.audio, line.transcript);
            yield return new WaitForSeconds(delayBetweenStoryLines);
        }
    }

    /// <summary>Called by the quiz when every question of the current lesson is answered correctly.</summary>
    public void AdvanceToNextLesson() => StartLesson(currentLessonIndex + 1);

    /// <summary>Called by the quiz when the player chooses to play again.
    /// Restarts at lesson 0 (intro pages and welcome are not replayed, same as before).</summary>
    public void RestartFromFirstLesson() => StartLesson(0);

    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private int currentLessonIndex = -1;
    private bool lessonPhaseActive = false;   // true while prompt/story is playing or waiting for the player
    private bool awaitingQuizConfirmation = false;   // true from Let's Learn audio until the player presses Next/Enter
    private Coroutine flowRoutine;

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
        if (quizController == null)
            Debug.LogError("[LessonController20] quizController is not assigned.");

        if (voiceAudioSource == null)
            Debug.LogError("[LessonController20] voiceAudioSource is not assigned.");

        if (logDebug)
            Debug.Log("LessonController20 started.");

        RunFlow(BeginSceneFlow());
    }

    // -------------------------------------------------------------------------
    // Flow helper
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        StopVoice();
        flowRoutine = StartCoroutine(routine);
    }

    // -------------------------------------------------------------------------
    // Scene flow
    // -------------------------------------------------------------------------

    private IEnumerator BeginSceneFlow()
    {
        lessonPhaseActive = false;

        yield return PlayIntroLessonPages();
        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayVoice(welcomeAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        StartLesson(0);
    }

    private IEnumerator PlayIntroLessonPages()
    {
        if (introLessonPages == null) yield break;

        foreach (IntroLessonPage page in introLessonPages)
        {
            if (page == null || page.audio == null) continue;

            yield return PlayVoice(page.audio, page.transcript);
            yield return new WaitForSeconds(delayBetweenIntroPages);
        }
    }

    // -------------------------------------------------------------------------
    // Lesson sequence:  prompt -> story -> recap -> Let's Learn -> wait for player -> quiz
    // -------------------------------------------------------------------------

    private void StartLesson(int index)
    {
        if (index < 0 || index >= LessonCount)
        {
            // All lessons done -> quiz announces results.
            lessonPhaseActive = false;
            quizController.BeginFinalResults();
            return;
        }

        currentLessonIndex = index;
        lessonPhaseActive = true;
        awaitingQuizConfirmation = false;

        if (logDebug)
            Debug.Log($"Starting lesson {index}: {lessons[index].lessonName}");

        RunFlow(PlayLessonIntro(index));
    }

    private IEnumerator PlayLessonIntro(int index)
    {
        LessonData lesson = lessons[index];

        // Prompt (intro audio, then instruction audio)
        yield return PlayVoice(lesson.introAudio, lesson.promptTranscript);
        yield return PlayVoice(lesson.instructionAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        // Story
        yield return PlayStory(index);
        yield return new WaitForSeconds(delayAfterVoice);

        // Recap: helps the learner understand what happened (optional)
        if (lesson.recapAudio != null)
        {
            yield return PlayVoice(lesson.recapAudio, lesson.recapTranscript);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        yield return LetsLearnThenWait();
    }

    /// <summary>Plays the Let's Learn audio, then stays here until the player presses
    /// Next/Enter (start quiz) or Repeat/R (hear the story again).
    /// The player may answer while the audio is still playing.</summary>
    private IEnumerator LetsLearnThenWait()
    {
        awaitingQuizConfirmation = true;
        yield return PlayVoice(letsLearnAudio);

        // Stays here until HandleNext / HandleRepeat.
    }

    private void HandOffToQuiz()
    {
        lessonPhaseActive = false;
        awaitingQuizConfirmation = false;
        quizController.BeginQuestions(currentLessonIndex);
    }

    // -------------------------------------------------------------------------
    // Input
    // -------------------------------------------------------------------------

    /// <summary>
    /// Repeat/R while the lesson is playing or waiting: replay the story, then
    /// play Let's Learn again and wait for Next/Enter. Repeat during the quiz is
    /// handled by QuizController20.
    /// </summary>
    private void HandleRepeat()
    {
        if (!lessonPhaseActive || !IsValidLesson(currentLessonIndex))
            return;

        RunFlow(RepeatStoryThenWait());
    }

    private IEnumerator RepeatStoryThenWait()
    {
        awaitingQuizConfirmation = false;

        yield return PlayStory(currentLessonIndex);
        yield return new WaitForSeconds(delayAfterVoice);

        yield return LetsLearnThenWait();
    }

    /// <summary>Next/Enter: only meaningful once the Let's Learn audio has started. Starts the quiz.</summary>
    private void HandleNext()
    {
        if (!lessonPhaseActive || !awaitingQuizConfirmation)
            return;

        awaitingQuizConfirmation = false;   // ignore a second press
        RunFlow(HandOffNextFrame());
    }

    /// <summary>Waits one frame so the quiz does not receive this same Next press.</summary>
    private IEnumerator HandOffNextFrame()
    {
        yield return null;
        HandOffToQuiz();
    }

    private bool IsValidLesson(int index) => lessons != null && index >= 0 && index < lessons.Count;
}