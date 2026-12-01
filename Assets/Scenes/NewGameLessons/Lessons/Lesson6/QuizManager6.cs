using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizManager6 : MonoBehaviour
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

        [Header("Answer Choices (data only - read aloud via questionAudio)")]
        public string choiceAText = "A";
        public string choiceBText = "B";
        public string choiceCText = "C";

        [Header("Correct Answer (Braille: Dot1=A, Dot2=B, Dot3=C)")]
        public AnswerChoice correctAnswer = AnswerChoice.A;

        [Header("Feedback")]
        [TextArea(2, 4)]
        public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;

        [Header("Support (falls back to the lesson's Support Message/Audio if left empty)")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;
    }

    [Header("Lesson Data")]
    [Tooltip("Assign the LessonController6WithBack that holds the lessons list. If left empty, Awake() will try GetComponent<LessonController6WithBack>() on this same GameObject.")]
    public LessonController6WithBack lessonController;

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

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

    [Header("Questions 1-5")]
    [Tooltip("If ON and the list below has entries, these questions are used instead of the lesson's own question list.")]
    public bool useManagerQuestions = true;

    [Tooltip("Element 0 = Question 1 ... Element 4 = Question 5. Assign each Question Audio and pick the Correct Answer.")]
    public List<QuizQuestion> questionSet = new List<QuizQuestion>
    {
        new QuizQuestion { correctAnswer = AnswerChoice.C },
        new QuizQuestion { correctAnswer = AnswerChoice.A },
        new QuizQuestion { correctAnswer = AnswerChoice.A },
        new QuizQuestion { correctAnswer = AnswerChoice.A },
        new QuizQuestion { correctAnswer = AnswerChoice.A }
    };

    private List<QuizQuestion> ActiveQuestions
    {
        get
        {
            if (useManagerQuestions && questionSet != null && questionSet.Count > 0)
                return questionSet;

            return currentLesson != null ? currentLesson.questions : null;
        }
    }

    [Header("Audio")]
    [Tooltip("Shared AudioSource. Must be the SAME AudioSource assigned on LessonController6WithBack so voice lines never overlap.")]
    public AudioSource voiceAudioSource;

    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Welcome / Completion / Repeat Audio")]
    [Tooltip("Played after the story, before the first question of each lesson.")]
    public AudioClip welcomeAudio;

    [Tooltip("Played after the last question of a lesson is answered correctly.")]
    public AudioClip genericCompletedAudio;

    [Tooltip("Played before a question is asked again (after the player presses Next following a wrong answer or story replay).")]
    public AudioClip repeatedQuestionAudio;

    [Header("End Of Quiz (falls back to the clips on LessonController6WithBack if left empty)")]
    [Tooltip("Played after the last lesson, before the score.")]
    public AudioClip finalCompletedAudio;
    [Tooltip("Played after the score: 'Press Repeat to play again or Next to finish.'")]
    public AudioClip endRepeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "BrailleSoundsAroundHighScore";

    [Header("Support Settings")]
    public bool resetMistakesAfterSupport = true;

    [Tooltip("Number of consecutive wrong answers on the same question before the Support Message plays. The 'repeat the story?' prompt still shows after every wrong answer, regardless of this count.")]
    public int mistakesBeforeSupport = 3;

    [Header("Repeat-Story Prompt (shown after every wrong answer)")]
    public AudioClip repeatStoryPromptAudio;

    [Header("Repeat-Story Confirmation (mid-lesson Repeat button)")]
    public AudioClip repeatQuestionConfirmAudio;

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Debug")]
    public bool logDebug = true;

    private LessonController6WithBack.BrailleLesson currentLesson;
    private int currentLessonIndex = -1;
    private int currentQuestionIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool lessonActive = false;
    private bool sceneFinished = false;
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

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    public int TotalScore => totalScore;
    public int HighScore => highScore;

    private void Awake()
    {
        if (lessonController == null)
            lessonController = GetComponent<LessonController6WithBack>();

        if (voiceAudioSource == null && lessonController != null && lessonController.voiceAudioSource != null)
            voiceAudioSource = lessonController.voiceAudioSource;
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
            Debug.Log($"[QuizManager6] {stopLessonPromptMessage}");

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
        backHeld = false;
        longPressTriggered = false;
        lessonActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizManager6] Confirmed stop lesson - going to Game Menu.");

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
        backHeld = false;
        longPressTriggered = false;
        lessonActive = false;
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
            Debug.Log("[QuizManager6] Cancelled stop - staying on quiz and continuing audio.");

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
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }
        else if (TTSManager.Instance != null && !string.IsNullOrEmpty(stayOnLessonMessage))
        {
            TTSManager.Instance.Speak(stayOnLessonMessage);
            yield return new WaitForSecondsRealtime(1.2f);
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

    public void StartQuiz(int startIndex)
    {
        TrySubscribeBackDetector();

        if (logDebug)
            Debug.Log("QuizManager6 starting quiz.");

        if (lessonController == null)
        {
            Debug.LogError("[QuizManager6] No LessonController6WithBack assigned/found - cannot read the lessons list.");
            return;
        }

        returningToMenu = false;
        waitingForStopConfirmation = false;
        waitingForRepeatChoice = false;
        waitingForRepeatConfirmation = false;
        waitingForQuizAnswer = false;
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

    private void StartLesson(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        List<LessonController6WithBack.BrailleLesson> lessons = lessonController != null ? lessonController.lessons : null;

        if (lessons == null || index < 0 || index >= lessons.Count)
        {
            if (logDebug)
                Debug.Log($"[QuizManager6] No more lessons at index={index} (lessonsCount={(lessons != null ? lessons.Count : -1)}). Finalizing quiz.");

            RunFlow(FinalizeQuizCompletion());
            return;
        }

        currentLessonIndex = index;
        currentLesson = lessons[index];
        currentQuestionIndex = 0;
        currentMistakeCount = 0;
        lessonActive = true;
        sceneFinished = false;
        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = false;
        waitingForRepeatChoice = false;

        if (logDebug)
            Debug.Log($"Starting lesson {currentLessonIndex}: {currentLesson.displayLabel}");

        RunFlow(PlayLessonFromBeginning(currentLesson));
    }

    private IEnumerator PlayLessonFromBeginning(LessonController6WithBack.BrailleLesson lesson)
    {
        yield return ShowPromptMessage(lesson);
        yield return WaitUnscaled(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayStorySection(lesson);
        yield return WaitUnscaled(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (welcomeAudio != null)
        {
            yield return PlayVoiceLine(lessonController != null ? lessonController.welcomeMessage : null, welcomeAudio, noAudioFallbackDelay);
            yield return WaitUnscaled(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        yield return AskQuizQuestion(currentQuestionIndex);
    }

    private IEnumerator ShowPromptMessage(LessonController6WithBack.BrailleLesson lesson)
    {
        yield return PlayVoiceLineSequence(lesson.promptMessage, noAudioFallbackDelay, lesson.introAudio, lesson.instructionAudio);
    }

    private IEnumerator PlayStorySection(LessonController6WithBack.BrailleLesson lesson)
    {
        if (lesson == null || lesson.storyLines == null) yield break;

        float pause = lessonController != null ? lessonController.delayBetweenStoryLines : 0.5f;

        foreach (LessonController6WithBack.StoryLine line in lesson.storyLines)
        {
            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            if (line == null) continue;
            if (string.IsNullOrWhiteSpace(line.storyText) && line.storyAudio == null) continue;

            yield return PlayVoiceLine(line.storyText, line.storyAudio, line.storyAudio != null ? noAudioFallbackDelay : 0f);
            yield return WaitUnscaled(pause);
        }
    }

    private IEnumerator AskQuizQuestion(int questionIndex, bool isRepeat = false)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        List<QuizQuestion> questions = ActiveQuestions;

        if (logDebug)
            Debug.Log($"[QuizManager6] AskQuizQuestion index={questionIndex}, questionCount={(questions != null ? questions.Count : -1)}, repeat={isRepeat}");

        if (questions == null || questionIndex < 0 || questionIndex >= questions.Count)
        {
            AudioClip completedClip = genericCompletedAudio != null
                ? genericCompletedAudio
                : (lessonController != null ? lessonController.genericCompletedAudio : null);

            if (completedClip != null)
            {
                yield return PlayVoiceLine(lessonController != null ? lessonController.completedMessage : null, completedClip, noAudioFallbackDelay);
                yield return WaitUnscaled(delayAfterVoice);

                if (returningToMenu || waitingForStopConfirmation)
                    yield break;
            }

            StartLesson(currentLessonIndex + 1);
            yield break;
        }

        waitingForQuizAnswer = false;
        QuizQuestion question = questions[questionIndex];

        if (isRepeat && repeatedQuestionAudio != null)
        {
            yield return PlayVoiceLine(null, repeatedQuestionAudio, noAudioFallbackDelay);
            yield return WaitUnscaled(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        if (question.soundEffectAudio != null && voiceAudioSource != null)
        {
            yield return PlayVoiceLine(null, question.soundEffectAudio, 0f);
            yield return WaitUnscaled(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;
        }

        waitingForQuizAnswer = true;
        yield return PlayVoiceLine(question.questionText, question.questionAudio, noAudioFallbackDelay);
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!lessonActive || sceneFinished || waitingForRepeatChoice || waitingForRepeatConfirmation || waitingForStopConfirmation || returningToMenu)
            return;

        if (waitingForQuizAnswer)
            HandleQuizAnswer(submittedPattern);
    }

    private void HandleQuizAnswer(string pattern)
    {
        if (!waitingForQuizAnswer || waitingForStopConfirmation || returningToMenu) return;

        AnswerChoice userAnswer;

        if (pattern == "100000") userAnswer = AnswerChoice.A;
        else if (pattern == "010000") userAnswer = AnswerChoice.B;
        else if (pattern == "001000") userAnswer = AnswerChoice.C;
        else return;

        List<QuizQuestion> questions = ActiveQuestions;
        if (questions == null || currentQuestionIndex < 0 || currentQuestionIndex >= questions.Count) return;

        QuizQuestion question = questions[currentQuestionIndex];
        waitingForQuizAnswer = false;

        if (userAnswer == question.correctAnswer)
        {
            currentMistakeCount = 0;
            RunFlow(HandleCorrectAnswer(question));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();
            RunFlow(HandleWrongAnswer(question));
        }
    }

    private IEnumerator HandleCorrectAnswer(QuizQuestion question)
    {
        SaveHighScoreIfNeeded();

        AudioClip clip = question.successAudio != null ? question.successAudio : genericCorrectAudio;

        yield return PlayVoiceLine(question.successMessage, clip, clip != null ? noAudioFallbackDelay : 0f);
        yield return WaitUnscaled(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        currentQuestionIndex++;
        yield return AskQuizQuestion(currentQuestionIndex);
    }

    private IEnumerator HandleWrongAnswer(QuizQuestion question)
    {
        yield return PlayVoiceLine(question.wrongMessage, genericTryAgainAudio, genericTryAgainAudio != null ? noAudioFallbackDelay : 0f);
        yield return WaitUnscaled(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (currentMistakeCount >= mistakesBeforeSupport)
        {
            string supportMsg = !string.IsNullOrWhiteSpace(question.supportMessage)
                ? question.supportMessage
                : (currentLesson != null ? currentLesson.supportMessage : null);

            AudioClip supportClip = question.supportAudio != null
                ? question.supportAudio
                : (currentLesson != null ? currentLesson.supportAudio : null);

            if (supportClip != null || !string.IsNullOrWhiteSpace(supportMsg))
            {
                yield return PlayVoiceLine(supportMsg, supportClip, supportClip != null ? noAudioFallbackDelay : 0f);
                yield return WaitUnscaled(delayAfterVoice);

                if (returningToMenu || waitingForStopConfirmation)
                    yield break;
            }

            if (resetMistakesAfterSupport)
                currentMistakeCount = 0;
        }

        waitingForRepeatConfirmation = true;
        yield return PlayVoiceLine(null, repeatStoryPromptAudio, repeatStoryPromptAudio != null ? noAudioFallbackDelay : 0f);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            StopVoice();
            StartQuiz(0);
            return;
        }

        if (!lessonActive || sceneFinished || currentLesson == null)
            return;

        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = true;
        RunFlow(RepeatStoryThenConfirm());
    }

    private IEnumerator RepeatStoryThenConfirm()
    {
        yield return PlayStorySection(currentLesson);
        yield return WaitUnscaled(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayVoiceLine(null, repeatQuestionConfirmAudio, repeatQuestionConfirmAudio != null ? noAudioFallbackDelay : 0f);
    }

    private void HandleNext()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            if (logDebug)
                Debug.Log("[QuizManager6] Next pressed at end of quiz.");

            returningToMenu = true;
            waitingForRepeatChoice = false;

            StopResumeStayRoutine();
            StopFlow();
            StopAllAudioSourcesInScene();

            ReturnToMenu();
            return;
        }

        if (!lessonActive || sceneFinished || !waitingForRepeatConfirmation)
            return;

        waitingForRepeatConfirmation = false;
        RunFlow(AskQuizQuestion(currentQuestionIndex, true));
    }

    private void HandleBack()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        if (logDebug)
            Debug.Log("[QuizManager6] Back pressed at end of quiz.");

        returningToMenu = true;
        waitingForRepeatChoice = false;

        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinalizeQuizCompletion()
    {
        sceneFinished = true;
        lessonActive = false;
        waitingForQuizAnswer = false;
        waitingForRepeatConfirmation = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        AudioClip completedClip = finalCompletedAudio != null
            ? finalCompletedAudio
            : (lessonController != null ? lessonController.genericCompletedAudio : null);

        string completedMsg = lessonController != null ? lessonController.completedMessage : null;

        yield return PlayVoiceLine(completedMsg, completedClip, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug)
            Debug.Log($"[QuizManager6] Your score is {totalScore}, while your highest score is {highScore}.");

        yield return PlayFinalScoreAudio();
        yield return WaitUnscaled(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        AudioClip repeatClip = endRepeatQuestionAudio != null
            ? endRepeatQuestionAudio
            : (lessonController != null ? lessonController.repeatQuestionAudio : null);

        string repeatMsg = lessonController != null ? lessonController.repeatQuestionMessage : null;

        waitingForRepeatChoice = true;
        yield return PlayVoiceLine(repeatMsg, repeatClip, noAudioFallbackDelay);

        while (waitingForRepeatChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;
    }

    private IEnumerator BackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null && voiceAudioSource != null)
        {
            voiceAudioSource.clip = backToMenuAudio;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();

            float grace = 0f;
            while (!voiceAudioSource.isPlaying && grace < 1f)
            {
                grace += Time.unscaledDeltaTime;
                yield return null;
            }

            while (voiceAudioSource.isPlaying)
                yield return null;
        }

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        SaveHighScoreIfNeeded();

        if (resultReporter == null)
            resultReporter = FindFirstObjectByType<QuizResultReporter>();

        if (logDebug)
            Debug.Log($"[QuizManager6] ReturnToMenu called. resultReporter assigned={resultReporter != null}, score={totalScore}");

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            Debug.LogWarning("[QuizManager6] No QuizResultReporter assigned - loading menu directly.");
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

    private IEnumerator WaitUnscaled(float duration)
    {
        if (duration <= 0f)
            yield break;

        float elapsed = 0f;
        while (elapsed < duration && !returningToMenu && !waitingForStopConfirmation)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private IEnumerator PlayVoiceLine(string debugMessage, AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Quiz6 VO] {debugMessage}");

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
                while (!voiceAudioSource.isPlaying && grace < 1f && !waitingForStopConfirmation && !returningToMenu)
                {
                    grace += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
            {
                yield return null;
            }
        }
        else if (fallbackWait > 0f)
        {
            yield return WaitUnscaled(fallbackWait);
        }
    }

    private IEnumerator PlayVoiceLineSequence(string debugMessage, float fallbackWait, params AudioClip[] clips)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Quiz6 VO] {debugMessage}");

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
                voiceAudioSource.loop = false;
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();

                float grace = 0f;
                while (!voiceAudioSource.isPlaying && grace < 1f && !waitingForStopConfirmation && !returningToMenu)
                {
                    grace += Time.unscaledDeltaTime;
                    yield return null;
                }

                while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                {
                    yield return null;
                }
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation && fallbackWait > 0f)
            yield return WaitUnscaled(fallbackWait);
    }
}