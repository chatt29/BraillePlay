using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

public class LessonController2WithBack : MonoBehaviour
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

    public static event Action OnLogoutRequested;

    [Header("Quiz Link")]
    public QuizController quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    [FormerlySerializedAs("lessonChoiceAudio")]
    public AudioClip repeatLessonAudio;

    [Header("Back & Long-Press Scene")]
    [Tooltip("Scene loaded on short Back press.")]
    public string mainMenuSceneName = "MainMenu";
    public KeyCode backKey = KeyCode.Backspace;

    [Tooltip("Seconds Backspace must be held to trigger long-press navigation.")]
    public float longPressDuration = 1.5f;

    [Tooltip("Scene loaded when Backspace is long-pressed.")]
    public string longPressSceneName = "MainMenuNew";

    [Tooltip("Optional hook called on long-press (e.g., logout or cleanup).")]
    public UnityEvent onLongPress;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [FormerlySerializedAs("noAudioTextDelay")]
    public float noAudioFallbackDelay = 2f;

    [Header("Debug")]
    public bool logDebug = true;

    private bool waitingForLessonChoice = false;
    private bool sessionEnded = false;
    private Coroutine flowRoutine;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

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
        if (logDebug)
            Debug.Log("LessonController2WithBack started.");

        RunFlow(BeginSceneFlow());
    }

    private void Update()
    {
        if (sessionEnded)
            return;

        HandleBackKeyHold();
    }

    private void HandleBackKeyHold()
    {
        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
        }

        if (backHeld && Input.GetKey(backKey))
        {
            backHoldTimer += Time.unscaledDeltaTime;

            if (!longPressTriggered && backHoldTimer >= longPressDuration)
            {
                longPressTriggered = true;
                StopLessonAndGoToLongPressScene();
            }
        }

        if (Input.GetKeyUp(backKey))
        {
            bool wasLongPress = longPressTriggered;

            backHeld = false;
            backHoldTimer = 0f;
            longPressTriggered = false;

            if (!wasLongPress)
            {
                if (logDebug)
                    Debug.Log("[LessonController2WithBack] Short Back pressed.");

                HandleBack();
            }
        }
    }

    public void StopLessonAndGoToLongPressScene()
    {
        if (sessionEnded)
            return;

        sessionEnded = true;
        waitingForLessonChoice = false;

        if (logDebug)
            Debug.Log($"[LessonController2WithBack] Long press detected: loading '{longPressSceneName}'.");

        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (quizController != null)
            quizController.enabled = false;

        enabled = false;

        OnLogoutRequested?.Invoke();
        onLongPress?.Invoke();

        if (!string.IsNullOrWhiteSpace(longPressSceneName))
            SceneManager.LoadScene(longPressSceneName);
    }

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

        flowRoutine = StartCoroutine(routine);
    }

    private IEnumerator BeginSceneFlow()
    {
        waitingForLessonChoice = false;
        yield return PlayLessonPages();
        yield return PlayWelcomeAndLetsLearn();
        StartQuiz();
    }

    private IEnumerator PlayLessonPages()
    {
        foreach (LessonPage page in lessonPages)
        {
            if (sessionEnded)
                yield break;

            if (logDebug)
                Debug.Log($"Lesson page: {page.title}");

            yield return PlayVoiceClip(page.lessonAudio, noAudioFallbackDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (sessionEnded)
            yield break;

        waitingForLessonChoice = true;
        yield return PlayVoiceClip(repeatLessonAudio, noAudioFallbackDelay);

        while (waitingForLessonChoice && !sessionEnded)
            yield return null;
    }

    private IEnumerator PlayWelcomeAndLetsLearn()
    {
        if (sessionEnded)
            yield break;

        yield return PlayVoiceClip(welcomeAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
        yield return PlayVoiceClip(letsLearnAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);
    }

    private IEnumerator StartQuizAfterLesson()
    {
        if (sessionEnded)
            yield break;

        yield return PlayWelcomeAndLetsLearn();
        StartQuiz();
    }

    private void StartQuiz()
    {
        if (sessionEnded)
            return;

        if (quizController == null)
        {
            Debug.LogWarning("[LessonController2WithBack] No QuizController assigned - cannot start the quiz.");
            return;
        }

        enabled = false;
        quizController.StartQuiz(0);
    }

    private void HandleRepeat()
    {
        if (sessionEnded || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        RunFlow(PlayLessonPages());
    }

    private void HandleNext()
    {
        if (sessionEnded || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        RunFlow(StartQuizAfterLesson());
    }

    private void HandleBack()
    {
        if (sessionEnded || !waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        if (flowRoutine != null) StopCoroutine(flowRoutine);
        if (voiceAudioSource != null) voiceAudioSource.Stop();
        SceneManager.LoadScene(mainMenuSceneName);
    }

    private IEnumerator PlayVoiceClip(AudioClip clip, float fallbackWait)
    {
        if (sessionEnded)
            yield break;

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