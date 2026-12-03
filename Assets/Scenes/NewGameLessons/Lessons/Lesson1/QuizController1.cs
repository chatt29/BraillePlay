using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

public class QuizController1 : MonoBehaviour
{
    [Serializable]
    public class BrailleLesson
    {
        [Header("Identity")]
        public string displayLabel;

        [TextArea(2, 4)]
        public string categoryLabel = "BRAILLE";

        [Header("Messages (authoring notes only)")]
        [TextArea(2, 4)]
        public string promptMessage;

        [TextArea(2, 4)]
        public string successMessage;

        [TextArea(2, 4)]
        public string wrongMessage;

        [Header("Audio")]
        public AudioClip introAudio;
        public AudioClip instructionAudio;
        public AudioClip successAudio;
        public AudioClip repeatAudio;

        [Header("Sound Identification")]
        public bool useSoundQuestion = false;
        public AudioClip soundEffectAudio;
        public AudioClip soundQuestionAudio;
        public bool correctAnswerIsTrue = true;

        [Header("Support After Mistakes")]
        [TextArea(2, 4)]
        public string supportMessage;

        public AudioClip supportAudio;
    }

    private enum QuizStage
    {
        None,
        LessonPrompt,
        SoundQuestion,
        Finished
    }

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;
    [Tooltip("Played AFTER the score and high score: 'Press Repeat to play again or Next to finish.'")]
    public AudioClip repeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Scene Text (authoring notes only)")]
    [TextArea(2, 5)]
    public string completedMessage = "Great job! You finished the lesson.";

    [TextArea(2, 5)]
    public string repeatQuestionMessage = "You finished the lesson. Do you want to repeat again? Press Repeat to play again or Next to finish.";

    [Header("Back To Main Menu")]
    [Tooltip("Only used if no QuizResultReporter is assigned. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional cue, e.g. 'Going back to the main menu.' Played after confirming stop on long press.")]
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

    [Header("Lesson Flow")]
    public List<BrailleLesson> lessons = new List<BrailleLesson>();
    public float delayAfterVoice = 0.35f;
    [FormerlySerializedAs("noAudioTextDelay")]
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "BrailleSoundsAroundHighScore";

    [Header("Debug")]
    public bool logDebug = true;

    private int currentLessonIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private QuizStage currentStage = QuizStage.None;
    private bool quizStarted = false;
    private bool lessonActive = false;
    private bool sceneFinished = false;
    private bool waitingForRepeatChoice = false;
    private bool waitingForSoundQuestion = false;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool hasSavedInterruptedVoice = false;

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleYesOrNextEvent;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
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

        if (!quizStarted && voiceAudioSource != null && voiceAudioSource.isPlaying)
        {
            voiceAudioSource.Stop();
        }
    }

    private void Update()
    {
        if (!quizStarted)
            return;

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

            if (Input.GetKeyDown(backKey))
            {
                ResumePausedAudioFromBackspace();
                return;
            }

            return;
        }

        HandleBackKeyHold();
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
            CaptureAndPauseVoice();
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
                ResumeInterruptedVoiceIfAny();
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

    public void StartQuiz(int startIndex)
    {
        enabled = true;
        quizStarted = true;
        TrySubscribeBackDetector();

        if (logDebug)
            Debug.Log("QuizController1 starting quiz.");

        returningToMenu = false;
        waitingForStopConfirmation = false;
        waitingForRepeatChoice = false;
        SetStopConfirmPanelActive(false);

        ResetQuizScore();
        StartLesson(startIndex);
    }

    private void ResetQuizScore()
    {
        totalWrongCount = 0;
        totalScore = fixedScore;
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
    }

    private void AddMistake()
    {
        totalWrongCount++;

        int interval = Mathf.Max(1, mistakesBeforeSupport);
        int deductions = totalWrongCount / interval;
        totalScore = Mathf.Max(0, fixedScore - (deductions * deductionPerMistake));
    }

    private void SaveHighScoreIfNeeded()
    {
        if (totalScore > highScore)
        {
            highScore = totalScore;
            PlayerPrefs.SetInt(highScoreKey, highScore);
            PlayerPrefs.Save();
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

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private bool IsSystemPromptClip(AudioClip clip)
    {
        return clip == null || clip == stopLessonPromptAudio || clip == stayLessonAudio || clip == backToMenuAudio;
    }

    private void CaptureAndPauseVoice()
    {
        if (voiceAudioSource != null && voiceAudioSource.clip != null)
        {
            if (!hasSavedInterruptedVoice && !IsSystemPromptClip(voiceAudioSource.clip))
            {
                float maxTime = Mathf.Max(0f, voiceAudioSource.clip.length - 0.05f);
                interruptedVoiceClip = voiceAudioSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceAudioSource.time, 0f, maxTime);
                hasSavedInterruptedVoice = true;
            }
            voiceAudioSource.Pause();
        }
    }

    private void ClearInterruptedVoice()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        hasSavedInterruptedVoice = false;
    }

    private bool TryResumeInterruptedVoice(out float remainingDuration)
    {
        remainingDuration = 0f;

        if (!hasSavedInterruptedVoice || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedVoice();
            return false;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float clipLength = Mathf.Max(0.1f, clipToResume.length);
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipLength - 0.05f));
        remainingDuration = Mathf.Max(0.1f, clipLength - timeToResume);
        ClearInterruptedVoice();

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clipToResume;
        voiceAudioSource.time = timeToResume;
        voiceAudioSource.Play();
        return true;
    }

    private void ResumeInterruptedVoiceIfAny()
    {
        TryResumeInterruptedVoice(out _);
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
        ClearInterruptedVoice();
        StopVoice();

        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source != voiceAudioSource)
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

    private void StartLesson(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= lessons.Count)
        {
            RunFlow(FinalizeQuizCompletion());
            return;
        }

        currentLessonIndex = index;
        currentMistakeCount = 0;
        lessonActive = true;
        sceneFinished = false;
        waitingForRepeatChoice = false;
        waitingForSoundQuestion = false;
        currentStage = QuizStage.LessonPrompt;

        if (logDebug)
            Debug.Log($"Starting quiz item {currentLessonIndex}: {lessons[currentLessonIndex].displayLabel}");

        RunFlow(PlayLessonFromBeginning(lessons[currentLessonIndex]));
    }

    private IEnumerator PlayLessonFromBeginning(BrailleLesson lesson)
    {
        currentStage = QuizStage.LessonPrompt;
        yield return ShowPromptMessage(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (lesson.useSoundQuestion)
            yield return AskSoundQuestion(lesson);
    }

    private IEnumerator ShowPromptMessage(BrailleLesson lesson)
    {
        yield return PlayVoiceClipSequence(noAudioFallbackDelay, lesson.introAudio, lesson.instructionAudio);
    }

    private IEnumerator AskSoundQuestion(BrailleLesson lesson)
    {
        currentStage = QuizStage.SoundQuestion;
        waitingForSoundQuestion = true;

        if (lesson.soundEffectAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = lesson.soundEffectAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            yield return WaitUntilClipFinishes(lesson.soundEffectAudio, lesson.soundEffectAudio.length);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return new WaitForSeconds(delayAfterVoice);

        yield return PlayVoiceClip(lesson.soundQuestionAudio, noAudioFallbackDelay);
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!quizStarted || returningToMenu || waitingForStopConfirmation || !lessonActive || sceneFinished || waitingForRepeatChoice)
            return;

        if (waitingForSoundQuestion)
            HandleSoundQuestion(submittedPattern);
    }

    private void HandleSoundQuestion(string pattern)
    {
        if (!waitingForSoundQuestion || returningToMenu || waitingForStopConfirmation) return;

        bool userAnswer;

        if (pattern == "100000") userAnswer = true;
        else if (pattern == "010000") userAnswer = false;
        else return;

        BrailleLesson lesson = lessons[currentLessonIndex];
        waitingForSoundQuestion = false;

        if (userAnswer == lesson.correctAnswerIsTrue)
        {
            currentMistakeCount = 0;
            lessonActive = false;

            RunFlow(HandleCorrectAnswer(lesson));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleSupportThenRetry(lesson));
            else
                RunFlow(HandleWrongAnswer(lesson));
        }
    }

    private IEnumerator HandleCorrectAnswer(BrailleLesson lesson)
    {
        SaveHighScoreIfNeeded();

        AudioClip clip = lesson.successAudio != null ? lesson.successAudio : genericCorrectAudio;

        yield return PlayVoiceClip(clip, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLesson(currentLessonIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(BrailleLesson lesson)
    {
        yield return PlayVoiceClip(genericTryAgainAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskSoundQuestion(lesson);
    }

    private IEnumerator HandleSupportThenRetry(BrailleLesson lesson)
    {
        yield return PlayVoiceClip(lesson.supportAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return AskSoundQuestion(lesson);
    }

    private void HandleRepeat()
    {
        if (!quizStarted || returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            StopVoice();
            StartQuiz(0);
            return;
        }

        if (!lessonActive)
            return;

        if (sceneFinished || currentLessonIndex < 0 || currentLessonIndex >= lessons.Count)
            return;

        BrailleLesson lesson = lessons[currentLessonIndex];

        lessonActive = true;
        waitingForSoundQuestion = false;
        currentMistakeCount = 0;

        RunFlow(PlayLessonFromBeginning(lesson));
    }

    private void HandleNext()
    {
        if (!quizStarted || !waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        if (logDebug)
            Debug.Log("[QuizController1] Next pressed at end of quiz.");

        returningToMenu = true;
        waitingForRepeatChoice = false;

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        ReturnToMenu();
    }

    private void HandleLongPressBack()
    {
        if (!quizStarted)
            return;

        RequestStopLessonConfirmation();
    }

    public void RequestStopLessonConfirmation()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        waitingForStopConfirmation = true;
        confirmCooldownTimer = Mathf.Max(0.05f, confirmInputCooldown);
        backHeld = false;
        backHoldTimer = 0f;
        longPressTriggered = false;

        if (logDebug)
            Debug.Log($"[QuizController1] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseVoice();
        PauseOtherAudioSourcesInScene();
        SetStopConfirmPanelActive(true);
        PlayRecordedVoiceOrSystemFallback(stopLessonPromptAudio, stopLessonPromptMessage);
    }

    public void ResumePausedAudioFromBackspace()
    {
        if (returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        backHeld = false;
        backHoldTimer = 0f;
        longPressTriggered = false;

        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController1] Backspace pressed again - continuing paused audio.");

        StopResumeStayRoutine();

        if (voiceAudioSource != null && voiceAudioSource.clip == stopLessonPromptAudio)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = null;
        }

        UnpausePausedAudioSources();

        float remainingDuration;
        bool resumedClip = TryResumeInterruptedVoice(out remainingDuration);
        resumeStayRoutine = StartCoroutine(ContinueAfterResumeFlow(resumedClip ? voiceAudioSource.clip : null, remainingDuration));
    }

    public void ConfirmStopLessonAndGoToMenu()
    {
        if (returningToMenu)
            return;

        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForRepeatChoice = false;
        waitingForSoundQuestion = false;
        lessonActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController1] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StartCoroutine(LongPressBackToMenuFlow());
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController1] Cancelled stop - staying on quiz and continuing audio.");

        StopResumeStayRoutine();
        resumeStayRoutine = StartCoroutine(ContinueAfterStayRoutine());
    }

    private IEnumerator WaitUntilClipFinishes(AudioClip expectedClip, float fallbackRemaining)
    {
        float elapsed = 0f;
        float remainingAtStart = expectedClip != null && voiceAudioSource != null
            ? Mathf.Max(0.1f, expectedClip.length - voiceAudioSource.time)
            : Mathf.Max(0.2f, fallbackRemaining);
        float targetDuration = Mathf.Max(fallbackRemaining, remainingAtStart);
        float safetyLimit = targetDuration + 2.0f;

        while (elapsed < safetyLimit && !waitingForStopConfirmation && !returningToMenu)
        {
            if (voiceAudioSource != null && expectedClip != null)
            {
                if (voiceAudioSource.clip != expectedClip)
                {
                    break;
                }

                bool reachedEnd = voiceAudioSource.time >= Mathf.Max(0f, expectedClip.length - 0.08f);
                if (!voiceAudioSource.isPlaying && (reachedEnd || elapsed >= targetDuration - 0.1f))
                {
                    break;
                }
            }
            else if (elapsed >= targetDuration)
            {
                break;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private IEnumerator ContinueAfterStayRoutine()
    {
        if (stayLessonAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = stayLessonAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            yield return WaitUntilClipFinishes(stayLessonAudio, stayLessonAudio.length);
        }
        else if (TTSManager.Instance != null && !string.IsNullOrEmpty(stayOnLessonMessage))
        {
            TTSManager.Instance.Speak(stayOnLessonMessage);
            yield return new WaitForSeconds(1.2f);
        }

        if (waitingForStopConfirmation || returningToMenu)
            yield break;

        UnpausePausedAudioSources();

        float remainingDuration;
        bool resumedClip = TryResumeInterruptedVoice(out remainingDuration);
        yield return ContinueAfterResumeFlow(resumedClip ? voiceAudioSource.clip : null, remainingDuration);
    }

    private IEnumerator ContinueAfterResumeFlow(AudioClip resumedClip, float remainingDuration)
    {
        if (resumedClip != null)
        {
            yield return WaitUntilClipFinishes(resumedClip, remainingDuration);

            if (waitingForStopConfirmation || returningToMenu)
                yield break;

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (currentStage == QuizStage.Finished || sceneFinished)
        {
            RunFlow(FinalizeQuizCompletion());
        }
        else if (currentLessonIndex >= 0 && currentLessonIndex < lessons.Count)
        {
            BrailleLesson lesson = lessons[currentLessonIndex];
            if (currentStage == QuizStage.SoundQuestion && lesson.useSoundQuestion)
            {
                waitingForSoundQuestion = true;
            }
            else
            {
                RunFlow(PlayLessonFromBeginning(lesson));
            }
        }
    }

    private IEnumerator FinalizeQuizCompletion()
    {
        sceneFinished = true;
        lessonActive = false;
        waitingForSoundQuestion = false;
        waitingForRepeatChoice = false;
        currentStage = QuizStage.Finished;

        SaveHighScoreIfNeeded();

        yield return PlayVoiceClip(genericCompletedAudio, noAudioFallbackDelay);
        yield return PlayFinalScoreAudio();

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForRepeatChoice = true;
        yield return PlayVoiceClip(repeatQuestionAudio, noAudioFallbackDelay);

        while (waitingForRepeatChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;
    }

    private IEnumerator LongPressBackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null)
            yield return PlayVoiceClip(backToMenuAudio, 0f);

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        SaveHighScoreIfNeeded();

        if (resultReporter == null)
            resultReporter = FindFirstObjectByType<QuizResultReporter>();

        Debug.Log($"[QuizController1] ReturnToMenu called. resultReporter assigned={resultReporter != null}, score={totalScore}");

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            Debug.LogWarning("[QuizController1] No QuizResultReporter assigned - loading menu directly.");
            SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        AudioClip finalScoreClip = GetNumberAudio(totalScore);
        AudioClip highScoreClip = GetNumberAudio(highScore);

        yield return PlayVoiceClip(yourScoreIsAudio, 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceClip(finalScoreClip, 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceClip(whileYourHighestScoreIsAudio, 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceClip(highScoreClip, 0f);
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0) return null;
        if (number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private IEnumerator PlayVoiceClip(AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            yield return WaitUntilClipFinishes(clip, clip.length);
        }
        else if (fallbackWait > 0f)
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }

    private IEnumerator PlayVoiceClipSequence(float fallbackWait, params AudioClip[] clips)
    {
        bool playedAny = false;

        if (voiceAudioSource != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;

                playedAny = true;
                voiceAudioSource.Stop();
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();

                yield return WaitUntilClipFinishes(clip, clip.length);
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
    }
}