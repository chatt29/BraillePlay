using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LessonController3WithBack : MonoBehaviour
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

    [Serializable]
    public class InstrumentLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [Header("Category Labels (kept for logging / future captioning use)")]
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
        public QuizController3.VolumeQuestion volumeQuestion = new QuizController3.VolumeQuestion();

        [Header("Question 2 - High Pitch or Low Pitch")]
        public QuizController3.PitchQuestion pitchQuestion = new QuizController3.PitchQuestion();
    }

    [Header("Companion Script")]
    public QuizController3 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioSource sfxAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip lessonChoiceAudio;

    [Header("Back & Long-Press")]
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Scene Text (kept for logging / future captioning use)")]
    [TextArea(2, 5)] public string welcomeMessage = "Welcome to Instrument Sounds!";
    [TextArea(2, 5)] public string letsLearnMessage = "Let's identify some sounds.";
    [TextArea(2, 5)]
    public string lessonChoiceMessage =
        "You have finished the lesson pages. Press repeat to repeat them or press next to begin the quiz.";

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Lesson Flow")]
    public List<InstrumentLesson> lessons = new List<InstrumentLesson>();
    public float delayAfterVoice = 0.35f;
    public float noAudioTextDelay = 2f;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentLessonIndex = -1;
    private bool waitingForLessonChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool wasVoicePlayingBeforePrompt = false;

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
        BrailleMapping.OnSubmit -= HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo -= HandleNoEvent;

        UnsubscribeBackDetector();
    }

    private void TrySubscribeBackDetector()
    {
        if (subscribedToBackDetector)
            return;

        if (LongPressBackDetector.Instance != null)
        {
            LongPressBackDetector.Instance.OnLongPressBack += HandleLongPressBack;
            subscribedToBackDetector = true;
        }
    }

    private void UnsubscribeBackDetector()
    {
        if (!subscribedToBackDetector)
            return;

        if (LongPressBackDetector.Instance != null)
        {
            LongPressBackDetector.Instance.OnLongPressBack -= HandleLongPressBack;
        }

        subscribedToBackDetector = false;
    }

    private void Start()
    {
        TrySubscribeBackDetector();
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("LessonController3WithBack started.");

        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete += HandleLessonQuestionsComplete;
            quizController.OnQuizRepeatRequested += HandleQuizRepeatRequested;
        }

        quizController?.ResetQuizScore();
        RunFlow(PlayLessonPages());
    }

    private void Update()
    {
        TrySubscribeBackDetector();

        if (returningToMenu)
            return;

        if (confirmCooldownTimer > 0f)
        {
            confirmCooldownTimer -= Time.unscaledDeltaTime;
        }

        if (waitingForStopConfirmation)
        {
            HandleStopConfirmationInput();
            return;
        }

        HandleBackKeyHold();
    }

    private void OnDestroy()
    {
        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete -= HandleLessonQuestionsComplete;
            quizController.OnQuizRepeatRequested -= HandleQuizRepeatRequested;
        }
    }

    private void HandleBackKeyHold()
    {
        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            CaptureAndPauseAudio();
            PauseOtherAudioSourcesInScene();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene();

            if (backHeld)
            {
                backHoldTimer += Time.unscaledDeltaTime;

                if (!longPressTriggered && backHoldTimer >= longPressDuration)
                {
                    longPressTriggered = true;
                    RequestStopLessonConfirmation();
                }
            }
        }

        if (Input.GetKeyUp(backKey))
        {
            bool wasLongPress = longPressTriggered;

            backHeld = false;
            backHoldTimer = 0f;
            longPressTriggered = false;

            if (!wasLongPress && !waitingForStopConfirmation)
            {
                UnpausePausedAudioSources();
                ResumeInterruptedAudioIfAny();
            }
        }
    }

    private void HandleStopConfirmationInput()
    {
        if (confirmCooldownTimer > 0f)
            return;

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            ConfirmStopLessonAndGoToMenu();
        }
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            CancelStopLessonStay();
        }
    }

    private void HandleConfirmYesEvent()
    {
        if (returningToMenu || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        ConfirmStopLessonAndGoToMenu();
    }

    private void HandleNoEvent()
    {
        if (returningToMenu || !waitingForStopConfirmation || confirmCooldownTimer > 0f)
            return;

        CancelStopLessonStay();
    }

    private void HandleLongPressBack()
    {
        RequestStopLessonConfirmation();
    }

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log($"[LessonController3WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseAudio();
        PauseOtherAudioSourcesInScene();
        SetStopConfirmPanelActive(true);
        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (returningToMenu)
            return;

        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForLessonChoice = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController3WithBack] Confirmed stop lesson - returning to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (quizController != null)
        {
            quizController.enabled = false;
            quizController.ConfirmFinishChoice();
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("GameMenu");
        }
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[LessonController3WithBack] Cancelled stop - staying on lesson and continuing audio.");

        StopResumeStayRoutine();
        resumeStayRoutine = StartCoroutine(ContinueAfterStayRoutine());
    }

    private IEnumerator ContinueAfterStayRoutine()
    {
        if (stayLessonAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = stayLessonAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float elapsed = 0f;
            while (elapsed < stayLessonAudio.length && !waitingForStopConfirmation && !returningToMenu)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
        else if (TTSManager.Instance != null && !string.IsNullOrEmpty(stayOnLessonMessage))
        {
            TTSManager.Instance.Speak(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();
        ResumeInterruptedAudioIfAny();
    }

    private void CaptureAndPauseAudio()
    {
        if (voiceAudioSource != null && voiceAudioSource.isPlaying && voiceAudioSource.clip != null)
        {
            if (!wasVoicePlayingBeforePrompt)
            {
                interruptedVoiceClip = voiceAudioSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, Mathf.Max(0f, interruptedVoiceClip.length - 0.05f));
                wasVoicePlayingBeforePrompt = true;
            }
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedAudio()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        wasVoicePlayingBeforePrompt = false;
    }

    private void ResumeInterruptedAudioIfAny()
    {
        if (!wasVoicePlayingBeforePrompt || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedAudio();
            return;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        ClearInterruptedAudio();

        voiceAudioSource.clip = clipToResume;
        voiceAudioSource.time = timeToResume;
        voiceAudioSource.Play();
    }

    private void PauseOtherAudioSourcesInScene()
    {
        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceAudioSource)
                continue;

            if (source.isPlaying)
            {
                if (!pausedSources.Contains(source))
                {
                    pausedSources.Add(source);
                }

                source.Pause();
            }
        }
    }

    private void StopAllAudioSourcesInScene()
    {
        ClearInterruptedAudio();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (sfxAudioSource != null)
            sfxAudioSource.Stop();

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null)
            {
                source.Stop();
            }
        }

        pausedSources.Clear();
    }

    private void UnpausePausedAudioSources()
    {
        for (int i = 0; i < pausedSources.Count; i++)
        {
            AudioSource source = pausedSources[i];
            if (source != null && source.clip != null)
            {
                source.UnPause();
            }
        }

        pausedSources.Clear();
    }

    private void PlayRecordedVoiceOrSystemFallback(AudioClip recordedClip, string systemFallbackText)
    {
        if (recordedClip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = recordedClip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            return;
        }

        if (TTSManager.Instance != null && !string.IsNullOrEmpty(systemFallbackText))
        {
            TTSManager.Instance.Speak(systemFallbackText);
        }
    }

    private void SetStopConfirmPanelActive(bool active)
    {
        if (stopLessonConfirmPanel != null)
        {
            stopLessonConfirmPanel.SetActive(active);
        }
    }

    private void RunFlow(IEnumerator routine)
    {
        if (returningToMenu)
            return;

        if (flowRoutine != null)
            StopCoroutine(flowRoutine);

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

    private void StopResumeStayRoutine()
    {
        if (resumeStayRoutine != null)
        {
            StopCoroutine(resumeStayRoutine);
            resumeStayRoutine = null;
        }
    }

    private IEnumerator PlayClipAndWait(AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
            {
                yield return null;
            }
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
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return PlayClipAndWait(page.lessonAudio, noAudioTextDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForLessonChoice = true;
        yield return PlayClipAndWait(lessonChoiceAudio, noAudioTextDelay);

        while (waitingForLessonChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;
    }

    private IEnumerator StartQuizAfterLesson()
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(welcomeAudio, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(letsLearnAudio, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLesson(0);
    }

    private void StartLesson(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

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

    private IEnumerator PlayLessonFromBeginning(InstrumentLesson lesson)
    {
        if (!string.IsNullOrWhiteSpace(lesson.introductionMessage) || lesson.introductionAudio != null)
        {
            yield return PlayClipAndWait(lesson.introductionAudio, noAudioTextDelay);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayInstrumentSound(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        quizController?.BeginQuestions(lesson);
    }

    private IEnumerator PlayInstrumentSound(InstrumentLesson lesson)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        AudioSource source = sfxAudioSource != null ? sfxAudioSource : voiceAudioSource;

        if (source == null || lesson.instrumentSoundEffect == null)
            yield break;

        source.Stop();
        source.clip = lesson.instrumentSoundEffect;
        source.time = 0f;
        source.Play();

        while (source.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
        }
    }

    private void HandleLessonQuestionsComplete()
    {
        StartLesson(currentLessonIndex + 1);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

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
        if (returningToMenu || waitingForStopConfirmation)
            return;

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