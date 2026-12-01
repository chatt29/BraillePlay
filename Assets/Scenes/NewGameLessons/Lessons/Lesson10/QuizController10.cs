using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController10 : MonoBehaviour
{
    public enum AnswerChoice { A, B, C }

    [Serializable]
    public class QuizQuestion
    {
        [TextArea(2, 4)]
        public string questionText;

        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=A, Dot2=B, Dot3=C)")]
        public AnswerChoice correctAnswer = AnswerChoice.A;

        [Header("Feedback")]
        [TextArea(2, 4)]
        public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;

        [Header("Support (played after enough wrong answers; falls back to the lesson quiz's Support Message/Audio if left empty)")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;
    }

    public enum TrueFalseChoice { True, False }

    [Serializable]
    public class TrueFalseQuestion
    {
        [TextArea(2, 4)]
        public string questionText;

        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=True, Dot2=False)")]
        public TrueFalseChoice correctAnswer = TrueFalseChoice.True;

        [Header("Feedback")]
        [TextArea(2, 4)]
        public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;

        [Header("Support (played after enough wrong answers; falls back to the lesson quiz's Support Message/Audio if left empty)")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;
    }

    [Serializable]
    public class LessonQuiz
    {
        [Header("Identity (should match the lesson at the same index)")]
        public string lessonLabel;

        [Header("2a. Question Section — Multiple Choice")]
        public List<QuizQuestion> questions = new List<QuizQuestion>();

        [Header("2b. Question Section — True or False")]
        public List<TrueFalseQuestion> trueFalseQuestions = new List<TrueFalseQuestion>();

        [Header("Support After Mistakes")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;
    }

    [Header("Quiz Data (index must match LessonController10.lessons)")]
    public List<LessonQuiz> lessonQuizzes = new List<LessonQuiz>();

    [Header("Audio")]
    [Tooltip("Assign the SAME AudioSource that LessonController10 uses.")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("End-of-Quiz Choice (played AFTER the high score is announced)")]
    [Tooltip("Plays after the high score. Player then presses Repeat to play again, or Yes/Next to finish.")]
    public AudioClip repeatQuestionAudio;

    [TextArea(2, 5)]
    public string repeatQuestionMessage = "You finished the lesson. Do you want to repeat again? Press R to repeat or Y to finish.";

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

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;

    [Tooltip("Total wrong answers needed for each deduction (original behaviour: 3).")]
    public int mistakesPerDeduction = 3;
    public string highScoreKey = "Lesson10HighScore";

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Support Settings")]
    public bool resetMistakesAfterSupport = true;

    [Tooltip("Number of consecutive wrong answers on the same question before the Support Message plays. The 'repeat the story?' prompt still plays after every wrong answer, regardless of this count.")]
    public int mistakesBeforeSupport = 3;

    [Header("Repeat-Story Prompt (played after every wrong answer)")]
    [TextArea(2, 5)]
    public string repeatStoryPromptMessage = "Do you want to hear the story again? Press Repeat to hear it again, or press Next to continue with the question.";
    public AudioClip repeatStoryPromptAudio;

    [Header("Repeat-Story Confirmation (played after the story replay)")]
    [TextArea(2, 5)]
    public string repeatQuestionConfirmMessage = "Do you want to repeat the question? Press Next to continue.";
    public AudioClip repeatQuestionConfirmAudio;

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    [Tooltip("How long to pause when a step has no audio clip assigned.")]
    public float noAudioDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Debug")]
    public bool logDebug = true;

    public event Action<int> LessonQuizCompleted;
    public event Action<int> StoryReplayRequested;
    public event Action StoryReplayCancelled;
    public event Action RestartRequested;

    public int LessonQuizCount => lessonQuizzes?.Count ?? 0;
    public int TotalScore => totalScore;
    public int HighScore => highScore;
    public int TotalWrongCount => totalWrongCount;

    private int currentLessonIndex = -1;
    private int currentQuestionIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool quizActive = false;
    private bool waitingForQuizAnswer = false;
    private bool waitingForRepeatConfirmation = false;
    private bool waitingForRepeatChoice = false;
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
        public string questionText;
        public AudioClip questionAudio;
        public AudioClip soundEffectAudio;
        public string successMessage;
        public AudioClip successAudio;
        public string wrongMessage;
        public string supportMessage;
        public AudioClip supportAudio;
    }

    private void Awake()
    {
        if (voiceAudioSource == null)
            voiceAudioSource = GetComponent<AudioSource>();
    }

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
            Debug.Log($"[QuizController10] {stopLessonPromptMessage}");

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
        waitingForRepeatChoice = false;
        waitingForRepeatConfirmation = false;
        waitingForQuizAnswer = false;
        quizActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController10] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();
        StartCoroutine(BackToMenuFlow());
    }

    public void ConfirmStopFromLesson()
    {
        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForRepeatChoice = false;
        waitingForRepeatConfirmation = false;
        waitingForQuizAnswer = false;
        quizActive = false;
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
            Debug.Log("[QuizController10] Cancelled stop - staying on quiz and continuing audio.");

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

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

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

    public void ResetQuizScore()
    {
        totalWrongCount = 0;
        totalScore = fixedScore;
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
    }

    private void AddMistake()
    {
        totalWrongCount++;

        int deductions = totalWrongCount / Mathf.Max(1, mistakesPerDeduction);
        totalScore = Mathf.Max(0, fixedScore - (deductions * deductionPerMistake));

        if (logDebug)
            Debug.Log($"[QuizController10] AddMistake: totalWrongCount={totalWrongCount}, deductions={deductions}, deductionPerMistake={deductionPerMistake}, totalScore={totalScore}");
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

    public void StartLessonQuiz(int lessonIndex)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        currentLessonIndex = lessonIndex;
        currentQuestionIndex = 0;
        currentMistakeCount = 0;
        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = false;
        waitingForRepeatChoice = false;

        if (!TryGetLessonQuiz(lessonIndex, out LessonQuiz quiz) || GetTotalQuestionCount(quiz) == 0)
        {
            quizActive = false;
            LessonQuizCompleted?.Invoke(lessonIndex);
            return;
        }

        quizActive = true;

        if (logDebug)
            Debug.Log($"[QuizController10] Starting quiz for lesson {lessonIndex}: {quiz.lessonLabel}");

        RunFlow(AskQuestionRoutine(currentQuestionIndex));
    }

    public void BeginFinalResults()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        quizActive = false;
        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = false;
        waitingForRepeatChoice = false;
        returningToMenu = false;

        RunFlow(FinalResultsRoutine());
    }

    public void PlayRepeatQuestionConfirmPrompt()
    {
        if (!waitingForRepeatConfirmation || returningToMenu || waitingForStopConfirmation) return;

        RunFlow(PlayVoice(repeatQuestionConfirmMessage, repeatQuestionConfirmAudio));
    }

    private bool TryGetLessonQuiz(int lessonIndex, out LessonQuiz quiz)
    {
        quiz = null;
        if (lessonQuizzes == null || lessonIndex < 0 || lessonIndex >= lessonQuizzes.Count) return false;

        quiz = lessonQuizzes[lessonIndex];
        return quiz != null;
    }

    private int GetTotalQuestionCount(LessonQuiz quiz)
    {
        int mcCount = quiz.questions?.Count ?? 0;
        int tfCount = quiz.trueFalseQuestions?.Count ?? 0;
        return mcCount + tfCount;
    }

    private ActiveQuestionData GetActiveQuestionData(LessonQuiz quiz, int index)
    {
        int mcCount = quiz.questions?.Count ?? 0;

        if (index < mcCount)
        {
            QuizQuestion q = quiz.questions[index];
            return new ActiveQuestionData
            {
                questionText = q.questionText,
                questionAudio = q.questionAudio,
                soundEffectAudio = q.soundEffectAudio,
                successMessage = q.successMessage,
                successAudio = q.successAudio,
                wrongMessage = q.wrongMessage,
                supportMessage = q.supportMessage,
                supportAudio = q.supportAudio
            };
        }

        TrueFalseQuestion tf = quiz.trueFalseQuestions[index - mcCount];
        return new ActiveQuestionData
        {
            questionText = tf.questionText,
            questionAudio = tf.questionAudio,
            soundEffectAudio = tf.soundEffectAudio,
            successMessage = tf.successMessage,
            successAudio = tf.successAudio,
            wrongMessage = tf.wrongMessage,
            supportMessage = tf.supportMessage,
            supportAudio = tf.supportAudio
        };
    }

    private IEnumerator AskQuestionRoutine(int questionIndex)
    {
        if (!TryGetLessonQuiz(currentLessonIndex, out LessonQuiz quiz)
            || questionIndex < 0
            || questionIndex >= GetTotalQuestionCount(quiz))
        {
            CompleteLessonQuiz();
            yield break;
        }

        waitingForQuizAnswer = true;
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        if (data.soundEffectAudio != null && voiceAudioSource != null)
        {
            yield return PlayClip(data.soundEffectAudio);
            yield return new WaitForSeconds(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        yield return PlayVoice(data.questionText, data.questionAudio);
    }

    private void CompleteLessonQuiz()
    {
        quizActive = false;
        waitingForQuizAnswer = false;
        LessonQuizCompleted?.Invoke(currentLessonIndex);
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!quizActive || waitingForRepeatChoice || waitingForRepeatConfirmation || waitingForStopConfirmation || returningToMenu)
            return;

        if (waitingForQuizAnswer)
            HandleQuizAnswer(submittedPattern);
    }

    private void HandleQuizAnswer(string pattern)
    {
        if (!waitingForQuizAnswer) return;
        if (!TryGetLessonQuiz(currentLessonIndex, out LessonQuiz quiz)) return;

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

        waitingForQuizAnswer = false;

        if (isCorrect)
        {
            currentMistakeCount = 0;
            RunFlow(HandleCorrectAnswer(quiz, currentQuestionIndex));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();
            RunFlow(HandleWrongAnswer(quiz, currentQuestionIndex));
        }
    }

    private IEnumerator HandleCorrectAnswer(LessonQuiz quiz, int questionIndex)
    {
        SaveHighScoreIfNeeded();

        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        string message = !string.IsNullOrWhiteSpace(data.successMessage)
            ? data.successMessage
            : $"Correct! {quiz.lessonLabel}.";

        AudioClip clip = data.successAudio != null
            ? data.successAudio
            : genericCorrectAudio;

        yield return PlayVoice(message, clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentQuestionIndex++;

        if (currentQuestionIndex >= GetTotalQuestionCount(quiz))
            CompleteLessonQuiz();
        else
            RunFlow(AskQuestionRoutine(currentQuestionIndex));
    }

    private IEnumerator HandleWrongAnswer(LessonQuiz quiz, int questionIndex)
    {
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        string wrongMessage = !string.IsNullOrWhiteSpace(data.wrongMessage)
            ? data.wrongMessage
            : "Try again.";

        yield return PlayVoice(wrongMessage, genericTryAgainAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (currentMistakeCount >= mistakesBeforeSupport)
        {
            string supportMessage = !string.IsNullOrWhiteSpace(data.supportMessage)
                ? data.supportMessage
                : (!string.IsNullOrWhiteSpace(quiz.supportMessage)
                    ? quiz.supportMessage
                    : "Here is some help. Listen carefully and try again.");

            AudioClip supportClip = data.supportAudio != null
                ? data.supportAudio
                : quiz.supportAudio;

            yield return PlayVoice(supportMessage, supportClip);
            yield return new WaitForSeconds(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            if (resetMistakesAfterSupport)
                currentMistakeCount = 0;
        }

        waitingForRepeatConfirmation = true;

        yield return PlayVoice(repeatStoryPromptMessage, repeatStoryPromptAudio);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            StopResumeStayRoutine();
            StopFlow();
            StopVoice();

            ResetQuizScore();
            RestartRequested?.Invoke();
            return;
        }

        if (!quizActive) return;

        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = true;
        StopResumeStayRoutine();
        StopFlow();

        StoryReplayRequested?.Invoke(currentLessonIndex);
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            FinishAndReturn();
            return;
        }

        if (waitingForRepeatConfirmation)
        {
            waitingForRepeatConfirmation = false;
            StopResumeStayRoutine();

            StoryReplayCancelled?.Invoke();

            RunFlow(AskQuestionRoutine(currentQuestionIndex));
        }
    }

    private void HandleBack()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        returningToMenu = true;
        waitingForRepeatChoice = false;
        StopResumeStayRoutine();
        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinalResultsRoutine()
    {
        SaveHighScoreIfNeeded();

        string finalMessage = $"Your score is {totalScore}, while your highest score is {highScore}.";

        yield return PlayVoice(finalMessage, genericCompletedAudio);
        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForRepeatChoice = true;
        yield return PlayVoice(repeatQuestionMessage, repeatQuestionAudio);
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClip(yourScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClip(GetNumberAudio(totalScore));
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClip(whileYourHighestScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClip(GetNumberAudio(highScore));
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0 || number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private void FinishAndReturn()
    {
        returningToMenu = true;
        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null)
        {
            if (voiceAudioSource != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.clip = backToMenuAudio;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();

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
            Debug.LogWarning("[QuizController10] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private IEnumerator PlayClip(AudioClip clip)
    {
        if (returningToMenu || waitingForStopConfirmation || clip == null || voiceAudioSource == null) yield break;

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
        }
    }

    private IEnumerator PlayVoice(string transcript, AudioClip clip)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
            Debug.Log($"[QuizController10] {transcript}");

        if (clip != null && voiceAudioSource != null)
            yield return PlayClip(clip);
        else if (!returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(noAudioDelay);
    }
}