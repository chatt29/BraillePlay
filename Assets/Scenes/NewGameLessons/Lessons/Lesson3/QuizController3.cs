using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController3 : MonoBehaviour
{
    public enum VolumeAnswer { Loud, Soft }
    public enum PitchAnswer { High, Low }

    [Serializable]
    public class VolumeQuestion
    {
        [TextArea(2, 4)]
        public string promptMessage = "Is the sound it produced loud or soft? Press dot 1 for Loud or dot 2 for Soft.";
        public AudioClip promptAudio;

        public VolumeAnswer correctAnswer = VolumeAnswer.Loud;

        [TextArea(2, 4)] public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)] public string wrongMessage;
        public AudioClip wrongAudio;

        [TextArea(2, 4)] public string supportMessage;
        public AudioClip supportAudio;
    }

    [Serializable]
    public class PitchQuestion
    {
        [TextArea(2, 4)]
        public string promptMessage = "Does the instrument produce a high-pitch sound or a low-pitch sound? Press dot 1 for High Pitch or dot 2 for Low Pitch.";
        public AudioClip promptAudio;

        public PitchAnswer correctAnswer = PitchAnswer.High;

        [TextArea(2, 4)] public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)] public string wrongMessage;
        public AudioClip wrongAudio;

        [TextArea(2, 4)] public string supportMessage;
        public AudioClip supportAudio;
    }

    private enum QuestionStage { None, Question1, Question2 }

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

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Scene Text (kept for logging / future captioning use)")]
    [TextArea(2, 5)] public string completedMessage = "Great job! You finished the lesson.";
    [TextArea(2, 5)]
    public string repeatQuestionMessage =
        "You finished the lesson. Do you want to repeat again? Press Repeat to play again or Next to finish.";

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "InstrumentSoundsHighScore";

    [Header("Back To Main Menu & Long-Press")]
    [Tooltip("Only used if no QuizResultReporter is assigned. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional cue, e.g. 'Going back to the main menu.' Played only when Back is pressed.")]
    public AudioClip backToMenuAudio;
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float noAudioTextDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    public event Action OnLessonQuestionsComplete;
    public event Action OnQuizRepeatRequested;

    public bool LessonActive { get; private set; }
    public bool WaitingForRepeatChoice { get; private set; }

    public int TotalScore => totalScore;
    public int HighScore => highScore;
    public int TotalWrongCount => totalWrongCount;

    private LessonController3WithBack.InstrumentLesson currentLesson;
    private QuestionStage currentStage = QuestionStage.None;
    private bool waitingForChoiceAnswer = false;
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

    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnBack += HandleBack;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnBack -= HandleBack;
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

    private void HandleBackKeyHold()
    {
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
            Debug.Log($"[QuizController3] {stopLessonPromptMessage}");

        StopResumeStayRoutine();
        StopFlow();
        CaptureAndPauseVoice();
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
        WaitingForRepeatChoice = false;
        waitingForChoiceAnswer = false;
        LessonActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController3] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();
        StartCoroutine(BackToMenuFlow());
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController3] Cancelled stop - staying on quiz and continuing audio.");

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
        ResumeInterruptedVoiceIfAny();
    }

    private void CaptureAndPauseVoice()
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

    private void ClearInterruptedVoice()
    {
        interruptedVoiceClip = null;
        interruptedVoiceTime = 0f;
        wasVoicePlayingBeforePrompt = false;
    }

    private void ResumeInterruptedVoiceIfAny()
    {
        if (!wasVoicePlayingBeforePrompt || interruptedVoiceClip == null || voiceAudioSource == null)
        {
            ClearInterruptedVoice();
            return;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        ClearInterruptedVoice();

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

    public void ResetQuizScore()
    {
        totalWrongCount = 0;
        totalScore = fixedScore;
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
    }

    private void AddMistake()
    {
        totalWrongCount++;
        int deductions = totalWrongCount / 3;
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

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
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

    public void BeginQuestions(LessonController3WithBack.InstrumentLesson lesson)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        currentLesson = lesson;
        currentMistakeCount = 0;
        currentStage = QuestionStage.None;
        waitingForChoiceAnswer = false;
        LessonActive = true;

        if (logDebug)
            Debug.Log($"QuizController3 beginning questions for: {lesson.displayLabel}");

        RunFlow(AskQuestion1());
    }

    private IEnumerator AskQuestion1()
    {
        currentStage = QuestionStage.Question1;
        waitingForChoiceAnswer = true;

        yield return PlayClipAndWait(currentLesson.volumeQuestion.promptAudio, noAudioTextDelay);
    }

    private void HandleQuestion1Answer(string pattern)
    {
        VolumeAnswer? selected = MapDotToVolumeAnswer(pattern);
        if (selected == null) return;

        waitingForChoiceAnswer = false;

        if (selected.Value == currentLesson.volumeQuestion.correctAnswer)
        {
            currentMistakeCount = 0;
            RunFlow(HandleQuestion1Correct());
        }
        else
        {
            currentMistakeCount++;
            AddMistake();

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleQuestion1Support());
            else
                RunFlow(HandleQuestion1Wrong());
        }
    }

    private IEnumerator HandleQuestion1Correct()
    {
        AudioClip clip = currentLesson.volumeQuestion.successAudio != null
            ? currentLesson.volumeQuestion.successAudio
            : genericCorrectAudio;

        yield return PlayClipAndWait(clip, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentMistakeCount = 0;
        yield return AskQuestion2();
    }

    private IEnumerator HandleQuestion1Wrong()
    {
        AudioClip clip = currentLesson.volumeQuestion.wrongAudio != null
            ? currentLesson.volumeQuestion.wrongAudio
            : genericTryAgainAudio;

        yield return PlayClipAndWait(clip, noAudioTextDelay);
        yield return AskQuestion1();
    }

    private IEnumerator HandleQuestion1Support()
    {
        yield return PlayClipAndWait(currentLesson.volumeQuestion.supportAudio, noAudioTextDelay);

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return AskQuestion1();
    }

    private IEnumerator AskQuestion2()
    {
        currentStage = QuestionStage.Question2;
        waitingForChoiceAnswer = true;

        yield return PlayClipAndWait(currentLesson.pitchQuestion.promptAudio, noAudioTextDelay);
    }

    private void HandleQuestion2Answer(string pattern)
    {
        PitchAnswer? selected = MapDotToPitchAnswer(pattern);
        if (selected == null) return;

        waitingForChoiceAnswer = false;

        if (selected.Value == currentLesson.pitchQuestion.correctAnswer)
        {
            currentMistakeCount = 0;
            LessonActive = false;
            RunFlow(HandleQuestion2Correct());
        }
        else
        {
            currentMistakeCount++;
            AddMistake();

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleQuestion2Support());
            else
                RunFlow(HandleQuestion2Wrong());
        }
    }

    private IEnumerator HandleQuestion2Correct()
    {
        SaveHighScoreIfNeeded();

        AudioClip clip = currentLesson.pitchQuestion.successAudio != null
            ? currentLesson.pitchQuestion.successAudio
            : genericCorrectAudio;

        yield return PlayClipAndWait(clip, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        OnLessonQuestionsComplete?.Invoke();
    }

    private IEnumerator HandleQuestion2Wrong()
    {
        AudioClip clip = currentLesson.pitchQuestion.wrongAudio != null
            ? currentLesson.pitchQuestion.wrongAudio
            : genericTryAgainAudio;

        yield return PlayClipAndWait(clip, noAudioTextDelay);
        yield return AskQuestion2();
    }

    private IEnumerator HandleQuestion2Support()
    {
        yield return PlayClipAndWait(currentLesson.pitchQuestion.supportAudio, noAudioTextDelay);

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return AskQuestion2();
    }

    private VolumeAnswer? MapDotToVolumeAnswer(string pattern)
    {
        if (pattern == "100000") return VolumeAnswer.Loud;
        if (pattern == "010000") return VolumeAnswer.Soft;
        return null;
    }

    private PitchAnswer? MapDotToPitchAnswer(string pattern)
    {
        if (pattern == "100000") return PitchAnswer.High;
        if (pattern == "010000") return PitchAnswer.Low;
        return null;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!waitingForChoiceAnswer || waitingForStopConfirmation || returningToMenu)
            return;

        switch (currentStage)
        {
            case QuestionStage.Question1:
                HandleQuestion1Answer(submittedPattern);
                break;
            case QuestionStage.Question2:
                HandleQuestion2Answer(submittedPattern);
                break;
        }
    }

    private void HandleBack()
    {
        if (!WaitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        WaitingForRepeatChoice = false;

        RunFlow(BackToMenuFlow());
    }

    public void FinalizeQuiz()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        LessonActive = false;
        returningToMenu = false;
        SaveHighScoreIfNeeded();

        RunFlow(FinalizeSceneCompletion());
    }

    private IEnumerator FinalizeSceneCompletion()
    {
        yield return PlayClipAndWait(genericCompletedAudio, noAudioTextDelay);
        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        WaitingForRepeatChoice = true;
        yield return PlayClipAndWait(repeatQuestionAudio, noAudioTextDelay);

        while (WaitingForRepeatChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;
    }

    public void ConfirmRepeatChoice()
    {
        if (!WaitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        WaitingForRepeatChoice = false;
        StopFlow();
        StopVoice();

        ResetQuizScore();
        OnQuizRepeatRequested?.Invoke();
    }

    public void ConfirmFinishChoice()
    {
        if (!WaitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        returningToMenu = true;
        WaitingForRepeatChoice = false;
        StopFlow();
        StopVoice();

        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        StopVoice();

        if (backToMenuAudio != null)
            yield return PlayClipAndWait(backToMenuAudio, 0f);

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        SaveHighScoreIfNeeded();

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            Debug.LogWarning("[QuizController3] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        AudioClip finalScoreClip = GetNumberAudio(totalScore);
        AudioClip highScoreClip = GetNumberAudio(highScore);

        if (yourScoreIsAudio != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = yourScoreIsAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                yield return null;
        }

        if (returningToMenu || waitingForStopConfirmation) yield break;

        if (finalScoreClip != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = finalScoreClip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                yield return null;
        }

        if (returningToMenu || waitingForStopConfirmation) yield break;

        if (whileYourHighestScoreIsAudio != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = whileYourHighestScoreIsAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                yield return null;
        }

        if (returningToMenu || waitingForStopConfirmation) yield break;

        if (highScoreClip != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = highScoreClip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                yield return null;
        }
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0) return null;
        if (number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }
}