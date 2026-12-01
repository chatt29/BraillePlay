using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController15 : MonoBehaviour
{
    [Serializable]
    public class BrailleWordLesson
    {
        [Header("Target Word")]
        [Tooltip("The word to type. Capitalize only the first letter (e.g. 'Hit', 'Pig', 'Bin').")]
        public string word = "Hit";

        [Header("Transcripts (debug log only)")]
        [TextArea(2, 4)] public string promptMessage;
        [TextArea(2, 4)] public string successMessage;
        [TextArea(2, 4)] public string wrongMessage;
        [TextArea(2, 4)] public string supportMessage;

        [Header("Prompt Audio")]
        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Header("Result Audio")]
        public AudioClip successAudio;
        public AudioClip wrongAudio;

        [Header("Support After Mistakes")]
        public AudioClip supportAudio;

        public List<string> GetTargetPatterns()
        {
            var patterns = new List<string>();
            if (string.IsNullOrEmpty(word)) return patterns;

            bool first = true;

            foreach (char c in word)
            {
                if (!char.IsLetter(c)) continue;

                if (first)
                {
                    patterns.Add(LessonController15.BrailleCapitalIndicatorPattern);
                    first = false;
                }

                char upper = char.ToUpperInvariant(c);

                if (LessonController15.BrailleAlphabetPatterns.TryGetValue(upper, out string pattern))
                    patterns.Add(pattern);
            }

            return patterns;
        }
    }

    [Header("Lesson Link")]
    [Tooltip("The quiz starts when this lesson fires OnLessonCompleted.")]
    public LessonController15 lessonController;

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "Lesson15_RimesHighScore";

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;
    public AudioClip repeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Scene Text (transcripts – debug log only)")]
    [TextArea(2, 5)] public string welcomeMessage = "Welcome to Lesson 15: I Word Families!";
    [TextArea(2, 5)] public string letsLearnMessage = "Let's find the letter I in the middle of words.";
    [TextArea(2, 5)] public string completedMessage = "Amazing! You spelled all the -it, -ip, -ig, -id, -in, and -ill words!";
    [TextArea(2, 5)] public string repeatQuestionMessage = "You finished Lesson 15. Do you want to practice again? Press R to repeat or Y to finish.";

    [Header("Quiz Flow - Words to Type")]
    public List<BrailleWordLesson> lessons = new List<BrailleWordLesson>();
    public float delayAfterVoice = 0.35f;
    [Tooltip("Wait time used when a message has no audio clip.")]
    public float noAudioTextDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Back To Main Menu & Long-Press")]
    [Tooltip("Only used if no QuizResultReporter is assigned. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional cue, e.g. 'Going back to the main menu.'")]
    public AudioClip backToMenuAudio;
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentLessonIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool questionActive = false;
    private bool sceneFinished = false;
    private bool waitingForRepeatChoice = false;
    private bool waitingForWordInput = false;
    private bool waitingForCapitalIndicator = true;
    private bool waitingForStopConfirmation = false;

    private bool quizCompleted = false;
    private bool returningToMenu = false;
    private bool subscribedToBackDetector = false;
    private float confirmCooldownTimer = 0f;

    private float backHoldTimer = 0f;
    private bool backHeld = false;
    private bool longPressTriggered = false;

    private AudioClip interruptedVoiceClip = null;
    private float interruptedVoiceTime = 0f;
    private bool wasVoicePlayingBeforePrompt = false;

    private readonly List<string> currentTypedPatterns = new List<string>();
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnBack += HandleBack;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        if (lessonController != null)
            lessonController.OnLessonCompleted += BeginQuiz;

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

        if (lessonController != null)
            lessonController.OnLessonCompleted -= BeginQuiz;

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
            Debug.LogWarning("[Quiz15] No LessonController15 assigned - quiz will never start.");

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
            Debug.Log($"[QuizController15] {stopLessonPromptMessage}");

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
        waitingForWordInput = false;
        questionActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController15] Confirmed stop lesson - going to Game Menu.");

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
        waitingForWordInput = false;
        questionActive = false;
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
            Debug.Log("[QuizController15] Cancelled stop - staying on quiz and continuing audio.");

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

    public void BeginQuiz()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        TrySubscribeBackDetector();

        if (logDebug)
            Debug.Log("[Quiz15] Quiz starting.");

        RunFlow(StartQuizFlow());
    }

    public void GoBackToMainMenu()
    {
        if (!quizCompleted || returningToMenu || waitingForStopConfirmation) return;

        returningToMenu = true;
        StopResumeStayRoutine();
        RunFlow(BackToMenuFlow());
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

    private IEnumerator StartQuizFlow()
    {
        questionActive = false;
        sceneFinished = false;
        waitingForRepeatChoice = false;
        waitingForWordInput = false;
        quizCompleted = false;
        returningToMenu = false;

        ResetQuizScore();

        yield return PlaySpeech(welcomeAudio, welcomeMessage, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlaySpeech(letsLearnAudio, letsLearnMessage, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartQuestion(0);
    }

    private void StartQuestion(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= lessons.Count)
        {
            RunFlow(CompleteQuiz());
            return;
        }

        currentLessonIndex = index;
        currentMistakeCount = 0;
        questionActive = true;
        sceneFinished = false;
        waitingForRepeatChoice = false;
        waitingForWordInput = false;
        currentTypedPatterns.Clear();

        if (logDebug)
            Debug.Log($"[Quiz15] Starting word {currentLessonIndex}: {lessons[currentLessonIndex].word}");

        RunFlow(PlayQuestionFromBeginning(lessons[currentLessonIndex]));
    }

    private IEnumerator PlayQuestionFromBeginning(BrailleWordLesson lesson)
    {
        currentTypedPatterns.Clear();

        yield return ShowPromptMessage(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskForWordInput();
    }

    private IEnumerator ShowPromptMessage(BrailleWordLesson lesson)
    {
        string intro = !string.IsNullOrWhiteSpace(lesson.promptMessage)
            ? lesson.promptMessage
            : $"Can you type the word {lesson.word}?";

        yield return PlaySpeechSequence(intro, noAudioTextDelay, lesson.introAudio, lesson.instructionAudio);
    }

    private IEnumerator AskForWordInput()
    {
        currentTypedPatterns.Clear();
        waitingForCapitalIndicator = true;
        waitingForWordInput = true;
        yield break;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!questionActive || sceneFinished || waitingForRepeatChoice || waitingForStopConfirmation || returningToMenu)
            return;

        if (waitingForWordInput)
            HandleWordLetterInput(submittedPattern);
    }

    private void HandleWordLetterInput(string pattern)
    {
        if (!waitingForWordInput || waitingForStopConfirmation || returningToMenu) return;

        BrailleWordLesson lesson = lessons[currentLessonIndex];
        List<string> targetPatterns = lesson.GetTargetPatterns();

        if (waitingForCapitalIndicator)
        {
            if (pattern != LessonController15.BrailleCapitalIndicatorPattern)
            {
                waitingForWordInput = false;
                currentMistakeCount++;
                AddMistake();
                RunFlow(HandleWrongAnswer(lesson));
                return;
            }

            waitingForCapitalIndicator = false;
            currentTypedPatterns.Add(pattern);
            return;
        }

        currentTypedPatterns.Add(pattern);

        if (currentTypedPatterns.Count < targetPatterns.Count)
            return;

        waitingForWordInput = false;

        bool isCorrect = currentTypedPatterns.Count == targetPatterns.Count;
        if (isCorrect)
        {
            for (int i = 0; i < targetPatterns.Count; i++)
            {
                if (currentTypedPatterns[i] != targetPatterns[i])
                {
                    isCorrect = false;
                    break;
                }
            }
        }

        if (isCorrect)
        {
            currentMistakeCount = 0;
            questionActive = false;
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

    private IEnumerator HandleCorrectAnswer(BrailleWordLesson lesson)
    {
        SaveHighScoreIfNeeded();

        string message = !string.IsNullOrWhiteSpace(lesson.successMessage)
            ? lesson.successMessage
            : $"Correct! That is {lesson.word}.";

        AudioClip clip = lesson.successAudio != null ? lesson.successAudio : genericCorrectAudio;

        yield return PlaySpeech(clip, message, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartQuestion(currentLessonIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(BrailleWordLesson lesson)
    {
        string message = !string.IsNullOrWhiteSpace(lesson.wrongMessage)
            ? lesson.wrongMessage
            : "Try again.";

        AudioClip clip = lesson.wrongAudio != null ? lesson.wrongAudio : genericTryAgainAudio;

        yield return PlaySpeech(clip, message, noAudioTextDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return ShowPromptMessage(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskForWordInput();
    }

    private IEnumerator HandleSupportThenRetry(BrailleWordLesson lesson)
    {
        string message = !string.IsNullOrWhiteSpace(lesson.supportMessage)
            ? lesson.supportMessage
            : $"Here is some help. Listen carefully and try typing {lesson.word} again.";

        yield return PlaySpeech(lesson.supportAudio, message, noAudioTextDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return ShowPromptMessage(lesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskForWordInput();
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation) return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            quizCompleted = false;
            ResetQuizScore();
            StartQuestion(0);
            return;
        }

        if (!questionActive) return;
        if (sceneFinished || currentLessonIndex < 0 || currentLessonIndex >= lessons.Count) return;

        BrailleWordLesson lesson = lessons[currentLessonIndex];

        waitingForWordInput = false;
        currentMistakeCount = 0;
        currentTypedPatterns.Clear();

        RunFlow(PlayQuestionFromBeginning(lesson));
    }

    private void HandleNext()
    {
        if (waitingForRepeatChoice)
        {
            if (returningToMenu || waitingForStopConfirmation) return;
            returningToMenu = true;

            StopResumeStayRoutine();
            waitingForRepeatChoice = false;
            RunFlow(FinishQuiz());
        }
    }

    private void HandleBack()
    {
        GoBackToMainMenu();
    }

    private IEnumerator CompleteQuiz()
    {
        questionActive = false;
        sceneFinished = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        yield return PlaySpeech(genericCompletedAudio, completedMessage, noAudioTextDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        quizCompleted = true;
        waitingForRepeatChoice = true;
        yield return PlaySpeech(repeatQuestionAudio, repeatQuestionMessage, noAudioTextDelay);
    }

    private IEnumerator FinishQuiz()
    {
        sceneFinished = true;
        questionActive = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        if (resultReporter != null)
            resultReporter.ReportScoreAndReturn(totalScore);
        else
            Debug.LogWarning("[QuizController15] No QuizResultReporter assigned - score won't be saved or returned to GameMenu.");

        yield break;
    }

    private IEnumerator BackToMenuFlow()
    {
        waitingForRepeatChoice = false;
        sceneFinished = true;
        questionActive = false;

        SaveHighScoreIfNeeded();

        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null && voiceAudioSource != null)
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

        if (resultReporter != null)
            resultReporter.ReportScoreAndReturn(totalScore);
        else
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        AudioClip finalScoreClip = GetNumberAudio(totalScore);
        AudioClip highScoreClip = GetNumberAudio(highScore);

        yield return PlayClipAndWait(yourScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(finalScoreClip);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(whileYourHighestScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(highScoreClip);
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0) return null;
        if (number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private IEnumerator PlayClipAndWait(AudioClip clip)
    {
        if (clip == null || voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
        }
    }

    private IEnumerator PlaySpeech(AudioClip clip, string transcript, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
            Debug.Log($"[Quiz15] {transcript}");

        if (clip != null && voiceAudioSource != null)
            yield return PlayClipAndWait(clip);
        else if (fallbackWait > 0f && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
    }

    private IEnumerator PlaySpeechSequence(string transcript, float fallbackWait, params AudioClip[] clips)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
            Debug.Log($"[Quiz15] {transcript}");

        bool playedAny = false;

        if (voiceAudioSource != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;
                playedAny = true;
                yield return PlayClipAndWait(clip);
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
    }
}