using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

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

    private enum FlowStage
    {
        LessonPages,
        LessonChoiceWait,
        IntroAndInstrumentLesson,
        Finished
    }

    [Header("Companion Script")]
    public QuizController3 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioSource sfxAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    [FormerlySerializedAs("lessonChoiceAudio")]
    public AudioClip repeatLessonAudio;

    [Header("Back & Long-Press Scene")]
    [Tooltip("Scene loaded when user confirms stopping the lesson on long press. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional audio cue played right before returning to the game menu after confirmation.")]
    public AudioClip backToMenuAudio;
    public KeyCode backKey = KeyCode.Backspace;

    [Tooltip("Seconds Backspace must be held to trigger the stop-lesson prompt.")]
    public float longPressDuration = 1.5f;

    [Header("Long-Press Stop Lesson Prompt")]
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

    private FlowStage currentFlowStage = FlowStage.LessonPages;
    private int currentLessonPageIndex = 0;
    private int currentLessonIndex = -1;

    private bool waitingForLessonChoice = false;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioSource interruptedAudioSource = null;
    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool hasInterruptedVoice = false;

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private void OnEnable()
    {
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleYesOrNextEvent;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleYesOrNextEvent;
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

        currentFlowStage = FlowStage.LessonPages;
        currentLessonPageIndex = 0;
        RunFlow(BeginSceneFlow(0, false));
    }

    private void OnDestroy()
    {
        if (quizController != null)
        {
            quizController.OnLessonQuestionsComplete -= HandleLessonQuestionsComplete;
            quizController.OnQuizRepeatRequested -= HandleQuizRepeatRequested;
        }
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

    private void StopRepeatLessonAudioEverywhere()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip == repeatLessonAudio)
        {
            if (interruptedVoiceClip == repeatLessonAudio)
            {
                ClearInterruptedAudio();
            }

            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source.clip == repeatLessonAudio)
            {
                source.Stop();
                pausedSources.Remove(source);
            }
        }
    }

    private void HandleBackKeyHold()
    {
        if (waitingForStopConfirmation || returningToMenu)
            return;

        if (Input.GetKeyDown(backKey))
        {
            backHeld = true;
            backHoldTimer = 0f;
            longPressTriggered = false;
            CaptureAndPauseAudio();
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopRepeatLessonAudioEverywhere();
        }

        if (Input.GetKey(backKey))
        {
            PauseOtherAudioSourcesInScene(recordPlayingSources: true);
            StopRepeatLessonAudioEverywhere();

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

    private void HandleYesOrNextEvent()
    {
        if (returningToMenu)
            return;

        if (waitingForStopConfirmation)
        {
            if (confirmCooldownTimer <= 0f)
            {
                ConfirmStopLessonAndGoToMenu();
            }
            return;
        }

        HandleNext();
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

    private void CaptureAndPauseAudio()
    {
        if (hasInterruptedVoice)
            return;

        if (voiceAudioSource != null && voiceAudioSource.clip != null)
        {
            float maxTime = Mathf.Max(0f, voiceAudioSource.clip.length - 0.05f);
            interruptedAudioSource = voiceAudioSource;
            interruptedVoiceClip = voiceAudioSource.clip;
            interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, maxTime);
            hasInterruptedVoice = true;
            voiceAudioSource.Pause();
            return;
        }

        if (sfxAudioSource != null && sfxAudioSource.clip != null)
        {
            float maxTime = Mathf.Max(0f, sfxAudioSource.clip.length - 0.05f);
            interruptedAudioSource = sfxAudioSource;
            interruptedVoiceClip = sfxAudioSource.clip;
            interruptedVoiceTime = Mathf.Clamp(sfxAudioSource.time, 0f, maxTime);
            hasInterruptedVoice = true;
            sfxAudioSource.Pause();
        }
    }

    private void ClearInterruptedAudio()
    {
        interruptedAudioSource = null;
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        hasInterruptedVoice = false;
    }

    private bool TryResumeInterruptedAudio(out float remainingDuration, out AudioClip resumedClipRef, out AudioSource resumedSourceRef)
    {
        remainingDuration = 0f;
        resumedClipRef = null;
        resumedSourceRef = null;

        if (!hasInterruptedVoice || interruptedVoiceClip == null || interruptedAudioSource == null)
        {
            ClearInterruptedAudio();
            return false;
        }

        AudioSource targetSource = interruptedAudioSource;
        AudioClip clipToResume = interruptedVoiceClip;
        float startTime = interruptedVoiceTime;

        if (clipToResume.length - startTime < 0.2f)
        {
            startTime = 0f;
        }
        else
        {
            startTime = Mathf.Clamp(startTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        }

        remainingDuration = Mathf.Max(0.1f, clipToResume.length - startTime);
        resumedClipRef = clipToResume;
        resumedSourceRef = targetSource;
        ClearInterruptedAudio();

        targetSource.Stop();
        targetSource.clip = clipToResume;
        targetSource.time = startTime;
        targetSource.Play();
        return true;
    }

    private void ResumeInterruptedAudioIfAny()
    {
        TryResumeInterruptedAudio(out _, out _, out _);
    }

    private void PauseOtherAudioSourcesInScene(bool recordPlayingSources)
    {
        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceAudioSource || source == sfxAudioSource)
                continue;

            if (source.isPlaying)
            {
                if (recordPlayingSources && !pausedSources.Contains(source))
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
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        if (sfxAudioSource != null)
        {
            sfxAudioSource.Stop();
            sfxAudioSource.clip = null;
        }

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source != voiceAudioSource && source != sfxAudioSource)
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

    private TTSManager EnsureTTSManager()
    {
        if (TTSManager.Instance != null)
            return TTSManager.Instance;

        TTSManager existing = FindFirstObjectByType<TTSManager>();
        if (existing != null)
            return existing;

        GameObject ttsObj = new GameObject("TTSManager_RuntimeFallback");
        ttsObj.transform.SetParent(null);
        DontDestroyOnLoad(ttsObj);
        TTSManager created = ttsObj.AddComponent<TTSManager>();
        created.dontDestroyOnLoad = true;
        return created;
    }

    private void SpeakTextSafely(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        TTSManager tts = EnsureTTSManager();
        if (tts != null)
        {
            tts.Speak(message);
        }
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

        SpeakTextSafely(systemFallbackText);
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

    private void StopResumeStayRoutine()
    {
        if (resumeStayRoutine != null)
        {
            StopCoroutine(resumeStayRoutine);
            resumeStayRoutine = null;
        }
    }

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        waitingForLessonChoice = false;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);

        if (logDebug)
            Debug.Log($"[LessonController3WithBack] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseAudio();
        PauseOtherAudioSourcesInScene(recordPlayingSources: true);
        StopRepeatLessonAudioEverywhere();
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
        else if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
        }
        else
        {
            SceneManager.LoadScene("GameMenu");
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

            float stayElapsed = 0f;
            while (stayElapsed < stayLessonAudio.length && !waitingForStopConfirmation && !returningToMenu)
            {
                stayElapsed += Time.deltaTime;
                yield return null;
            }
        }
        else if (!string.IsNullOrEmpty(stayOnLessonMessage))
        {
            SpeakTextSafely(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();

        float remainingDuration;
        AudioClip resumedClipRef;
        AudioSource resumedSourceRef;
        bool resumedClip = TryResumeInterruptedAudio(out remainingDuration, out resumedClipRef, out resumedSourceRef);

        if (resumedClip && resumedSourceRef != null)
        {
            float resumeElapsed = 0f;
            float maxWait = Mathf.Max(0.1f, remainingDuration + 0.15f);
            while ((resumedSourceRef.isPlaying || resumeElapsed < 0.08f) &&
                   resumeElapsed < maxWait &&
                   !waitingForStopConfirmation &&
                   !returningToMenu)
            {
                resumeElapsed += Time.deltaTime;
                yield return null;
            }

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (currentFlowStage == FlowStage.LessonPages)
        {
            int nextPageIndex = resumedClip ? currentLessonPageIndex + 1 : currentLessonPageIndex;
            RunFlow(BeginSceneFlow(nextPageIndex, false));
        }
        else if (currentFlowStage == FlowStage.LessonChoiceWait)
        {
            if (resumedClip && resumedClipRef == repeatLessonAudio)
            {
                waitingForLessonChoice = true;
                while (waitingForLessonChoice && !returningToMenu && !waitingForStopConfirmation)
                    yield return null;

                if (!returningToMenu && !waitingForStopConfirmation && currentFlowStage == FlowStage.LessonChoiceWait)
                {
                    currentFlowStage = FlowStage.IntroAndInstrumentLesson;
                    RunFlow(StartQuizAfterLesson());
                }
            }
            else
            {
                waitingForLessonChoice = true;
                RunFlow(PlayClipAndWait(repeatLessonAudio, noAudioTextDelay));
            }
        }
        else if (currentFlowStage == FlowStage.IntroAndInstrumentLesson)
        {
            if (currentLessonIndex >= 0 && currentLessonIndex < lessons.Count)
            {
                InstrumentLesson activeLesson = lessons[currentLessonIndex];
                bool skipIntro = resumedClip && resumedClipRef == activeLesson.introductionAudio;
                bool skipSfx = resumedClip && resumedClipRef == activeLesson.instrumentSoundEffect;
                RunFlow(PlayLessonFromBeginning(activeLesson, skipIntro, skipSfx));
            }
            else
            {
                RunFlow(StartQuizAfterLesson());
            }
        }
        else
        {
            StartLesson(0);
        }
    }

    private IEnumerator BeginSceneFlow(int startPageIndex, bool skipCurrentPageAudioOnce)
    {
        waitingForLessonChoice = false;

        if (currentFlowStage == FlowStage.LessonPages)
        {
            yield return PlayLessonPagesFlow(startPageIndex, skipCurrentPageAudioOnce);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        if (currentFlowStage == FlowStage.IntroAndInstrumentLesson)
        {
            if (currentLessonIndex >= 0 && currentLessonIndex < lessons.Count)
            {
                yield return PlayLessonFromBeginning(lessons[currentLessonIndex], false, false);
            }
            else
            {
                yield return StartQuizAfterLesson();
            }

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        if (currentFlowStage != FlowStage.Finished)
        {
            currentFlowStage = FlowStage.Finished;
            StartLesson(0);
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

            float elapsed = 0f;
            float maxDuration = Mathf.Max(0.05f, clip.length + 0.1f);
            while ((voiceAudioSource.isPlaying || elapsed < 0.08f) &&
                   elapsed < maxDuration &&
                   !waitingForStopConfirmation &&
                   !returningToMenu)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }

    private IEnumerator PlayLessonPagesFlow(int startIndex = 0, bool skipCurrentPageAudioOnce = false)
    {
        currentFlowStage = FlowStage.LessonPages;

        for (int i = Mathf.Clamp(startIndex, 0, lessonPages.Count); i < lessonPages.Count; i++)
        {
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            currentLessonPageIndex = i;
            LessonPage page = lessonPages[i];

            if (logDebug)
                Debug.Log($"Lesson page: {page.title}");

            bool skipAudioThisIteration = (i == startIndex && skipCurrentPageAudioOnce);
            if (!skipAudioThisIteration)
            {
                yield return PlayClipAndWait(page.lessonAudio, noAudioTextDelay);
            }

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentFlowStage = FlowStage.LessonChoiceWait;
        waitingForLessonChoice = true;
        yield return PlayClipAndWait(repeatLessonAudio, noAudioTextDelay);

        while (waitingForLessonChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;

        if (!returningToMenu && !waitingForStopConfirmation && currentFlowStage == FlowStage.LessonChoiceWait)
        {
            currentFlowStage = FlowStage.IntroAndInstrumentLesson;
        }
    }

    private IEnumerator StartQuizAfterLesson()
    {
        currentFlowStage = FlowStage.IntroAndInstrumentLesson;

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
            currentFlowStage = FlowStage.Finished;
            quizController?.FinalizeQuiz();
            return;
        }

        currentFlowStage = FlowStage.IntroAndInstrumentLesson;
        currentLessonIndex = index;

        if (logDebug)
            Debug.Log($"Starting lesson {currentLessonIndex}: {lessons[currentLessonIndex].displayLabel}");

        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex], false, false));
    }

    private IEnumerator PlayLessonFromBeginning(InstrumentLesson lesson, bool skipIntroAudio, bool skipInstrumentSfx)
    {
        currentFlowStage = FlowStage.IntroAndInstrumentLesson;

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (!skipIntroAudio && (!string.IsNullOrWhiteSpace(lesson.introductionMessage) || lesson.introductionAudio != null))
        {
            yield return PlayClipAndWait(lesson.introductionAudio, noAudioTextDelay);
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (!skipInstrumentSfx)
        {
            yield return PlayInstrumentSound(lesson);
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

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

        float elapsed = 0f;
        float maxDuration = Mathf.Max(0.05f, lesson.instrumentSoundEffect.length + 0.1f);
        while ((source.isPlaying || elapsed < 0.08f) &&
               elapsed < maxDuration &&
               !waitingForStopConfirmation &&
               !returningToMenu)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private void HandleLessonQuestionsComplete()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        StartLesson(currentLessonIndex + 1);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            currentFlowStage = FlowStage.LessonPages;
            currentLessonPageIndex = 0;
            RunFlow(BeginSceneFlow(0, false));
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

        currentFlowStage = FlowStage.IntroAndInstrumentLesson;
        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex], false, false));
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            currentFlowStage = FlowStage.IntroAndInstrumentLesson;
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
        if (returningToMenu || waitingForStopConfirmation)
            return;

        StartLesson(0);
    }
}