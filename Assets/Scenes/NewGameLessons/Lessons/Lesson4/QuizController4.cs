using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class QuizController4 : MonoBehaviour
{
    [Serializable]
    public class AlphabetLetter
    {
        [Header("Identity")]
        [Tooltip("The letter this entry tests (A-Z). The correct Braille pattern is derived from this automatically.")]
        public char letter = 'A';

        [Header("Prompt")]
        [TextArea(2, 4)]
        public string promptMessage;
        public AudioClip introAudio;
        public AudioClip instructionAudio;

        [Header("Result Audio")]
        [TextArea(2, 4)]
        public string successMessage;
        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;
        public AudioClip wrongAudio;

        [Header("Support After N Mistakes")]
        [TextArea(2, 4)]
        public string supportMessage;
        public AudioClip supportAudio;

        public string GetCorrectPattern()
        {
            char upper = char.ToUpperInvariant(letter);
            return BrailleAlphabetPatterns.TryGetValue(upper, out string pattern)
                ? pattern
                : "000000";
        }
    }

    public static readonly Dictionary<char, string> BrailleAlphabetPatterns = new Dictionary<char, string>
    {
        { 'A', "100000" },
        { 'B', "110000" },
        { 'C', "100100" },
        { 'D', "100110" },
        { 'E', "100010" },
        { 'F', "110100" },
        { 'G', "110110" },
        { 'H', "110010" },
        { 'I', "010100" },
        { 'J', "010110" },
        { 'K', "101000" },
        { 'L', "111000" },
        { 'M', "101100" },
        { 'N', "101110" },
        { 'O', "101010" },
        { 'P', "111100" },
        { 'Q', "111110" },
        { 'R', "111010" },
        { 'S', "011100" },
        { 'T', "011110" },
        { 'U', "101001" },
        { 'V', "111001" },
        { 'W', "010111" },
        { 'X', "101101" },
        { 'Y', "101111" },
        { 'Z', "101011" },
    };

    public static string DescribeDots(string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return "no dots";

        List<int> dots = new List<int>();
        for (int i = 0; i < pattern.Length && i < 6; i++)
            if (pattern[i] == '1') dots.Add(i + 1);

        if (dots.Count == 0) return "no dots";
        if (dots.Count == 1) return $"Dot {dots[0]}";
        if (dots.Count == 2) return $"Dots {dots[0]} and {dots[1]}";

        string allButLast = string.Join(", ", dots.GetRange(0, dots.Count - 1));
        return $"Dots {allButLast}, and {dots[dots.Count - 1]}";
    }

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "IdentifyingAlphabetsHighScore";

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;

    [Header("Number Audios 0-100")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Scene Text")]
    [Header("Completed (after the last letter)")]
    [TextArea(2, 5)]
    public string completedMessage = "Great job! You finished the quiz.";

    [Header("Repeat-or-Finish Choice (after final score)")]
    [TextArea(2, 5)]
    public string repeatQuestionMessage = "Do you want to repeat the quiz again? Press repeat to try again, or press next to finish.";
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

    [Header("Quiz Flow")]
    [Tooltip("One entry per letter. Use the context menu 'Auto-Fill Alphabet A-Z' on this component to generate all 26 entries in order.")]
    public List<AlphabetLetter> alphabetLessons = new List<AlphabetLetter>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    [Tooltip("How long to wait after a line if no audio clip is assigned for it.")]
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private int currentLessonIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool letterActive = false;
    private bool sceneFinished = false;
    private bool waitingForChoiceAnswer = false;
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
            Debug.Log($"[QuizController4] {stopLessonPromptMessage}");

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
        waitingForChoiceAnswer = false;
        letterActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[QuizController4] Confirmed stop lesson - going to Game Menu.");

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
        waitingForChoiceAnswer = false;
        letterActive = false;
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
            Debug.Log("[QuizController4] Cancelled stop - staying on quiz and continuing audio.");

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

    public void StartQuiz(int startIndex)
    {
        TrySubscribeBackDetector();

        if (logDebug)
            Debug.Log("QuizController4 starting quiz.");

        returningToMenu = false;
        waitingForStopConfirmation = false;
        waitingForRepeatChoice = false;
        SetStopConfirmPanelActive(false);

        ResetQuizScore();
        StartLesson(startIndex);
    }

    public void StartQuiz()
    {
        StartQuiz(0);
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

        if (index < 0 || index >= alphabetLessons.Count)
        {
            RunFlow(FinalizeQuizCompletion());
            return;
        }

        currentLessonIndex = index;
        currentMistakeCount = 0;
        letterActive = true;
        sceneFinished = false;
        waitingForChoiceAnswer = false;
        waitingForRepeatChoice = false;

        if (logDebug)
            Debug.Log($"Starting quiz letter {index}: {alphabetLessons[index].letter}");

        RunFlow(PlayLessonFromBeginning(alphabetLessons[index]));
    }

    private IEnumerator PlayLessonFromBeginning(AlphabetLetter letterLesson)
    {
        yield return PlayPromptSequence(letterLesson);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForChoiceAnswer = true;
    }

    private IEnumerator PlayPromptSequence(AlphabetLetter letterLesson)
    {
        char upper = char.ToUpperInvariant(letterLesson.letter);

        string prompt = !string.IsNullOrWhiteSpace(letterLesson.promptMessage)
            ? letterLesson.promptMessage
            : $"This is the letter {upper}. Type it in Braille.";

        yield return PlayVoiceLineSequence(prompt, noAudioFallbackDelay, letterLesson.introAudio, letterLesson.instructionAudio);
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!letterActive || sceneFinished || waitingForRepeatChoice || waitingForStopConfirmation || returningToMenu)
            return;

        if (waitingForChoiceAnswer)
            HandleAlphabetAnswer(submittedPattern);
    }

    private void HandleAlphabetAnswer(string pattern)
    {
        if (!waitingForChoiceAnswer || waitingForStopConfirmation || returningToMenu) return;

        AlphabetLetter letterLesson = alphabetLessons[currentLessonIndex];
        waitingForChoiceAnswer = false;

        if (pattern == letterLesson.GetCorrectPattern())
        {
            currentMistakeCount = 0;
            letterActive = false;

            RunFlow(HandleCorrectAnswer(letterLesson));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleSupportThenRetry(letterLesson));
            else
                RunFlow(HandleWrongAnswer(letterLesson));
        }
    }

    private IEnumerator HandleCorrectAnswer(AlphabetLetter letterLesson)
    {
        SaveHighScoreIfNeeded();

        char upper = char.ToUpperInvariant(letterLesson.letter);

        string message = !string.IsNullOrWhiteSpace(letterLesson.successMessage)
            ? letterLesson.successMessage
            : $"Correct! That is {upper}.";

        AudioClip clip = letterLesson.successAudio != null ? letterLesson.successAudio : genericCorrectAudio;

        yield return PlayVoiceLine(message, clip, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartLesson(currentLessonIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(AlphabetLetter letterLesson)
    {
        string message = !string.IsNullOrWhiteSpace(letterLesson.wrongMessage)
            ? letterLesson.wrongMessage
            : "Try again.";

        AudioClip clip = letterLesson.wrongAudio != null ? letterLesson.wrongAudio : genericTryAgainAudio;

        yield return PlayVoiceLine(message, clip, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForChoiceAnswer = true;
    }

    private IEnumerator HandleSupportThenRetry(AlphabetLetter letterLesson)
    {
        string message = !string.IsNullOrWhiteSpace(letterLesson.supportMessage)
            ? letterLesson.supportMessage
            : "Here is some help. Listen carefully and try typing the letter again.";

        yield return PlayVoiceLine(message, letterLesson.supportAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        waitingForChoiceAnswer = true;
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

        if (!letterActive)
            return;

        if (sceneFinished || currentLessonIndex < 0 || currentLessonIndex >= alphabetLessons.Count)
            return;

        AlphabetLetter letterLesson = alphabetLessons[currentLessonIndex];

        letterActive = true;
        waitingForChoiceAnswer = false;
        currentMistakeCount = 0;

        RunFlow(PlayLessonFromBeginning(letterLesson));
    }

    private void HandleNext()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        if (logDebug)
            Debug.Log("[QuizController4] Next pressed at end of quiz.");

        returningToMenu = true;
        waitingForRepeatChoice = false;

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        ReturnToMenu();
    }

    private void HandleBack()
    {
        if (!waitingForRepeatChoice || returningToMenu || waitingForStopConfirmation) return;

        if (logDebug)
            Debug.Log("[QuizController4] Back pressed at end of quiz.");

        returningToMenu = true;
        waitingForRepeatChoice = false;

        RunFlow(BackToMenuFlow());
    }

    private IEnumerator FinalizeQuizCompletion()
    {
        sceneFinished = true;
        letterActive = false;
        waitingForChoiceAnswer = false;
        waitingForRepeatChoice = false;

        SaveHighScoreIfNeeded();

        yield return PlayVoiceLine(completedMessage, genericCompletedAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug)
            Debug.Log($"[QuizController4] Your score is {totalScore}, while your highest score is {highScore}.");

        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        waitingForRepeatChoice = true;
        yield return PlayVoiceLine(repeatQuestionMessage, repeatQuestionAudio, noAudioFallbackDelay);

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
            yield return new WaitForSeconds(backToMenuAudio.length);
        }

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        SaveHighScoreIfNeeded();

        if (resultReporter == null)
            resultReporter = FindFirstObjectByType<QuizResultReporter>();

        Debug.Log($"[QuizController4] ReturnToMenu called. resultReporter assigned={resultReporter != null}, score={totalScore}");

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            Debug.LogWarning("[QuizController4] No QuizResultReporter assigned - loading menu directly.");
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

    private IEnumerator PlayVoiceLine(string debugMessage, AudioClip clip, float fallbackWait)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Quiz VO] {debugMessage}");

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
        else if (fallbackWait > 0f)
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }

    private IEnumerator PlayVoiceLineSequence(string debugMessage, float fallbackWait, params AudioClip[] clips)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (logDebug && !string.IsNullOrEmpty(debugMessage))
            Debug.Log($"[Quiz VO] {debugMessage}");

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

                while (voiceAudioSource.isPlaying && !waitingForStopConfirmation && !returningToMenu)
                {
                    yield return null;
                }
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
    }
}