using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController13 : MonoBehaviour
{
    public enum AnswerChoice { A, B, C }
    public enum TrueFalseChoice { True, False }

    [Serializable]
    public class QuizQuestion
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=A, Dot2=B, Dot3=C)")]
        public AnswerChoice correctAnswer = AnswerChoice.A;

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class TrueFalseQuestion
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=True, Dot2=False)")]
        public TrueFalseChoice correctAnswer = TrueFalseChoice.True;

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class LessonQuiz
    {
        [Tooltip("For your own reference. Order MUST match LessonController13.lessons.")]
        public string lessonName;

        [Header("Multiple Choice (asked first)")]
        public List<QuizQuestion> questions = new List<QuizQuestion>();

        [Header("True or False (asked after Multiple Choice)")]
        public List<TrueFalseQuestion> trueFalseQuestions = new List<TrueFalseQuestion>();

        [Header("Support After Mistakes (lesson-level fallback)")]
        public AudioClip supportAudio;
    }

    [Header("References")]
    public LessonController13WithBack lessonController;
    public QuizResultReporter resultReporter;

    [Header("Quiz Data (one entry per lesson, same order as LessonController13.lessons)")]
    public List<LessonQuiz> lessonQuizzes = new List<LessonQuiz>();

    [Header("Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    [Tooltip("Points are deducted once per this many total wrong answers (was hard-coded to 3).")]
    public int wrongAnswersPerDeduction = 3;
    public string highScoreKey = "Lesson13HighScore";

    [Header("Feedback Audio")]
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Repeat-Story Prompt (after every wrong answer)")]
    public AudioClip repeatStoryPromptAudio;

    [Header("Repeat-Story Confirmation (after the Repeat button replays the story)")]
    public AudioClip repeatQuestionConfirmAudio;

    [Header("Final Score Audio")]
    public AudioClip genericCompletedAudio;
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;
    [Tooltip("Index = number. Needs entries 0-100.")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Play Again? (played after the high score announcement)")]
    [Tooltip("e.g. \"Do you want to repeat again? Press Repeat to play again or Next to finish.\"")]
    public AudioClip repeatQuestionAudio;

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

    [Header("Flow Settings")]
    public float delayAfterCorrect = 0.75f;
    [Tooltip("Consecutive wrong answers on the same question before the Support audio plays. The repeat-story prompt still plays after EVERY wrong answer.")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private enum QuizState
    {
        Inactive,
        AwaitingAnswer,
        CorrectFeedback,
        WrongFeedback,
        AwaitingRepeatConfirmation,
        AwaitingEndDecision
    }

    private QuizState state = QuizState.Inactive;

    private int currentLessonIndex = -1;
    private int currentQuestionIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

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

    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;

    private struct ActiveQuestionData
    {
        public string questionTranscript;
        public AudioClip questionAudio;
        public AudioClip soundEffectAudio;
        public AudioClip successAudio;
        public AudioClip supportAudio;
    }

    private AudioSource VoiceSource => lessonController != null ? lessonController.voiceAudioSource : null;

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnBack += HandleBack;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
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

        if (lessonController == null)
            Debug.LogError("[QuizController13] lessonController is not assigned.");
        else if (lessonQuizzes.Count != lessonController.LessonCount)
            Debug.LogWarning($"[QuizController13] lessonQuizzes ({lessonQuizzes.Count}) and lessons ({lessonController.LessonCount}) have different counts. They must match by index.");

        ResetQuizScore();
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
            Debug.Log($"[QuizController13] {stopLessonPromptMessage}");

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
        state = QuizState.Inactive;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController13] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();
        StartCoroutine(BackToMenuFlow());
    }

    public void ConfirmStopFromLesson()
    {
        returningToMenu = true;
        waitingForStopConfirmation = false;
        state = QuizState.Inactive;
        SetStopConfirmPanelActive(false);

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();
    }

    public void CancelStopLessonStay()
    {
        if (!waitingForStopConfirmation || returningToMenu)
            return;

        waitingForStopConfirmation = false;
        confirmCooldownTimer = 0f;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController13] Cancelled stop - staying on quiz and continuing audio.");

        StopResumeStayRoutine();
        resumeStayRoutine = StartCoroutine(ContinueAfterStayRoutine());
    }

    private IEnumerator ContinueAfterStayRoutine()
    {
        AudioSource voiceSource = VoiceSource;

        if (stayLessonAudio != null && voiceSource != null)
        {
            voiceSource.Stop();
            voiceSource.clip = stayLessonAudio;
            voiceSource.time = 0f;
            voiceSource.Play();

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
        AudioSource voiceSource = VoiceSource;
        if (voiceSource != null && voiceSource.isPlaying && voiceSource.clip != null)
        {
            if (!wasVoicePlayingBeforePrompt)
            {
                interruptedVoiceClip = voiceSource.clip;
                interruptedVoiceTime = Mathf.Clamp(voiceSource.time, 0f, Mathf.Max(0f, interruptedVoiceClip.length - 0.05f));
                wasVoicePlayingBeforePrompt = true;
            }
            voiceSource.Pause();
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
        AudioSource voiceSource = VoiceSource;
        if (!wasVoicePlayingBeforePrompt || interruptedVoiceClip == null || voiceSource == null)
        {
            ClearInterruptedVoice();
            return;
        }

        AudioClip clipToResume = interruptedVoiceClip;
        float timeToResume = Mathf.Clamp(interruptedVoiceTime, 0f, Mathf.Max(0f, clipToResume.length - 0.05f));
        ClearInterruptedVoice();

        voiceSource.clip = clipToResume;
        voiceSource.time = timeToResume;
        voiceSource.Play();
    }

    private void PauseOtherAudioSourcesInScene()
    {
        AudioSource voiceSource = VoiceSource;
        AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == voiceSource)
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

        if (lessonController != null)
            lessonController.StopVoice();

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
        AudioSource voiceSource = VoiceSource;
        if (recordedClip != null && voiceSource != null)
        {
            voiceSource.Stop();
            voiceSource.clip = recordedClip;
            voiceSource.time = 0f;
            voiceSource.Play();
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

    public void BeginQuestions(int lessonIndex)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        currentLessonIndex = lessonIndex;
        currentQuestionIndex = 0;
        currentMistakeCount = 0;

        if (logDebug)
            Debug.Log($"[Quiz] Starting questions for lesson {lessonIndex}");

        RunFlow(AskQuestion(currentQuestionIndex));
    }

    public void BeginFinalResults()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        RunFlow(FinalizeQuiz());
    }

    private void RunFlow(IEnumerator routine)
    {
        if (returningToMenu)
            return;

        StopFlow();
        if (lessonController != null)
            lessonController.StopVoice();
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

    private void ResetQuizScore()
    {
        totalWrongCount = 0;
        totalScore = fixedScore;
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
    }

    private void AddMistake()
    {
        totalWrongCount++;

        int deductions = totalWrongCount / Mathf.Max(1, wrongAnswersPerDeduction);
        totalScore = Mathf.Max(0, fixedScore - (deductions * deductionPerMistake));

        if (logDebug)
            Debug.Log($"[AddMistake] totalWrongCount={totalWrongCount}, deductions={deductions}, totalScore={totalScore}");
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

    private LessonQuiz GetLessonQuiz(int lessonIndex)
    {
        if (lessonQuizzes == null || lessonIndex < 0 || lessonIndex >= lessonQuizzes.Count)
            return null;
        return lessonQuizzes[lessonIndex];
    }

    private int GetTotalQuestionCount(LessonQuiz quiz)
    {
        if (quiz == null) return 0;
        return (quiz.questions?.Count ?? 0) + (quiz.trueFalseQuestions?.Count ?? 0);
    }

    private ActiveQuestionData GetActiveQuestionData(LessonQuiz quiz, int index)
    {
        int mcCount = quiz.questions?.Count ?? 0;

        if (index < mcCount)
        {
            QuizQuestion q = quiz.questions[index];
            return new ActiveQuestionData
            {
                questionTranscript = q.questionTranscript,
                questionAudio = q.questionAudio,
                soundEffectAudio = q.soundEffectAudio,
                successAudio = q.successAudio,
                supportAudio = q.supportAudio
            };
        }

        TrueFalseQuestion tf = quiz.trueFalseQuestions[index - mcCount];
        return new ActiveQuestionData
        {
            questionTranscript = tf.questionTranscript,
            questionAudio = tf.questionAudio,
            soundEffectAudio = tf.soundEffectAudio,
            successAudio = tf.successAudio,
            supportAudio = tf.supportAudio
        };
    }

    private IEnumerator AskQuestion(int questionIndex)
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);

        if (questionIndex < 0 || questionIndex >= GetTotalQuestionCount(quiz))
        {
            CompleteCurrentLesson();
            yield break;
        }

        state = QuizState.AwaitingAnswer;
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        if (data.soundEffectAudio != null && lessonController != null)
        {
            yield return lessonController.PlayVoice(data.soundEffectAudio);
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        if (lessonController != null)
            yield return lessonController.PlayVoice(data.questionAudio, data.questionTranscript);
    }

    private void CompleteCurrentLesson()
    {
        state = QuizState.Inactive;
        if (lessonController != null)
            lessonController.AdvanceToNextLesson();
    }

    private void HandleBrailleChordSubmitted(string pattern)
    {
        if (state != QuizState.AwaitingAnswer || waitingForStopConfirmation || returningToMenu) return;

        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        if (quiz == null) return;

        int mcCount = quiz.questions?.Count ?? 0;
        bool isCorrect;

        if (currentQuestionIndex < mcCount)
        {
            AnswerChoice userAnswer;

            if (pattern == "100000") userAnswer = AnswerChoice.A;
            else if (pattern == "010000") userAnswer = AnswerChoice.B;
            else if (pattern == "001000") userAnswer = AnswerChoice.C;
            else return;

            isCorrect = userAnswer == quiz.questions[currentQuestionIndex].correctAnswer;
        }
        else
        {
            TrueFalseChoice userAnswer;

            if (pattern == "100000") userAnswer = TrueFalseChoice.True;
            else if (pattern == "010000") userAnswer = TrueFalseChoice.False;
            else return;

            isCorrect = userAnswer == quiz.trueFalseQuestions[currentQuestionIndex - mcCount].correctAnswer;
        }

        if (isCorrect)
        {
            currentMistakeCount = 0;
            state = QuizState.CorrectFeedback;
            RunFlow(HandleCorrectAnswer(currentQuestionIndex));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();
            state = QuizState.WrongFeedback;
            RunFlow(HandleWrongAnswer(currentQuestionIndex));
        }
    }

    private IEnumerator HandleCorrectAnswer(int questionIndex)
    {
        SaveHighScoreIfNeeded();

        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        AudioClip clip = data.successAudio != null ? data.successAudio : genericCorrectAudio;

        if (lessonController != null)
            yield return lessonController.PlayVoice(clip);

        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentQuestionIndex++;

        if (currentQuestionIndex >= GetTotalQuestionCount(quiz))
            CompleteCurrentLesson();
        else
            RunFlow(AskQuestion(currentQuestionIndex));
    }

    private IEnumerator HandleWrongAnswer(int questionIndex)
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        if (lessonController != null)
        {
            yield return lessonController.PlayVoice(genericTryAgainAudio);
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (currentMistakeCount >= mistakesBeforeSupport)
        {
            AudioClip supportClip = data.supportAudio != null ? data.supportAudio : quiz.supportAudio;

            if (supportClip != null && lessonController != null)
            {
                yield return lessonController.PlayVoice(supportClip);
                yield return new WaitForSeconds(lessonController.DelayAfterVoice);
            }

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            if (resetMistakesAfterSupport)
                currentMistakeCount = 0;
        }

        state = QuizState.AwaitingRepeatConfirmation;
        if (lessonController != null)
            yield return lessonController.PlayVoice(repeatStoryPromptAudio);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        switch (state)
        {
            case QuizState.AwaitingEndDecision:
                StopResumeStayRoutine();
                StopFlow();
                if (lessonController != null)
                    lessonController.StopVoice();
                ResetQuizScore();
                state = QuizState.Inactive;
                if (lessonController != null)
                    lessonController.RestartFromFirstLesson();
                return;

            case QuizState.AwaitingAnswer:
            case QuizState.WrongFeedback:
            case QuizState.AwaitingRepeatConfirmation:
                state = QuizState.AwaitingRepeatConfirmation;
                RunFlow(RepeatStorySection());
                return;
        }
    }

    private IEnumerator RepeatStorySection()
    {
        if (lessonController != null)
        {
            yield return lessonController.PlayStory(currentLessonIndex);
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (lessonController != null)
            yield return lessonController.PlayVoice(repeatQuestionConfirmAudio);
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        switch (state)
        {
            case QuizState.AwaitingRepeatConfirmation:
                RunFlow(AskQuestion(currentQuestionIndex));
                return;

            case QuizState.AwaitingEndDecision:
                FinishAndReturn();
                return;
        }
    }

    private void HandleBack()
    {
        if (state != QuizState.AwaitingEndDecision || returningToMenu || waitingForStopConfirmation) return;

        returningToMenu = true;
        state = QuizState.Inactive;
        StopResumeStayRoutine();
        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinalizeQuiz()
    {
        state = QuizState.Inactive;
        returningToMenu = false;

        SaveHighScoreIfNeeded();

        if (logDebug)
            Debug.Log($"[Quiz] Your score is {totalScore}, while your highest score is {highScore}.");

        if (lessonController != null)
        {
            yield return lessonController.PlayVoice(genericCompletedAudio);
            yield return PlayFinalScoreAudio();
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        state = QuizState.AwaitingEndDecision;
        if (lessonController != null)
            yield return lessonController.PlayVoice(repeatQuestionAudio);
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (returningToMenu || waitingForStopConfirmation || lessonController == null) yield break;

        AudioClip[] sequence =
        {
            yourScoreIsAudio,
            GetNumberAudio(totalScore),
            whileYourHighestScoreIsAudio,
            GetNumberAudio(highScore)
        };

        foreach (AudioClip clip in sequence)
        {
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            if (clip != null)
                yield return lessonController.PlayVoice(clip);
        }
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0 || number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private void FinishAndReturn()
    {
        returningToMenu = true;
        state = QuizState.Inactive;
        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null && lessonController != null)
        {
            AudioSource voiceSource = VoiceSource;
            if (voiceSource != null)
            {
                voiceSource.Stop();
                voiceSource.clip = backToMenuAudio;
                voiceSource.time = 0f;
                voiceSource.Play();

                float elapsed = 0f;
                while (elapsed < backToMenuAudio.length)
                {
                    elapsed += Time.deltaTime;
                    yield return null;
                }
            }
        }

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
            Debug.LogWarning("[QuizController13] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }
}