
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// LESSON PART of the scene (audio + Braille input only, no visuals).
///
/// Flow:
///   Start -> lesson page 0 -> page 1 -> ... -> last page
///         -> plays "lesson choice" audio and waits:
///              Repeat -> restart the lesson pages from page 0
///              Next   -> raises OnLessonPagesFinished
///
/// Each page is either:
///   - InformationOnly      : plays its beats in order, then moves on.
///   - InteractivePractice  : plays its beats, then requires the learner
///                            to type the practice word correctly in Braille.
///
/// Lesson practice is never scored.
///
/// SKIP LESSON:
///   Space twice -> asks whether to skip.
///   Next        -> confirms skip and starts the quiz.
///   Backspace   -> cancels skip and restarts the current page.
///   Back        -> cancels skip and restarts the current page.
///   Repeat      -> replays the skip question.
/// </summary>
public class LessonController12 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Shared Braille data
    // -------------------------------------------------------------------------

    public static readonly Dictionary<char, string> BrailleAlphabetPatterns =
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

    public const string BrailleCapitalIndicatorPattern = "000001";

    // -------------------------------------------------------------------------
    // Communication with the quiz
    // -------------------------------------------------------------------------

    public event Action OnLessonPagesFinished;

    // -------------------------------------------------------------------------
    // Lesson page data
    // -------------------------------------------------------------------------

    public enum LessonPageType
    {
        InformationOnly,
        InteractivePractice
    }

    [Serializable]
    public class LessonInfoBeat
    {
        [Tooltip("Developer reference only.")]
        [TextArea(2, 4)]
        public string transcript;

        public AudioClip audio;
    }

    [Serializable]
    public class LessonPage
    {
        [Header("Identity")]
        public string title;

        [Header("Page Type")]
        public LessonPageType pageType = LessonPageType.InformationOnly;

        [Header("Information Beats")]
        public List<LessonInfoBeat> informationBeats =
            new List<LessonInfoBeat>();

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
                    patterns.Add(BrailleCapitalIndicatorPattern);

                char upper = char.ToUpperInvariant(c);

                patterns.Add(
                    BrailleAlphabetPatterns.TryGetValue(upper, out string pattern)
                        ? pattern
                        : "000000"
                );

                isFirstLetter = false;
            }

            return patterns;
        }
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("Audio")]
    public AudioSource voiceAudioSource;
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    public AudioClip lessonChoiceAudio;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages = new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;
    public float noAudioTextDelay = 2f;
    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    // -------------------------------------------------------------------------
    // Skip lesson settings
    // -------------------------------------------------------------------------

    [Header("Skip Lesson")]
    public bool enableDoubleSpaceSkip = true;

    [Tooltip("Audio asking whether the learner wants to skip the lesson.")]
    public AudioClip skipPromptAudio;

    [Tooltip("Optional audio played after the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Maximum time between the two Space presses.")]
    public float doubleSpaceWindow = 0.4f;

    // -------------------------------------------------------------------------
    // Debug
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // Private state
    // -------------------------------------------------------------------------

    private int currentPageIndex = -1;
    private int pagePracticeMistakeCount = 0;

    private bool waitingForPagePracticeAnswer = false;
    private bool waitingForLessonChoice = false;
    private bool pageWaitingForCapitalIndicator = true;

    private readonly List<string> currentPagePracticeTypedPatterns =
        new List<string>();

    private Coroutine flowRoutine;

    // Skip state
    private bool awaitingSkipConfirmation = false;
    private bool lessonFinished = false;

    private float lastSpaceTime = -10f;

    // Prevents an input event from immediately answering the prompt
    // during the same frame that the prompt was opened.
    private int skipPromptFrame = -1;

    // -------------------------------------------------------------------------
    // Unity events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;

        // Backspace / No and Back both cancel the skip question.
        BrailleMapping.OnDeleteOrNo += HandleNo;
        BrailleMapping.OnBack += HandleNo;
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;

        BrailleMapping.OnDeleteOrNo -= HandleNo;
        BrailleMapping.OnBack -= HandleNo;
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("LessonController12 started.");

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        awaitingSkipConfirmation = false;
        lessonFinished = false;

        lastSpaceTime = -10f;
        skipPromptFrame = -1;

        StartLessonPage(0);
    }

    private void Update()
    {
        if (!enableDoubleSpaceSkip)
            return;

        if (lessonFinished || waitingForLessonChoice)
            return;

        if (!Input.GetKeyDown(KeyCode.Space))
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow)
        {
            lastSpaceTime = -10f;
            OnSpaceDoublePressed();
        }
        else
        {
            lastSpaceTime = now;
        }
    }

    // -------------------------------------------------------------------------
    // Coroutine helpers
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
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

    private IEnumerator PlayVoice(float fallbackWait, params AudioClip[] clips)
    {
        bool playedAny = false;

        if (voiceAudioSource != null && clips != null)
        {
            foreach (AudioClip clip in clips)
            {
                if (clip == null)
                    continue;

                voiceAudioSource.Stop();
                voiceAudioSource.clip = clip;
                voiceAudioSource.Play();

                playedAny = true;

                yield return new WaitForSeconds(clip.length);
            }
        }

        if (!playedAny && fallbackWait > 0f)
            yield return new WaitForSeconds(fallbackWait);
    }

    // -------------------------------------------------------------------------
    // Lesson pages
    // -------------------------------------------------------------------------

    private void StartLessonPage(int index)
    {
        if (index < 0 || index >= lessonPages.Count)
        {
            currentPageIndex = lessonPages.Count;
            RunFlow(FinishLessonPagesAndWaitForChoice());
            return;
        }

        currentPageIndex = index;

        waitingForPagePracticeAnswer = false;
        pagePracticeMistakeCount = 0;

        currentPagePracticeTypedPatterns.Clear();

        if (logDebug)
        {
            Debug.Log(
                $"Starting lesson page {index}: {lessonPages[index].title}"
            );
        }

        RunFlow(PlayLessonPage(lessonPages[index]));
    }

    private IEnumerator PlayLessonPage(LessonPage page)
    {
        foreach (LessonInfoBeat beat in page.informationBeats)
        {
            yield return PlayVoice(noAudioTextDelay, beat.audio);
            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            yield return AskPagePracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex + 1);
        }
    }

    private IEnumerator AskPagePracticeInput(LessonPage page)
    {
        yield return PlayVoice(noAudioTextDelay, page.promptAudio);

        ResetPagePracticeInput(page);
        waitingForPagePracticeAnswer = true;
    }

    private void ResetPagePracticeInput(LessonPage page)
    {
        currentPagePracticeTypedPatterns.Clear();
        pageWaitingForCapitalIndicator = page.requireCapitalFirstLetter;
    }

    // -------------------------------------------------------------------------
    // Skip lesson: double Space
    // -------------------------------------------------------------------------

    private void OnSpaceDoublePressed()
    {
        if (!enableDoubleSpaceSkip)
            return;

        if (awaitingSkipConfirmation)
            return;

        if (lessonFinished || waitingForLessonChoice)
            return;

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            return;

        awaitingSkipConfirmation = true;

        // Ignore Braille practice input while the skip question is active.
        waitingForPagePracticeAnswer = false;

        if (logDebug)
            Debug.Log("LessonController12: skip confirmation requested.");

        StartSkipPrompt();
    }

    private void StartSkipPrompt()
    {
        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        // Record the frame in which the prompt starts.
        skipPromptFrame = Time.frameCount;

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlayVoice(noAudioTextDelay, skipPromptAudio);
    }

    /// <summary>
    /// Repeat replays the skip question without cancelling it.
    /// </summary>
    private void ReplaySkipPrompt()
    {
        if (!awaitingSkipConfirmation)
            return;

        if (logDebug)
            Debug.Log("LessonController12: replaying skip question.");

        StartSkipPrompt();
    }

    /// <summary>
    /// Next confirms the skip and hands control to the quiz.
    /// </summary>
    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;
        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;
        lessonFinished = true;

        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (logDebug)
        {
            Debug.Log(
                "LessonController12: lesson skipped. Starting quiz."
            );
        }

        OnLessonPagesFinished?.Invoke();
    }

    /// <summary>
    /// Backspace or Back cancels the skip question.
    /// </summary>
    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
            Debug.Log("LessonController12: skip cancelled.");

        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(0f, skipCancelledAudio);
        }

        // Restart the page that was interrupted by the skip question.
        StartLessonPage(currentPageIndex);
    }

    // -------------------------------------------------------------------------
    // Skip question input handlers
    // -------------------------------------------------------------------------

    private void HandleNo()
    {
        if (!awaitingSkipConfirmation)
            return;

        // Ignore an input event occurring in the same frame
        // that the skip prompt was opened or replayed.
        if (Time.frameCount == skipPromptFrame)
            return;

        CancelSkip();
    }

    // -------------------------------------------------------------------------
    // Practice input handling
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!waitingForPagePracticeAnswer)
            return;

        if (awaitingSkipConfirmation || lessonFinished)
            return;

        HandlePagePracticeLetterInput(submittedPattern);
    }

    private void HandlePagePracticeLetterInput(string pattern)
    {
        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            return;

        LessonPage page = lessonPages[currentPageIndex];

        List<string> targetPatterns = page.GetTargetPatterns();

        if (pageWaitingForCapitalIndicator)
        {
            if (pattern != BrailleCapitalIndicatorPattern)
            {
                waitingForPagePracticeAnswer = false;
                RegisterPagePracticeMistake(page);
                return;
            }

            pageWaitingForCapitalIndicator = false;
            currentPagePracticeTypedPatterns.Add(pattern);

            return;
        }

        currentPagePracticeTypedPatterns.Add(pattern);

        if (currentPagePracticeTypedPatterns.Count < targetPatterns.Count)
            return;

        waitingForPagePracticeAnswer = false;

        bool isCorrect = true;

        for (int i = 0; i < targetPatterns.Count; i++)
        {
            if (currentPagePracticeTypedPatterns[i] != targetPatterns[i])
            {
                isCorrect = false;
                break;
            }
        }

        if (isCorrect)
        {
            pagePracticeMistakeCount = 0;
            RunFlow(HandlePagePracticeCorrectAnswer(page));
        }
        else
        {
            RegisterPagePracticeMistake(page);
        }
    }

    private void RegisterPagePracticeMistake(LessonPage page)
    {
        pagePracticeMistakeCount++;

        if (pagePracticeMistakeCount >= mistakesBeforeSupport)
        {
            RunFlow(HandlePagePracticeSupportThenRetry(page));
        }
        else
        {
            RunFlow(HandlePagePracticeWrongAnswer(page));
        }
    }

    // -------------------------------------------------------------------------
    // Correct / Wrong / Support
    // -------------------------------------------------------------------------

    private IEnumerator HandlePagePracticeCorrectAnswer(LessonPage page)
    {
        AudioClip clip = page.successAudio != null
            ? page.successAudio
            : genericCorrectAudio;

        yield return PlayVoice(noAudioTextDelay, clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(LessonPage page)
    {
        AudioClip clip = page.wrongAudio != null
            ? page.wrongAudio
            : genericTryAgainAudio;

        yield return PlayVoice(noAudioTextDelay, clip);

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(LessonPage page)
    {
        yield return PlayVoice(noAudioTextDelay, page.supportAudio);

        if (resetMistakesAfterSupport)
            pagePracticeMistakeCount = 0;

        yield return AskPagePracticeInput(page);
    }

    // -------------------------------------------------------------------------
    // End of lesson: Repeat or Next
    // -------------------------------------------------------------------------

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayVoice(noAudioTextDelay, lessonChoiceAudio);
    }

    // -------------------------------------------------------------------------
    // Repeat handler
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // During skip confirmation, Repeat replays the skip question.
        if (awaitingSkipConfirmation)
        {
            ReplaySkipPrompt();
            return;
        }

        if (lessonFinished)
            return;

        if (waitingForPagePracticeAnswer)
        {
            LessonPage page = lessonPages[currentPageIndex];

            pagePracticeMistakeCount = 0;

            RunFlow(AskPagePracticeInput(page));
            return;
        }

        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;
            StartLessonPage(0);
        }
    }

    // -------------------------------------------------------------------------
    // Next handler
    // -------------------------------------------------------------------------

    private void HandleNext()
    {
        // During skip confirmation, Next confirms skipping.
        if (awaitingSkipConfirmation)
        {
            ConfirmSkip();
            return;
        }

        if (lessonFinished)
            return;

        if (!waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;
        lessonFinished = true;

        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        if (logDebug)
        {
            Debug.Log(
                "LessonController12: lesson pages finished. Starting quiz."
            );
        }

        OnLessonPagesFinished?.Invoke();
    }
}
