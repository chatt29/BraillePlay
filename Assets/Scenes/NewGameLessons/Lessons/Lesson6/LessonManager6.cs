using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonManager6 : MonoBehaviour
{
    [Serializable]
    public class IntroLessonPage
    {
        [TextArea(2, 4)]
        [Tooltip("Kept for editor bookkeeping only; nothing renders this on screen.")]
        public string pageText;

        public AudioClip pageAudio;
    }

    [Serializable]
    public class StoryLine
    {
        [TextArea(2, 4)]
        [Tooltip("Kept for editor bookkeeping only; nothing renders this on screen.")]
        public string storyText;

        public AudioClip storyAudio;
    }

    [Serializable]
    public class BrailleLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [Header("Intro Messages")]
        [TextArea(2, 4)]
        public string promptMessage;

        [TextArea(2, 4)]
        [Tooltip("Currently unused by the flow; carried over from the original script for parity.")]
        public string repeatMessage;

        [Header("Intro Audio")]
        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Tooltip("Currently unused by the flow; carried over from the original script for parity.")]
        public AudioClip repeatAudio;

        [Header("1. Story Section (4 lines)")]
        public List<StoryLine> storyLines = new List<StoryLine>();

        [Header("2. Question Section (5 questions)")]
        public List<QuizManager6.QuizQuestion> questions = new List<QuizManager6.QuizQuestion>();

        [Header("Support After Mistakes")]
        [TextArea(2, 4)]
        public string supportMessage;

        public AudioClip supportAudio;
    }

    [Header("Quiz Link")]
    [Tooltip("Assign the QuizManager6 that should take over once the intro is finished. If left empty, Awake() will try GetComponent<QuizManager6>() on this same GameObject.")]
    public QuizManager6 quizManager;

    [Header("Audio")]
    [Tooltip("Shared AudioSource. Must be the SAME AudioSource assigned on QuizManager6 so voice lines never overlap.")]
    public AudioSource voiceAudioSource;

    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;

    [Tooltip("End-of-quiz clips. QuizManager6 uses these if its own copies are left empty.")]
    public AudioClip genericCompletedAudio;
    public AudioClip repeatQuestionAudio;

    [Header("Intro Lesson (plays BEFORE the Welcome Message)")]
    public List<IntroLessonPage> introLessonPages = new List<IntroLessonPage>();
    public float delayBetweenIntroPages = 0.5f;

    [Header("Scene Text (documentation only - nothing displays these on screen)")]
    [TextArea(2, 5)]
    public string welcomeMessage = "Welcome to Braille Sounds Around!";

    [TextArea(2, 5)]
    public string letsLearnMessage = "Let's identify some sounds.";

    [TextArea(2, 5)]
    public string completedMessage = "Great job! You finished the lesson.";

    [TextArea(2, 5)]
    public string repeatQuestionMessage = "You finished the lesson. Do you want to repeat again? Press R to repeat or Next to finish.";

    [Header("Lesson Flow")]
    public List<BrailleLesson> lessons = new List<BrailleLesson>();
    public float delayAfterVoice = 0.35f;
    public float noAudioFallbackDelay = 2f;
    [Tooltip("Pause between story lines. QuizManager6 reads this value when it plays the story.")]
    public float delayBetweenStoryLines = 0.5f;

    [Header("Debug")]
    public bool logDebug = true;

    private Coroutine flowRoutine;

    private void Awake()
    {
        if (quizManager == null)
            quizManager = GetComponent<QuizManager6>();

        if (voiceAudioSource != null)
        {
            voiceAudioSource.playOnAwake = false;
            voiceAudioSource.loop = false;
        }
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("LessonManager6 started.");

        if (quizManager == null)
        {
            Debug.LogError("[LessonManager6] No QuizManager6 assigned/found - quiz flow cannot run.");
            return;
        }

        RunFlow(BeginSceneFlow());
    }

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        flowRoutine = StartCoroutine(routine);
    }

    private IEnumerator BeginSceneFlow()
    {
        yield return PlayIntroLessonPages();
        yield return WaitUnscaled(delayAfterVoice);

        yield return PlayWelcomeAndLetsLearn();

        StartQuiz();
    }

    private IEnumerator PlayIntroLessonPages()
    {
        if (introLessonPages == null) yield break;

        foreach (IntroLessonPage page in introLessonPages)
        {
            if (page == null) continue;
            if (string.IsNullOrWhiteSpace(page.pageText) && page.pageAudio == null) continue;

            yield return PlayVoiceLine(page.pageText, page.pageAudio, noAudioFallbackDelay);
            yield return WaitUnscaled(delayBetweenIntroPages);
        }
    }

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        yield return PlayVoiceLine(welcomeMessage, welcomeAudio, noAudioFallbackDelay);
        yield return WaitUnscaled(delayAfterVoice);

        yield return PlayVoiceLine(letsLearnMessage, letsLearnAudio, noAudioFallbackDelay);
        yield return WaitUnscaled(delayAfterVoice);
    }

    private void StartQuiz()
    {
        if (quizManager == null)
        {
            Debug.LogWarning("[LessonManager6] No QuizManager6 assigned - cannot start the quiz.");
            return;
        }

        quizManager.StartQuiz(0);
    }

    private IEnumerator WaitUnscaled(float duration)
    {
        if (duration <= 0f)
            yield break;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private IEnumerator PlayVoiceLine(string debugMessage, AudioClip clip, float fallbackWait)
    {
        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Lesson6 VO] {debugMessage}");

        if (voiceAudioSource != null && (clip != null || voiceAudioSource.isPlaying))
        {
            if (clip != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.loop = false;
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();

                float grace = 0f;
                while (!voiceAudioSource.isPlaying && grace < 1f)
                {
                    grace += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            while (voiceAudioSource.isPlaying)
                yield return null;
        }
        else if (fallbackWait > 0f)
        {
            yield return WaitUnscaled(fallbackWait);
        }
    }
}