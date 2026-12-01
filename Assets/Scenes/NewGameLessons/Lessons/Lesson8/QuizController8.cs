using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController8 : MonoBehaviour
{
    [Serializable]
    public class QuizWord
    {
        [Tooltip("The word to type. Capitalize only the first letter (e.g. 'Bell', 'Cat', 'Apple').")]
        public string word = "Bell";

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

            if (string.IsNullOrEmpty(word))
                return patterns;

            bool first = true;

            foreach (char c in word)
            {
                if (!char.IsLetter(c))
                    continue;

                if (first)
                {
                    patterns.Add(LessonController8.BrailleCapitalIndicatorPattern);
                    first = false;
                }

                char upper = char.ToUpperInvariant(c);

                if (LessonController8.BrailleAlphabetPatterns.TryGetValue(upper, out string pattern))
                    patterns.Add(pattern);
            }

            return patterns;
        }
    }

    [Header("Lesson Link")]
    [Tooltip("The quiz begins when this lesson controller finishes (learner presses Next at the lesson choice).")]
    public LessonController8 lessonController;

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "BrailleSoundsAroundHighScore";

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;

    [Tooltip("Played AFTER the score and high score are announced: 'Press repeat to play again or next to finish.'")]
    public AudioClip repeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100 (index = number)")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Quiz Words to Type")]
    public List<QuizWord> quizWords = new List<QuizWord>();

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
    [Tooltip("Silent wait used when an audio clip is missing, so the flow keeps its pacing.")]
    public float noAudioTextDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentWordIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool wordActive = false;
    private bool waitingForWordAnswer = false;
    private bool waitingForRepeatChoice = false;
    private bool waitingForCapitalIndicator = true;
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

    private readonly List<string> currentTypedPatterns = new List<string>();
    private readonly List<AudioSource> pausedSources = new List<AudioSource>();

    private Coroutine flowRoutine;
    private Coroutine resumeStayRoutine;
    private LessonController8WithBack lessonControllerWithBack;

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnBack += HandleBack;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        if (lessonController != null)
            lessonController.OnLessonPagesFinished += BeginQuiz;

        lessonControllerWithBack = FindFirstObjectByType<LessonController8WithBack>();
        if (lessonControllerWithBack != null)
            lessonControllerWithBack.OnLessonPagesFinished += BeginQuiz;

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
            lessonController.OnLessonPagesFinished -= BeginQuiz;

        if (lessonControllerWithBack != null)
            lessonControllerWithBack.OnLessonPagesFinished -= BeginQuiz;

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
            Debug.Log("QuizController8 ready (waiting for the lesson to finish).");

        if (lessonController == null && lessonControllerWithBack == null)
            Debug.LogWarning("[QuizController8] No LessonController8/LessonController8WithBack assigned - the quiz will only start if BeginQuiz() is called from elsewhere.");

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
            Debug.Log($"[QuizController8] {stopLessonPromptMessage}");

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
        waitingForWordAnswer = false;
        wordActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController8] Confirmed stop lesson - going to Game Menu.");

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
        waitingForWordAnswer = false;
        wordActive = false;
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
            Debug.Log("[QuizController8] Cancelled stop - staying on quiz and continuing audio.");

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
        wordActive = false;
        waitingForWordAnswer = false;
        waitingForRepeatChoice = false;
        returningToMenu = false;

        RunFlow(StartQuizAfterLesson());
    }

    private IEnumerator StartQuizAfterLesson()
    {
        yield return PlayVoice(noAudioTextDelay, welcomeAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayVoice(noAudioTextDelay, letsLearnAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartQuizWord(0);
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

    private IEnumerator PlayVoice(float fallbackWait, params AudioClip[] clips)
    {
        bool playedAny = false;

        if (voiceAudioSource != null && clips != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;

                voiceAudioSource.Stop();
                voiceAudioSource.clip = clip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();
                playedAny = true;

                while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                {
                    yield return null;
                }
            }
        }

        if (!playedAny && fallbackWait > 0f && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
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

    private void StartQuizWord(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= quizWords.Count)
        {
            RunFlow(CompleteQuiz());
            return;
        }

        currentWordIndex = index;
        currentMistakeCount = 0;
        wordActive = true;
        waitingForWordAnswer = false;
        waitingForRepeatChoice = false;
        currentTypedPatterns.Clear();

        if (logDebug)
            Debug.Log($"Starting quiz word {currentWordIndex}: {quizWords[currentWordIndex].word}");

        RunFlow(PlayWordFromBeginning(quizWords[currentWordIndex]));
    }

    private IEnumerator PlayWordFromBeginning(QuizWord quizWord)
    {
        currentTypedPatterns.Clear();

        yield return PlayPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        AskForWordInput();
    }

    private IEnumerator PlayPrompt(QuizWord quizWord)
    {
        yield return PlayVoice(noAudioTextDelay, quizWord.introAudio, quizWord.instructionAudio);
    }

    private void AskForWordInput()
    {
        currentTypedPatterns.Clear();
        waitingForCapitalIndicator = true;
        waitingForWordAnswer = true;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!waitingForWordAnswer || waitingForStopConfirmation || returningToMenu)
            return;

        HandleWordLetterInput(submittedPattern);
    }

    private void HandleWordLetterInput(string pattern)
    {
        QuizWord quizWord = quizWords[currentWordIndex];
        List<string> targetPatterns = quizWord.GetTargetPatterns();

        if (waitingForCapitalIndicator)
        {
            if (pattern != LessonController8.BrailleCapitalIndicatorPattern)
            {
                waitingForWordAnswer = false;
                RegisterWrongAnswer(quizWord);
                return;
            }

            waitingForCapitalIndicator = false;
            currentTypedPatterns.Add(pattern);
            return;
        }

        currentTypedPatterns.Add(pattern);

        if (currentTypedPatterns.Count < targetPatterns.Count)
            return;

        waitingForWordAnswer = false;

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
            wordActive = false;
            RunFlow(HandleCorrectAnswer(quizWord));
        }
        else
        {
            RegisterWrongAnswer(quizWord);
        }
    }

    private void RegisterWrongAnswer(QuizWord quizWord)
    {
        currentMistakeCount++;
        AddMistake();

        if (currentMistakeCount >= mistakesBeforeSupport)
            RunFlow(HandleSupportThenRetry(quizWord));
        else
            RunFlow(HandleWrongAnswer(quizWord));
    }

    private IEnumerator HandleCorrectAnswer(QuizWord quizWord)
    {
        SaveHighScoreIfNeeded();

        AudioClip clip = quizWord.successAudio != null ? quizWord.successAudio : genericCorrectAudio;

        yield return PlayVoice(noAudioTextDelay, clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartQuizWord(currentWordIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(QuizWord quizWord)
    {
        AudioClip clip = quizWord.wrongAudio != null ? quizWord.wrongAudio : genericTryAgainAudio;

        yield return PlayVoice(noAudioTextDelay, clip);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        AskForWordInput();
    }

    private IEnumerator HandleSupportThenRetry(QuizWord quizWord)
    {
        yield return PlayVoice(noAudioTextDelay, quizWord.supportAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return PlayPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        AskForWordInput();
    }

    private IEnumerator CompleteQuiz()
    {
        wordActive = false;
        waitingForWordAnswer = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        yield return PlayVoice(noAudioTextDelay, genericCompletedAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForRepeatChoice = true;
        yield return PlayVoice(noAudioTextDelay, repeatQuestionAudio);
    }

    private IEnumerator FinishQuiz()
    {
        wordActive = false;
        waitingForWordAnswer = false;
        waitingForRepeatChoice = false;

        ReturnToMenu();
        yield break;
    }

    private IEnumerator BackToMenuFlow()
    {
        wordActive = false;
        waitingForWordAnswer = false;
        waitingForRepeatChoice = false;

        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null)
            yield return PlayVoice(0f, backToMenuAudio);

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
            Debug.LogWarning("[QuizController8] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoice(0f, yourScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoice(0f, GetNumberAudio(totalScore));
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoice(0f, whileYourHighestScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoice(0f, GetNumberAudio(highScore));
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0) return null;
        if (number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            ResetQuizScore();
            StartQuizWord(0);
            return;
        }

        if (!wordActive)
            return;

        if (currentWordIndex < 0 || currentWordIndex >= quizWords.Count)
            return;

        waitingForWordAnswer = false;
        currentMistakeCount = 0;
        currentTypedPatterns.Clear();

        RunFlow(PlayWordFromBeginning(quizWords[currentWordIndex]));
    }

    private void HandleNext()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        StopResumeStayRoutine();
        RunFlow(FinishQuiz());
    }

    private void HandleBack()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        StopResumeStayRoutine();
        RunFlow(BackToMenuFlow());
    }
}