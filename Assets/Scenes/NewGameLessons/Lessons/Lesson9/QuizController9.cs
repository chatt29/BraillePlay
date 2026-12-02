using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController9 : MonoBehaviour
{
    [Serializable]
    public class QuizWord
    {
        [Tooltip("The word to type. Capitalize only the first letter (e.g. 'Bell', 'Cat', 'Apple').")]
        public string word = "Bell";

        [Header("Prompt Audio")]
        [TextArea(2, 4)] public string promptMessage;
        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Header("Result Audio")]
        [TextArea(2, 4)] public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)] public string wrongMessage;
        public AudioClip wrongAudio;

        [Header("Support After Mistakes")]
        [TextArea(2, 4)] public string supportMessage;
        public AudioClip supportAudio;

        public List<string> GetTargetPatterns()
            => LessonController9.BuildTargetPatterns(word, true);
    }

    [Header("Quiz Words")]
    public List<QuizWord> quizWords = new List<QuizWord>();

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip welcomeAudio;
    public AudioClip letsLearnAudio;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;
    [Tooltip("Played after the score announcement: 'Do you want to repeat? Press Repeat to play again or Next to finish.'")]
    public AudioClip repeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Transcripts (Console log only)")]
    [TextArea(2, 5)] public string welcomeMessage = "Welcome to Braille Sounds Around!";
    [TextArea(2, 5)] public string letsLearnMessage = "Let's type some words.";
    [TextArea(2, 5)] public string repeatQuestionMessage = "You finished the quiz. Do you want to repeat again? Press R to repeat or Next to finish.";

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
    [Tooltip("Pause used instead of audio when a clip is missing.")]
    public float missingAudioPause = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Score Settings")]
    public int fixedScore = 100;
    [Tooltip("Points removed for every 3 wrong answers (the same rule the original script used).")]
    public int deductionPerMistake = 1;
    public string highScoreKey = "RimesEmEllEbHighScore";

    [Header("Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Debug")]
    public bool logDebug = true;

    private const int MistakesPerDeduction = 3;

    private int currentWordIndex = -1;
    private int currentMistakeCount;
    private int totalWrongCount;
    private int totalScore = 100;
    private int highScore;

    private bool quizRunning;
    private bool wordActive;
    private bool quizFinished;
    private bool waitingForWordInput;
    private bool waitingForCapitalIndicator = true;
    private bool waitingForRepeatChoice;
    private bool waitingForStopConfirmation = false;
    private bool returningToMenu;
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
            Debug.Log($"[QuizController9] {stopLessonPromptMessage}");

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
        wordActive = false;
        quizRunning = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController9] Confirmed stop lesson - going to Game Menu.");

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
        wordActive = false;
        quizRunning = false;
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
            Debug.Log("[QuizController9] Cancelled stop - staying on quiz and continuing audio.");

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
        if (quizRunning || returningToMenu || waitingForStopConfirmation) return;

        TrySubscribeBackDetector();

        if (logDebug)
            Debug.Log("QuizController9: quiz starting.");

        quizRunning = true;
        quizFinished = false;
        wordActive = false;
        waitingForWordInput = false;
        waitingForRepeatChoice = false;
        returningToMenu = false;

        ResetQuizScore();
        RunFlow(StartQuizIntro());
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

        int deductions = totalWrongCount / MistakesPerDeduction;
        totalScore = Mathf.Max(0, fixedScore - (deductions * deductionPerMistake));

        if (logDebug)
            Debug.Log($"Mistakes: {totalWrongCount}, score: {totalScore}");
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

    private void StopFlow()
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private void StopResumeStayRoutine()
    {
        if (resumeStayRoutine != null)
        {
            StopCoroutine(resumeStayRoutine);
            resumeStayRoutine = null;
        }
    }

    private void RunFlow(IEnumerator routine)
    {
        if (returningToMenu)
            return;

        StopFlow();
        flowRoutine = StartCoroutine(routine);
    }

    private void LogTranscript(string transcript)
    {
        if (logDebug && !string.IsNullOrWhiteSpace(transcript))
            Debug.Log($"[QuizController9] {transcript}");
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

    private IEnumerator Speak(string transcript, AudioClip clip)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        LogTranscript(transcript);

        if (clip != null && voiceAudioSource != null)
            yield return PlayClip(clip);
        else if (!returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(missingAudioPause);
    }

    private IEnumerator SpeakSequence(string transcript, params AudioClip[] clips)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        LogTranscript(transcript);

        bool playedAny = false;

        if (voiceAudioSource != null && clips != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;

                playedAny = true;
                yield return PlayClip(clip);
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(missingAudioPause);
    }

    private IEnumerator StartQuizIntro()
    {
        yield return Speak(welcomeMessage, welcomeAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return Speak(letsLearnMessage, letsLearnAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartWord(0);
    }

    private void StartWord(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= quizWords.Count)
        {
            RunFlow(FinishQuiz());
            return;
        }

        if (string.IsNullOrWhiteSpace(quizWords[index].word))
        {
            Debug.LogWarning($"[QuizController9] Quiz word {index} is empty. Skipping it.");
            StartWord(index + 1);
            return;
        }

        currentWordIndex = index;
        currentMistakeCount = 0;
        wordActive = true;
        quizFinished = false;
        waitingForRepeatChoice = false;
        waitingForWordInput = false;
        currentTypedPatterns.Clear();

        if (logDebug)
            Debug.Log($"Starting word {currentWordIndex}: {quizWords[currentWordIndex].word}");

        RunFlow(PlayWordFromBeginning(quizWords[currentWordIndex]));
    }

    private IEnumerator PlayWordFromBeginning(QuizWord quizWord)
    {
        currentTypedPatterns.Clear();

        yield return SpeakPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        BeginListeningForWord();
    }

    private IEnumerator SpeakPrompt(QuizWord quizWord)
    {
        yield return SpeakSequence(quizWord.promptMessage, quizWord.introAudio, quizWord.instructionAudio);
    }

    private void BeginListeningForWord()
    {
        currentTypedPatterns.Clear();
        waitingForCapitalIndicator = true;
        waitingForWordInput = true;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!quizRunning || !waitingForWordInput || waitingForStopConfirmation || returningToMenu)
            return;

        HandleWordLetterInput(submittedPattern);
    }

    private void HandleWordLetterInput(string pattern)
    {
        QuizWord quizWord = quizWords[currentWordIndex];
        List<string> targetPatterns = quizWord.GetTargetPatterns();

        if (waitingForCapitalIndicator)
        {
            if (pattern != LessonController9.BrailleCapitalIndicatorPattern)
            {
                waitingForWordInput = false;
                RegisterMistake(quizWord);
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

        if (LessonController9.PatternsMatch(currentTypedPatterns, targetPatterns))
        {
            currentMistakeCount = 0;
            wordActive = false;
            RunFlow(HandleCorrectAnswer(quizWord));
        }
        else
        {
            RegisterMistake(quizWord);
        }
    }

    private void RegisterMistake(QuizWord quizWord)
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
        AudioClip clip = quizWord.successAudio != null ? quizWord.successAudio : genericCorrectAudio;

        yield return Speak(quizWord.successMessage, clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartWord(currentWordIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(QuizWord quizWord)
    {
        AudioClip clip = quizWord.wrongAudio != null ? quizWord.wrongAudio : genericTryAgainAudio;

        yield return Speak(quizWord.wrongMessage, clip);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return SpeakPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        BeginListeningForWord();
    }

    private IEnumerator HandleSupportThenRetry(QuizWord quizWord)
    {
        yield return Speak(quizWord.supportMessage, quizWord.supportAudio);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return SpeakPrompt(quizWord);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        BeginListeningForWord();
    }

    private void HandleRepeat()
    {
        if (!quizRunning || returningToMenu || waitingForStopConfirmation)
            return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            ResetQuizScore();
            StartWord(0);
            return;
        }

        if (!wordActive)
            return;

        if (quizFinished || currentWordIndex < 0 || currentWordIndex >= quizWords.Count)
            return;

        waitingForWordInput = false;
        currentMistakeCount = 0;
        currentTypedPatterns.Clear();

        RunFlow(PlayWordFromBeginning(quizWords[currentWordIndex]));
    }

    private void HandleNext()
    {
        if (!quizRunning || !waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        waitingForRepeatChoice = false;
        EndQuizAndReturn();
    }

    private void HandleBack()
    {
        if (!quizRunning || !waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        waitingForRepeatChoice = false;
        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinishQuiz()
    {
        quizFinished = true;
        wordActive = false;
        waitingForWordInput = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        string finalMessage = $"Your score is {totalScore}, while your highest score is {highScore}.";

        yield return Speak(finalMessage, genericCompletedAudio);
        yield return PlayFinalScoreAudio();
        yield return AskPlayAgain();
    }

    private IEnumerator AskPlayAgain()
    {
        waitingForRepeatChoice = true;

        yield return Speak(repeatQuestionMessage, repeatQuestionAudio);

        while (waitingForRepeatChoice && !returningToMenu && !waitingForStopConfirmation)
            yield return null;
    }

    private void EndQuizAndReturn()
    {
        StopResumeStayRoutine();
        StopFlow();
        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        if (backToMenuAudio != null)
            yield return PlayClip(backToMenuAudio);

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        quizRunning = false;

        SaveHighScoreIfNeeded();

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            Debug.LogWarning("[QuizController9] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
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
}