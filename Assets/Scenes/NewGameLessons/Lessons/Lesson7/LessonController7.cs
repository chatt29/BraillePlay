
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// =============================================================================
// Shared Braille data
// =============================================================================

public static class BrailleAlphabet7
{
    /// <summary>
    /// Braille capital indicator (Dot 6).
    /// </summary>
    public const string CapitalIndicator = "000001";

    private static readonly Dictionary<char, string> Patterns =
        new Dictionary<char, string>
    {
        { 'A', "100000" }, { 'B', "110000" }, { 'C', "100100" },
        { 'D', "100110" }, { 'E', "100010" }, { 'F', "110100" },
        { 'G', "110110" }, { 'H', "110010" }, { 'I', "010100" },
        { 'J', "010110" }, { 'K', "101000" }, { 'L', "111000" },
        { 'M', "101100" }, { 'N', "101110" }, { 'O', "101010" },
        { 'P', "111100" }, { 'Q', "111110" }, { 'R', "111010" },
        { 'S', "011100" }, { 'T', "011110" }, { 'U', "101001" },
        { 'V', "111001" }, { 'W', "010111" }, { 'X', "101101" },
        { 'Y', "101111" }, { 'Z', "101011" },
    };

    public static bool TryGetPattern(char letter, out string pattern)
    {
        return Patterns.TryGetValue(
            char.ToUpperInvariant(letter),
            out pattern
        );
    }
}

// =============================================================================
// LessonController7
// =============================================================================

public class LessonController7 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Lesson page data
    // -------------------------------------------------------------------------

    public enum LessonPageType
    {
        InformationOnly,
        InteractivePractice
    }

    [Serializable]
    public class LessonPage
    {
        [Tooltip("Editor/debug label only. Never spoken.")]
        public string title;

        [Header("Page Type")]
        public LessonPageType pageType =
            LessonPageType.InformationOnly;

        [Header("Information Beats")]
        public List<AudioClip> informationAudio =
            new List<AudioClip>();

        [Header("Interactive Practice")]
        public string practiceWord = "";

        public bool requireCapitalFirstLetter = true;

        public AudioClip promptAudio;
        public AudioClip successAudio;
        public AudioClip wrongAudio;
        public AudioClip supportAudio;

        public List<string> GetTargetPatterns()
        {
            var patterns = new List<string>();

            if (string.IsNullOrEmpty(practiceWord))
                return patterns;

            bool isFirstLetter = true;

            foreach (char c in practiceWord)
            {
                if (!char.IsLetter(c))
                    continue;

                if (isFirstLetter && requireCapitalFirstLetter)
                {
                    patterns.Add(
                        BrailleAlphabet7.CapitalIndicator
                    );
                }

                if (BrailleAlphabet7.TryGetPattern(
                    c, out string pattern))
                {
                    patterns.Add(pattern);
                }
                else
                {
                    patterns.Add("000000");
                }

                isFirstLetter = false;
            }

            return patterns;
        }
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("Hand-off to the Quiz")]
    public QuizController7 quizController;

    [Header("Audio")]
    public AudioSource voiceAudioSource;

    public AudioClip lessonChoiceAudio;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages =
        new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float noAudioFallbackDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Skip Lesson")]
    public AudioClip skipPromptAudio;
    public AudioClip skipCancelledAudio;

    [Tooltip("Maximum seconds between the two Space presses.")]
    public float doubleSpaceWindow = 0.7f;

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Private state
    // -------------------------------------------------------------------------

    private int currentPageIndex = -1;

    private bool waitingForLessonChoice = false;
    private bool waitingForPracticeAnswer = false;
    private bool waitingForCapitalIndicator = false;

    private int practiceMistakeCount = 0;

    private readonly List<string> typedPatterns =
        new List<string>();

    private Coroutine flowRoutine;

    // Skip state
    private bool awaitingSkipConfirmation = false;
    private bool lessonFinished = false;

    private float lastSpaceTime = -10f;
    private int lastSpaceFrame = -1;

    private bool wasWaitingForPractice = false;

    // -------------------------------------------------------------------------
    // Unity events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted +=
            HandleBrailleChordSubmitted;

        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;

        BrailleMapping.OnSpace += HandleSpace;
        BrailleMapping.OnDeleteOrNo += HandleSkipCancel;
        BrailleMapping.OnBack += HandleSkipCancel;
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -=
            HandleBrailleChordSubmitted;

        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;

        BrailleMapping.OnSpace -= HandleSpace;
        BrailleMapping.OnDeleteOrNo -= HandleSkipCancel;
        BrailleMapping.OnBack -= HandleSkipCancel;
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("[LessonController7] Started.");

        if (quizController == null)
        {
            Debug.LogWarning(
                "[LessonController7] No QuizController7 assigned."
            );
        }

        BeginLesson();
    }

    // -------------------------------------------------------------------------
    // Public API
    // -------------------------------------------------------------------------

    public void BeginLesson()
    {
        waitingForLessonChoice = false;
        waitingForPracticeAnswer = false;
        waitingForCapitalIndicator = false;

        awaitingSkipConfirmation = false;
        lessonFinished = false;

        lastSpaceTime = -10f;
        lastSpaceFrame = -1;

        currentPageIndex = -1;

        practiceMistakeCount = 0;
        typedPatterns.Clear();

        StartLessonPage(0);
    }

    // -------------------------------------------------------------------------
    // Coroutine and audio helpers
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        if (flowRoutine != null)
        {
            StopCoroutine(flowRoutine);
            flowRoutine = null;
        }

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

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    private IEnumerator PlayVoice(
        AudioClip clip,
        string context)
    {
        if (clip == null || voiceAudioSource == null)
        {
            if (logDebug)
            {
                Debug.LogWarning(
                    $"[LessonController7] No audio for: {context}"
                );
            }

            yield return new WaitForSeconds(
                noAudioFallbackDelay
            );

            yield break;
        }

        voiceAudioSource.Stop();
        voiceAudioSource.clip = clip;
        voiceAudioSource.Play();

        yield return new WaitForSeconds(clip.length);
    }

    private static AudioClip ClipOrFallback(
        AudioClip preferred,
        AudioClip fallback)
    {
        return preferred != null ? preferred : fallback;
    }

    // -------------------------------------------------------------------------
    // Lesson pages
    // -------------------------------------------------------------------------

    private void StartLessonPage(int index)
    {
        if (index < 0 || index >= lessonPages.Count)
        {
            RunFlow(FinishLessonPagesAndWaitForChoice());
            return;
        }

        currentPageIndex = index;

        waitingForPracticeAnswer = false;
        waitingForCapitalIndicator = false;

        practiceMistakeCount = 0;
        typedPatterns.Clear();

        if (logDebug)
        {
            Debug.Log(
                $"[LessonController7] Starting page {index}: " +
                lessonPages[index].title
            );
        }

        RunFlow(PlayLessonPage(lessonPages[index]));
    }

    private IEnumerator PlayLessonPage(LessonPage page)
    {
        for (int i = 0; i < page.informationAudio.Count; i++)
        {
            yield return PlayVoice(
                page.informationAudio[i],
                $"page {currentPageIndex}, beat {i}"
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            if (page.GetTargetPatterns().Count == 0)
            {
                Debug.LogWarning(
                    $"[LessonController7] Page {currentPageIndex} " +
                    "has no valid practice word. Skipping practice."
                );

                StartLessonPage(currentPageIndex + 1);
                yield break;
            }

            yield return AskPracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex + 1);
        }
    }

    // -------------------------------------------------------------------------
    // Skip lesson
    // -------------------------------------------------------------------------

    private void HandleSpace()
    {
        if (awaitingSkipConfirmation ||
            lessonFinished ||
            waitingForLessonChoice)
        {
            return;
        }

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow &&
            lastSpaceFrame != Time.frameCount)
        {
            lastSpaceTime = -10f;
            lastSpaceFrame = -1;

            OnSpaceDoublePressed();
        }
        else
        {
            lastSpaceTime = now;
            lastSpaceFrame = Time.frameCount;
        }
    }

    private void OnSpaceDoublePressed()
    {
        if (awaitingSkipConfirmation ||
            lessonFinished ||
            waitingForLessonChoice)
        {
            return;
        }

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
        {
            return;
        }

        wasWaitingForPractice = waitingForPracticeAnswer;

        awaitingSkipConfirmation = true;
        waitingForPracticeAnswer = false;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[LessonController7] Double Space detected. " +
                "Asking whether to skip."
            );
        }

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(
            skipPromptAudio,
            "skip lesson prompt"
        );
    }

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;
        waitingForPracticeAnswer = false;
        waitingForLessonChoice = false;

        lessonFinished = true;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[LessonController7] Skip confirmed. " +
                "Starting quiz."
            );
        }

        if (quizController != null)
        {
            quizController.BeginQuiz();
        }
        else
        {
            Debug.LogError(
                "[LessonController7] Cannot start quiz: " +
                "QuizController7 is not assigned."
            );
        }
    }

    private void HandleSkipCancel()
    {
        if (!awaitingSkipConfirmation)
            return;

        CancelSkip();
    }

    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[LessonController7] Skip cancelled. " +
                "Continuing lesson."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(
                skipCancelledAudio,
                "skip cancelled"
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (wasWaitingForPractice &&
            currentPageIndex >= 0 &&
            currentPageIndex < lessonPages.Count)
        {
            LessonPage page = lessonPages[currentPageIndex];

            yield return AskPracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex);
        }

        wasWaitingForPractice = false;
    }

    // -------------------------------------------------------------------------
    // Interactive practice
    // -------------------------------------------------------------------------

    private IEnumerator AskPracticeInput(LessonPage page)
    {
        waitingForPracticeAnswer = false;

        typedPatterns.Clear();

        waitingForCapitalIndicator =
            page.requireCapitalFirstLetter;

        yield return PlayVoice(
            page.promptAudio,
            $"practice prompt, page {currentPageIndex}"
        );

        waitingForPracticeAnswer = true;
    }

    private void HandlePracticeChord(string pattern)
    {
        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
        {
            return;
        }

        LessonPage page = lessonPages[currentPageIndex];

        List<string> targetPatterns =
            page.GetTargetPatterns();

        if (waitingForCapitalIndicator)
        {
            if (pattern != BrailleAlphabet7.CapitalIndicator)
            {
                RegisterWrongPracticeAnswer(page);
                return;
            }

            waitingForCapitalIndicator = false;
            typedPatterns.Add(pattern);

            return;
        }

        typedPatterns.Add(pattern);

        if (typedPatterns.Count < targetPatterns.Count)
            return;

        waitingForPracticeAnswer = false;

        bool isCorrect = true;

        for (int i = 0; i < targetPatterns.Count; i++)
        {
            if (typedPatterns[i] != targetPatterns[i])
            {
                isCorrect = false;
                break;
            }
        }

        if (isCorrect)
        {
            practiceMistakeCount = 0;
            RunFlow(HandlePracticeCorrect(page));
        }
        else
        {
            RegisterWrongPracticeAnswer(page);
        }
    }

    private void RegisterWrongPracticeAnswer(LessonPage page)
    {
        waitingForPracticeAnswer = false;
        practiceMistakeCount++;

        if (practiceMistakeCount >= mistakesBeforeSupport)
        {
            RunFlow(
                HandlePracticeSupportThenRetry(page)
            );
        }
        else
        {
            RunFlow(HandlePracticeWrong(page));
        }
    }

    private IEnumerator HandlePracticeCorrect(LessonPage page)
    {
        AudioClip clip = ClipOrFallback(
            page.successAudio,
            genericCorrectAudio
        );

        yield return PlayVoice(
            clip,
            $"practice success, page {currentPageIndex}"
        );

        yield return new WaitForSeconds(delayAfterCorrect);

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePracticeWrong(LessonPage page)
    {
        AudioClip clip = ClipOrFallback(
            page.wrongAudio,
            genericTryAgainAudio
        );

        yield return PlayVoice(
            clip,
            $"practice wrong answer, page {currentPageIndex}"
        );

        yield return AskPracticeInput(page);
    }

    private IEnumerator HandlePracticeSupportThenRetry(
        LessonPage page)
    {
        yield return PlayVoice(
            page.supportAudio,
            $"practice support, page {currentPageIndex}"
        );

        if (resetMistakesAfterSupport)
            practiceMistakeCount = 0;

        yield return AskPracticeInput(page);
    }

    // -------------------------------------------------------------------------
    // End of lesson
    // -------------------------------------------------------------------------

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayVoice(
            lessonChoiceAudio,
            "lesson choice"
        );
    }

    // -------------------------------------------------------------------------
    // Input handling
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(
        string submittedPattern)
    {
        if (awaitingSkipConfirmation ||
            !waitingForPracticeAnswer)
        {
            return;
        }

        HandlePracticeChord(submittedPattern);
    }

    private void HandleRepeat()
    {
        // Repeat replays the skip question.
        if (awaitingSkipConfirmation)
        {
            StopFlow();
            StopVoice();

            RunFlow(AskSkipRoutine());
            return;
        }

        if (waitingForPracticeAnswer)
        {
            practiceMistakeCount = 0;

            RunFlow(
                AskPracticeInput(lessonPages[currentPageIndex])
            );

            return;
        }

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            StopVoice();

            StartLessonPage(0);
        }
    }

    private void HandleNext()
    {
        // Enter / Next confirms the skip.
        if (awaitingSkipConfirmation)
        {
            ConfirmSkip();
            return;
        }

        if (!waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        lessonFinished = true;

        StopFlow();
        StopVoice();

        if (quizController != null)
        {
            quizController.BeginQuiz();
        }
        else
        {
            Debug.LogError(
                "[LessonController7] Cannot start quiz: " +
                "QuizController7 is not assigned."
            );
        }
    }
}
