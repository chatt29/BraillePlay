using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController7 : MonoBehaviour
{
    [Serializable]
    public class SpellingWord
    {
        [Header("Word")]
        [Tooltip("The letters the learner must spell. Also serves as the list label in the Inspector.")]
        public string word = "jet";
        [Tooltip("The spoken word itself, e.g. 'Jet'.")]
        public AudioClip wordAudio;

        [Header("Prompt")]
        [Tooltip("e.g. 'Listen to the word, then spell it.'")]
        public AudioClip promptAudio;

        [Header("Feedback")]
        public AudioClip successAudio;
        public AudioClip wrongLetterAudio;
        [Tooltip("Played after the learner reaches the mistake limit; the word then restarts.")]
        public AudioClip supportAudio;

        [Header("Per-Letter Audio (played when that letter is typed correctly)")]
        public AudioClip letter1Audio;
        public AudioClip letter2Audio;
        public AudioClip letter3Audio;

        public AudioClip GetLetterAudio(int letterIndex)
        {
            switch (letterIndex)
            {
                case 0: return letter1Audio;
                case 1: return letter2Audio;
                case 2: return letter3Audio;
                default: return null;
            }
        }
    }

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    [Tooltip("e.g. 'Welcome to Speech Sounds!' - played when the quiz starts.")]
    public AudioClip welcomeAudio;
    [Tooltip("e.g. 'First, let's learn the pattern.' - played after the welcome.")]
    public AudioClip letsLearnAudio;
    [Tooltip("e.g. 'Great job! You finished all the words.'")]
    public AudioClip genericCompletedAudio;
    [Tooltip("e.g. 'Do you want to practice again? Press Repeat to play again or Next to finish.' - played after the score announcement.")]
    public AudioClip repeatQuestionAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100 (index = number)")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Quiz Words")]
    public List<SpellingWord> words = new List<SpellingWord>();

    [Header("Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "SpeechSoundsHighScore";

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
    public float delayAfterVoice = 0.35f;
    [Tooltip("How long to pause when a step has no audio clip assigned, so the flow never stalls.")]
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;
    [Tooltip("If true, the welcome + 'let's learn' intro plays again when the learner chooses to replay the quiz.")]
    public bool playIntroOnReplay = false;

    [Header("Capitalization")]
    [Tooltip("If true, the learner must type the Braille capital indicator (Dot 6) before the first letter of every word. A first letter typed without it counts as a mistake.")]
    public bool requireCapitalFirstLetter = true;
    [Tooltip("Optional. Played instead of the word's 'wrong letter' audio when the capital sign was missing, e.g. 'Remember to start with the capital sign.'")]
    public AudioClip missingCapitalAudio;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    public int TotalScore => totalScore;
    public int HighScore => highScore;
    public int TotalWrongCount => totalWrongCount;

    private const int MistakesPerDeduction = 3;

    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private int currentWordIndex = -1;
    private int currentLetterIndex = 0;
    private int currentMistakeCount = 0;
    private string currentTargetWord = "";

    private bool wordActive = false;
    private bool waitingForSpelling = false;
    private bool waitingForRepeatChoice = false;
    private bool waitingForCapitalIndicator = false;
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

        if (logDebug)
            Debug.Log("[QuizController7] Ready - waiting for the lesson to finish.");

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
            Debug.Log($"[QuizController7] {stopLessonPromptMessage}");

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
        waitingForSpelling = false;
        wordActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController7] Confirmed stop lesson - going to Game Menu.");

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
        waitingForSpelling = false;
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
            Debug.Log("[QuizController7] Cancelled stop - staying on quiz and continuing audio.");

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

    public void BeginQuiz()
    {
        TrySubscribeBackDetector();
        StartQuizRun(playIntro: true);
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

    private IEnumerator PlayVoice(AudioClip clip, string context)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (clip == null || voiceAudioSource == null)
        {
            if (logDebug)
                Debug.LogWarning($"[QuizController7] No audio for: {context}");

            yield return new WaitForSeconds(noAudioFallbackDelay);
            yield break;
        }

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
        }
    }

    private IEnumerator PlayVoiceIfPresent(AudioClip clip)
    {
        if (returningToMenu || waitingForStopConfirmation || clip == null || voiceAudioSource == null)
            yield break;

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.time = 0f;
        voiceAudioSource.Play();

        while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
        {
            yield return null;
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
        int deductions = totalWrongCount / MistakesPerDeduction;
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

    private void StartQuizRun(bool playIntro)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        wordActive = false;
        waitingForSpelling = false;
        waitingForRepeatChoice = false;
        returningToMenu = false;
        currentWordIndex = -1;

        ResetQuizScore();

        RunFlow(QuizIntroThenFirstWord(playIntro));
    }

    private IEnumerator QuizIntroThenFirstWord(bool playIntro)
    {
        if (playIntro)
        {
            yield return PlayVoice(welcomeAudio, "quiz welcome");
            yield return new WaitForSeconds(delayAfterVoice);

            if (returningToMenu || waitingForStopConfirmation)
                yield break;

            yield return PlayVoice(letsLearnAudio, "quiz 'let's learn'");
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartWord(0);
    }

    private void StartWord(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= words.Count)
        {
            RunFlow(FinishQuizAndAskToRepeat());
            return;
        }

        currentWordIndex = index;
        currentLetterIndex = 0;
        currentMistakeCount = 0;
        wordActive = true;
        waitingForCapitalIndicator = requireCapitalFirstLetter;
        waitingForRepeatChoice = false;
        waitingForSpelling = false;

        SpellingWord word = words[currentWordIndex];
        currentTargetWord = word.word.ToLowerInvariant();

        if (logDebug)
            Debug.Log($"[QuizController7] Starting word {currentWordIndex}: {currentTargetWord}");

        RunFlow(PlayWordPrompt(word));
    }

    private IEnumerator PlayWordPrompt(SpellingWord word)
    {
        yield return PlayVoice(word.wordAudio, $"word '{word.word}'");
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayVoice(word.promptAudio, $"prompt for '{word.word}'");
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForSpelling = true;
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!wordActive || !waitingForSpelling || waitingForStopConfirmation || returningToMenu)
            return;

        HandleSpellingInput(submittedPattern);
    }

    private void HandleSpellingInput(string pattern)
    {
        if (currentLetterIndex >= currentTargetWord.Length) return;

        if (waitingForCapitalIndicator)
        {
            if (pattern == BrailleAlphabet7.CapitalIndicator)
                waitingForCapitalIndicator = false;
            else
                RegisterMistake(missingCapital: true);

            return;
        }

        char targetLetter = currentTargetWord[currentLetterIndex];
        if (!BrailleAlphabet7.TryGetPattern(targetLetter, out string expectedPattern))
            expectedPattern = "";

        if (pattern == expectedPattern)
        {
            currentLetterIndex++;
            currentMistakeCount = 0;

            PlayLetterAudio(currentLetterIndex - 1);

            if (currentLetterIndex >= currentTargetWord.Length)
            {
                waitingForSpelling = false;
                wordActive = false;
                RunFlow(HandleWordComplete(words[currentWordIndex]));
            }
        }
        else
        {
            RegisterMistake(missingCapital: false);
        }
    }

    private void RegisterMistake(bool missingCapital)
    {
        currentMistakeCount++;
        AddMistake();

        SpellingWord word = words[currentWordIndex];

        if (currentMistakeCount >= mistakesBeforeSupport)
            RunFlow(HandleSupportThenRetry(word));
        else
            RunFlow(HandleWrongLetter(word, missingCapital));
    }

    private void RestartWordInput()
    {
        currentLetterIndex = 0;
        waitingForCapitalIndicator = requireCapitalFirstLetter;
    }

    private void PlayLetterAudio(int letterIndex)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        AudioClip clip = words[currentWordIndex].GetLetterAudio(letterIndex);

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.time = 0f;
            voiceAudioSource.Play();
        }
    }

    private IEnumerator HandleWordComplete(SpellingWord word)
    {
        SaveHighScoreIfNeeded();

        yield return PlayVoice(word.successAudio, $"success for '{word.word}'");
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartWord(currentWordIndex + 1);
    }

    private IEnumerator HandleWrongLetter(SpellingWord word, bool missingCapital)
    {
        AudioClip clip = word.wrongLetterAudio;
        if (missingCapital && missingCapitalAudio != null)
            clip = missingCapitalAudio;

        yield return PlayVoice(clip, missingCapital
            ? $"missing capital sign for '{word.word}'"
            : $"wrong letter for '{word.word}'");
        yield return new WaitForSeconds(delayAfterVoice);
    }

    private IEnumerator HandleSupportThenRetry(SpellingWord word)
    {
        yield return PlayVoice(word.supportAudio, $"support for '{word.word}'");

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        RestartWordInput();

        yield return new WaitForSeconds(delayAfterVoice);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (waitingForRepeatChoice)
        {
            waitingForRepeatChoice = false;
            StopVoice();

            if (logDebug)
                Debug.Log("[QuizController7] Learner chose to play the quiz again.");

            StartQuizRun(playIntroOnReplay);
            return;
        }

        if (!wordActive)
            return;

        waitingForSpelling = false;
        currentMistakeCount = 0;
        RestartWordInput();

        RunFlow(PlayWordPrompt(words[currentWordIndex]));
    }

    private void HandleNext()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        waitingForRepeatChoice = false;

        if (logDebug)
            Debug.Log("[QuizController7] Learner chose to finish the quiz.");

        FinishAndReturn();
    }

    private void HandleBack()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation)
            return;

        returningToMenu = true;
        waitingForRepeatChoice = false;

        if (logDebug)
            Debug.Log("[QuizController7] Learner pressed Back - returning to the main menu.");

        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinishQuizAndAskToRepeat()
    {
        wordActive = false;
        waitingForSpelling = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        yield return PlayVoice(genericCompletedAudio, "quiz completed");

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForRepeatChoice = true;
        yield return PlayVoice(repeatQuestionAudio, "repeat question");
    }

    private void FinishAndReturn()
    {
        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        StopAllAudioSourcesInScene();

        yield return PlayVoiceIfPresent(backToMenuAudio);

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
            Debug.LogWarning("[QuizController7] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceIfPresent(yourScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceIfPresent(GetNumberAudio(totalScore));
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceIfPresent(whileYourHighestScoreIsAudio);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayVoiceIfPresent(GetNumberAudio(highScore));
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0 || number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }
}