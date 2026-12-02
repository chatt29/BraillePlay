using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class RhymeQuizManager : MonoBehaviour
{
    public enum Choice { A, B, C }

    [Serializable]
    public class RhymeQuizQuestion
    {
        [Header("Reference (design-time only - not displayed)")]
        public string targetWord;
        public string choiceAWord;
        public string choiceBWord;
        public string choiceCWord;

        [Header("Audio Layout")]
        public AudioClip introAudio;
        public AudioClip instructionAudio;
        public AudioClip successAudio;
        public AudioClip supportAudio;

        [Header("Question Audio")]
        [Tooltip("The target word, e.g. 'cat'")]
        public AudioClip targetWordAudio;

        [Tooltip("e.g. 'Which word rhymes with cat?'")]
        public AudioClip questionPromptAudio;

        public AudioClip choiceAAudio;
        public AudioClip choiceBAudio;
        public AudioClip choiceCAudio;

        [Tooltip("e.g. 'Write the letter of your answer.'")]
        public AudioClip answerInstructionAudio;

        [Header("Answer")]
        public Choice correctChoice;
    }

    [Header("Quiz Result Reporting")]
    public QuizResultReporter resultReporter;

    [Header("Audio Source")]
    [Tooltip("Can be the same AudioSource assigned to RhymeLessonManager.")]
    public AudioSource voiceAudioSource;

    [Header("Quiz Intro Audio")]
    public AudioClip letsQuizAudio;

    [Header("Generic Feedback Audio")]
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;
    public AudioClip genericCompletedAudio;

    [Header("Final Score Audio")]
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Back To Main Menu & Long-Press")]
    public string mainMenuSceneName = "GameMenu";
    public KeyCode backKey = KeyCode.Backspace;
    public float longPressDuration = 1.5f;
    public GameObject stopLessonConfirmPanel;
    public AudioClip stopLessonPromptAudio;
    public AudioClip stayLessonAudio;
    public string stopLessonPromptMessage = "Do you want to stop the lesson? Press Enter for yes to go back to game menu, or Escape for no to stay on lesson.";
    public string stayOnLessonMessage = "Staying on lesson.";
    public float confirmInputCooldown = 0.25f;

    [Header("Quiz Questions")]
    public List<RhymeQuizQuestion> quizQuestions = new List<RhymeQuizQuestion>();

    [Header("Quiz Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    public string highScoreKey = "BrailleRhymeHighScore";

    [Header("Flow Delays")]
    public float delayAfterVoice = 0.35f;
    public float delayBetweenChoices = 0.25f;
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    private const string PatternA = "100000";
    private const string PatternB = "110000";
    private const string PatternC = "100100";

    private int currentQuizIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool quizActive = false;
    private bool quizFinished = false;
    private bool waitingForQuestionInput = false;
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

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnSubmit += HandleConfirmYesEvent;
        BrailleMapping.OnDeleteOrNo += HandleNoEvent;

        TrySubscribeBackDetector();
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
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
            Debug.Log($"[RhymeQuizManager] {stopLessonPromptMessage}");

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
        waitingForQuestionInput = false;
        quizActive = false;
        SetStopConfirmPanelActive(false);

        if (logDebug)
            Debug.Log("[RhymeQuizManager] Confirmed stop lesson - going to Game Menu.");

        StopResumeStayRoutine();
        StopFlow();
        StopAllAudioSourcesInScene();

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }

    public void ConfirmStopFromLesson()
    {
        returningToMenu = true;
        waitingForStopConfirmation = false;
        waitingForQuestionInput = false;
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
            Debug.Log("[RhymeQuizManager] Cancelled stop - staying on quiz and continuing audio.");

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

    public void BeginQuizPhase()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (logDebug)
            Debug.Log("RhymeQuizManager: beginning quiz phase.");

        RunFlow(TransitionToQuizPhase());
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

        PlayAnswerFeedback(false);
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

    private void PlayAnswerFeedback(bool isCorrect)
    {
        if (BrailleMapping.Instance == null) return;

        if (isCorrect) BrailleMapping.Instance.PlayCorrectSfx();
        else BrailleMapping.Instance.PlayWrongSfx();
    }

    private IEnumerator TransitionToQuizPhase()
    {
        yield return PlayClipAndWait(letsQuizAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        ResetQuizScore();
        StartQuizQuestion(0);
    }

    private void StartQuizQuestion(int index)
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (index < 0 || index >= quizQuestions.Count)
        {
            RunFlow(FinalizeQuizCompletion());
            return;
        }

        currentQuizIndex = index;
        currentMistakeCount = 0;
        quizActive = true;
        quizFinished = false;
        waitingForQuestionInput = false;

        RunFlow(PlayQuizFromBeginning(quizQuestions[currentQuizIndex]));
    }

    private IEnumerator PlayQuizFromBeginning(RhymeQuizQuestion question)
    {
        yield return PlayClipsSequentially(noAudioFallbackDelay, question.introAudio, question.instructionAudio);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskQuizQuestionInput(question);
    }

    private IEnumerator AskQuizQuestionInput(RhymeQuizQuestion question)
    {
        waitingForQuestionInput = true;

        yield return PlayClipAndWait(question.targetWordAudio, 0f);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(question.questionPromptAudio, 0f);
        yield return new WaitForSeconds(delayBetweenChoices);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(question.choiceAAudio, 0f);
        yield return new WaitForSeconds(delayBetweenChoices);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(question.choiceBAudio, 0f);
        yield return new WaitForSeconds(delayBetweenChoices);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(question.choiceCAudio, 0f);
        yield return new WaitForSeconds(delayBetweenChoices);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayClipAndWait(question.answerInstructionAudio, noAudioFallbackDelay);
    }

    private string GetCorrectPattern(Choice choice)
    {
        switch (choice)
        {
            case Choice.A: return PatternA;
            case Choice.B: return PatternB;
            default: return PatternC;
        }
    }

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!quizActive || quizFinished || !waitingForQuestionInput || waitingForStopConfirmation || returningToMenu)
            return;

        RhymeQuizQuestion question = quizQuestions[currentQuizIndex];
        waitingForQuestionInput = false;

        if (submittedPattern.Trim() == GetCorrectPattern(question.correctChoice))
        {
            currentMistakeCount = 0;
            quizActive = false;
            PlayAnswerFeedback(true);
            RunFlow(HandleCorrectAnswer(question));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();

            if (currentMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandleSupportThenRetry(question));
            else
                RunFlow(HandleWrongAnswer(question));
        }
    }

    private IEnumerator HandleCorrectAnswer(RhymeQuizQuestion question)
    {
        SaveHighScoreIfNeeded();
        AudioClip clip = question.successAudio != null ? question.successAudio : genericCorrectAudio;

        yield return PlayClipAndWait(clip, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterCorrect);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        StartQuizQuestion(currentQuizIndex + 1);
    }

    private IEnumerator HandleWrongAnswer(RhymeQuizQuestion question)
    {
        yield return PlayClipAndWait(genericTryAgainAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return AskQuizQuestionInput(question);
    }

    private IEnumerator HandleSupportThenRetry(RhymeQuizQuestion question)
    {
        yield return PlayClipAndWait(question.supportAudio, noAudioFallbackDelay);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resetMistakesAfterSupport)
            currentMistakeCount = 0;

        yield return AskQuizQuestionInput(question);
    }

    private void HandleRepeat()
    {
        if (returningToMenu || waitingForStopConfirmation)
            return;

        if (quizActive && currentQuizIndex >= 0 && currentQuizIndex < quizQuestions.Count)
            RunFlow(PlayQuizFromBeginning(quizQuestions[currentQuizIndex]));
    }

    private IEnumerator FinalizeQuizCompletion()
    {
        quizActive = false;
        quizFinished = true;
        SaveHighScoreIfNeeded();

        yield return PlayClipAndWait(genericCompletedAudio, noAudioFallbackDelay);
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(delayAfterVoice);

        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        if (resultReporter != null)
            resultReporter.ReportScoreAndReturn(totalScore);
        else
            Debug.LogWarning("[RhymeQuizManager] No QuizResultReporter assigned - score won't be saved or returned to GameMenu.");
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        if (voiceAudioSource == null || returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(yourScoreIsAudio, 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(GetNumberAudio(totalScore), 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(whileYourHighestScoreIsAudio, 0f);
        if (returningToMenu || waitingForStopConfirmation) yield break;

        yield return PlayClipAndWait(GetNumberAudio(highScore), 0f);
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0 || number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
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
        else if (fallbackWait > 0f && !returningToMenu && !waitingForStopConfirmation)
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }

    private IEnumerator PlayClipsSequentially(float fallbackWait, params AudioClip[] clips)
    {
        if (returningToMenu || waitingForStopConfirmation)
            yield break;

        bool playedAny = false;

        if (voiceAudioSource != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (returningToMenu || waitingForStopConfirmation)
                    yield break;

                if (clip == null) continue;
                playedAny = true;

                yield return PlayClipAndWait(clip, 0f);
            }
        }

        if (!playedAny && !returningToMenu && !waitingForStopConfirmation)
            yield return new WaitForSeconds(fallbackWait);
    }
}