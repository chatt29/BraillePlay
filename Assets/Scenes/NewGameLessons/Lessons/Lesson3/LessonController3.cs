using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonController3 : MonoBehaviour
{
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

    [Header("Companion Script")]
    public QuizController3 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioSource sfxAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip lessonChoiceAudio;

    [Header("Scene Text (kept for logging / future captioning use)")]
    [TextArea(2, 5)] public string welcomeMessage = "Welcome to Instrument Sounds!";
    [TextArea(2, 5)] public string letsLearnMessage = "Let's identify some sounds.";
    [TextArea(2, 5)]
    public string lessonChoiceMessage =
        "You have finished the lesson pages. Press repeat to repeat them or press next to begin the quiz.";

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Lesson Flow")]
    public List<LessonController3WithBack.InstrumentLesson> lessons = new List<LessonController3WithBack.InstrumentLesson>();
    public float delayAfterVoice = 0.35f;
    public float noAudioTextDelay = 2f;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentLessonIndex = -1;
    private bool waitingForLessonChoice = false;
    private Coroutine flowRoutine;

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
            quizController.OnLessonQuestionsComplete += HandleLessonQuestionsComplete;
            quizController.OnQuizRepeatRequested += HandleQuizRepeatRequested;
        }

        quizController?.ResetQuizScore();
        RunFlow(PlayLessonPages());
    }

    private void OnDestroy()
    {
        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete -= HandleLessonQuestionsComplete;
            quizController.OnQuizRepeatRequested -= HandleQuizRepeatRequested;
        }
    }

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        flowRoutine = StartCoroutine(routine);
    }

    private IEnumerator PlayClipAndWait(AudioClip clip, float fallbackWait)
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

    private IEnumerator PlayLessonPages()
    {
        foreach (LessonPage page in lessonPages)
        {
            yield return PlayClipAndWait(page.lessonAudio, noAudioTextDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        waitingForLessonChoice = true;
        yield return PlayClipAndWait(lessonChoiceAudio, noAudioTextDelay);

        while (waitingForLessonChoice)
            yield return null;
    }

    private IEnumerator StartQuizAfterLesson()
    {
        yield return PlayClipAndWait(welcomeAudio, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayClipAndWait(letsLearnAudio, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        StartLesson(0);
    }

    private void StartLesson(int index)
    {
        if (index < 0 || index >= lessons.Count)
        {
            quizController?.FinalizeQuiz();
            return;
        }

        currentLessonIndex = index;

        if (logDebug)
            Debug.Log($"Starting lesson {currentLessonIndex}: {lessons[currentLessonIndex].displayLabel}");

        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex]));
    }

    private IEnumerator PlayLessonFromBeginning(LessonController3WithBack.InstrumentLesson lesson)
    {
        if (!string.IsNullOrWhiteSpace(lesson.introductionMessage) || lesson.introductionAudio != null)
        {
            yield return PlayClipAndWait(lesson.introductionAudio, noAudioTextDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        yield return PlayInstrumentSound(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        quizController?.BeginQuestions(lesson);
    }

    private IEnumerator PlayInstrumentSound(LessonController3WithBack.InstrumentLesson lesson)
    {
        AudioSource source = sfxAudioSource != null ? sfxAudioSource : voiceAudioSource;

        if (source == null || lesson.instrumentSoundEffect == null)
            yield break;

        source.Stop();
        source.clip = lesson.instrumentSoundEffect;
        source.Play();
        yield return new WaitForSeconds(lesson.instrumentSoundEffect.length);
    }

    private void HandleLessonQuestionsComplete()
    {
        StartLesson(currentLessonIndex + 1);
    }

    private void HandleRepeat()
    {
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            RunFlow(PlayLessonPages());
            return;
        }

        if (quizController != null && quizController.WaitingForRepeatChoice)
        {
            quizController.ConfirmRepeatChoice();
            return;
        }

        if (quizController == null || !quizController.LessonActive)
            return;

        if (currentLessonIndex < 0 || currentLessonIndex >= lessons.Count)
            return;

        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex]));
    }

    private void HandleNext()
    {
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            RunFlow(StartQuizAfterLesson());
            return;
        }

        if (quizController != null && quizController.WaitingForRepeatChoice)
        {
            quizController.ConfirmFinishChoice();
        }
    }

    private void HandleQuizRepeatRequested()
    {
        StartLesson(0);
    }
}