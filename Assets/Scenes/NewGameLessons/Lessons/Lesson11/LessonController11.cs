
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// -----------------------------------------------------------------------------
// Shared Braille data
// Used by LessonController11 and QuizController11.
// -----------------------------------------------------------------------------

public static class BrailleCodes11
{
    public const string CapitalIndicatorPattern = "000001";

    public static readonly Dictionary<char, string> AlphabetPatterns =
        new Dictionary<char, string>
    {
        { 'A', "100000" }, { 'B', "110000" }, { 'C', "100100" }, { 'D', "100110" },
        { 'E', "100010" }, { 'F', "110100" }, { 'G', "110110" }, { 'H', "110010" },
        { 'I', "010100" }, { 'J', "010110" }, { 'K', "101000" }, { 'L', "111000" },
        { 'M', "101100" }, { 'N', "101110" }, { 'O', "101010" }, { 'P', "111100" },
        { 'Q', "111110" }, { 'R', "111010" }, { 'S', "011100" }, { 'T', "011110" },
        { 'U', "101001" }, { 'V', "111001" }, { 'W', "010111" }, { 'X', "101101" },
        { 'Y', "101111" }, { 'Z', "101011" },
    };
}

/// <summary>
/// Lesson portion of the game (audio + Braille input only).
///
/// Flow:
/// Lesson pages
///    -> Repeat or Next choice
///       Repeat -> restart lesson pages
///       Next   -> QuizController11.BeginQuiz()
///
/// Skip shortcut:
///    Press Space twice quickly -> "Do you want to skip the lesson?"
///       Next             -> Yes, skip to quiz
///       Backspace / Back -> No, continue lesson
///       Repeat           -> Hear the question again
///
/// All scoring belongs to QuizController11.
/// </summary>

public class LessonController11 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Data
    // -------------------------------------------------------------------------

    public enum LessonPageType
    {
        InformationOnly,
        InteractivePractice
    }

    [Serializable]
    public class LessonInfoBeat
    {
        public AudioClip audio;
    }

    [Serializable]
    public class LessonPage
    {
        [Header("Editor Label")]
        public string title;

        [Header("Page Type")]
        [Tooltip("Information Only: plays the beats, then moves on automatically.\nInteractive Practice: plays the beats, then requires the learner to type the practice word correctly.")]
        public LessonPageType pageType = LessonPageType.InformationOnly;

        [Header("Information Beats")]
        public List<LessonInfoBeat> informationBeats =
            new List<LessonInfoBeat>();

        [Header("Interactive Practice")]
        [Tooltip("The word the learner must type, e.g. Ham.")]
        public string practiceWord = "";

        [Tooltip("If true, the first letter must be preceded by the Braille capital indicator (Dot 6).")]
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
                        BrailleCodes11.CapitalIndicatorPattern
                    );
                }

                char upper = char.ToUpperInvariant(c);

                patterns.Add(
                    BrailleCodes11.AlphabetPatterns.TryGetValue(
                        upper,
                        out string pattern
                    )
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

    [Header("Hand-off")]
    [Tooltip("Started when the learner presses Next after the lesson pages.")]
    public QuizController11 quizController;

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
    public float delayAfterCorrect = 0.75f;

    [Tooltip("Short pause used when an audio clip is missing.")]
    public float missingAudioDelay = 0.5f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    // -------------------------------------------------------------------------
    // Skip Lesson Settings
    // -------------------------------------------------------------------------

    [Header("Skip Lesson (press Space twice)")]

    public bool enableDoubleSpaceSkip = true;

    [Tooltip("Maximum seconds between the two Space presses.")]
    public float doubleSpaceWindow = 0.4f;

    [TextArea(2, 4)]
    public string skipPromptMessage =
        "Do you want to skip the lesson? Press next to skip, or press back to continue the lesson.";

    public AudioClip skipPromptAudio;

    [TextArea(2, 4)]
    public string skipCancelledMessage =
        "Okay, continuing the lesson.";

    [Tooltip("Optional audio played when the learner answers No.")]
    public AudioClip skipCancelledAudio;

    [TextArea(2, 4)]
    public string skipConfirmedMessage =
        "Skipping the lesson.";

    [Tooltip("Optional audio played when the learner answers Yes.")]
    public AudioClip skipConfirmedAudio;

    // -------------------------------------------------------------------------
    // Debug
    // -------------------------------------------------------------------------

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private bool lessonRunning = false;
    private bool waitingForLessonChoice = false;
    private bool waitingForPagePracticeAnswer = false;
    private bool pageWaitingForCapitalIndicator = true;

    private int currentPageIndex = -1;
    private int pagePracticeMistakeCount = 0;

    private readonly List<string> currentPagePracticeTypedPatterns =
        new List<string>();

    private Coroutine flowRoutine;

    // Skip confirmation state.
    private bool awaitingSkipConfirmation = false;

    private float lastSpaceTime = -10f;

    // Prevents the second Space press from also answering the question.
    private int skipPromptFrame = -1;

    // -------------------------------------------------------------------------
    // Unity Lifecycle
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;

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

        StopFlow();
    }

    private void Start()
    {
        if (logDebug)
            Debug.Log("[LessonController11] Started.");

        lessonRunning = true;
        waitingForLessonChoice = false;
        waitingForPagePracticeAnswer = false;
        awaitingSkipConfirmation = false;

        StartLessonPage(0);
    }

    // -------------------------------------------------------------------------
    // DOUBLE SPACE DETECTION
    // -------------------------------------------------------------------------

    private void Update()
    {
        if (!enableDoubleSpaceSkip)
            return;

        if (!lessonRunning)
            return;

        if (awaitingSkipConfirmation)
            return;

        // Do not allow skipping after all lesson pages are finished.
        if (waitingForLessonChoice)
            return;

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            return;

        if (!Input.GetKeyDown(KeyCode.Space))
            return;

        float now = Time.unscaledTime;

        if (now - lastSpaceTime <= doubleSpaceWindow)
        {
            lastSpaceTime = -10f;

            RequestSkipConfirmation();
        }
        else
        {
            lastSpaceTime = now;
        }
    }

    /// <summary>
    /// Opens the skip confirmation question.
    /// </summary>
    private void RequestSkipConfirmation()
    {
        if (!lessonRunning || awaitingSkipConfirmation)
            return;

        if (waitingForLessonChoice)
            return;

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            return;

        awaitingSkipConfirmation = true;

        // Pause Braille practice input while the question is open.
        waitingForPagePracticeAnswer = false;

        // Record the frame to prevent accidental immediate confirmation.
        skipPromptFrame = Time.frameCount;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController11] Space x2 - asking whether to skip the lesson."
            );
        }

        // Stop the current lesson audio and replace its coroutine.
        StopVoice();

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        // The learner can answer while the question is playing.
        yield return PlayVoice(skipPromptAudio);
    }

    // -------------------------------------------------------------------------
    // CONFIRM SKIP (NEXT = YES)
    // -------------------------------------------------------------------------

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController11] Skip confirmed."
            );
        }

        RunFlow(SkipToQuizRoutine());
    }

    private IEnumerator SkipToQuizRoutine()
    {
        StopVoice();

        // Optional confirmation audio.
        if (skipConfirmedAudio != null)
        {
            yield return PlayVoice(skipConfirmedAudio);
        }

        yield return new WaitForSeconds(delayAfterVoice);

        lessonRunning = false;

        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[LessonController11] Lesson skipped - handing over to QuizController11."
            );
        }

        if (quizController != null)
        {
            quizController.BeginQuiz();
        }
        else
        {
            Debug.LogWarning(
                "[LessonController11] No QuizController11 assigned - the quiz cannot start."
            );
        }
    }

    // -------------------------------------------------------------------------
    // CANCEL SKIP (BACKSPACE / BACK = NO)
    // -------------------------------------------------------------------------

    private void CancelSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController11] Skip cancelled - continuing the lesson."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        StopVoice();

        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(skipCancelledAudio);

            yield return new WaitForSeconds(delayAfterVoice);
        }

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            yield break;

        // Restart the interrupted page from the beginning.
        StartLessonPage(currentPageIndex);
    }

    // -------------------------------------------------------------------------
    // Flow Helpers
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

        StopVoice();
    }

    private void StopVoice()
    {
        if (voiceAudioSource != null)
            voiceAudioSource.Stop();
    }

    // -------------------------------------------------------------------------
    // Lesson Pages
    // -------------------------------------------------------------------------

    private void StartLessonPage(int index)
    {
        if (index < 0 || index >= lessonPages.Count)
        {
            waitingForPagePracticeAnswer = false;

            RunFlow(FinishLessonPagesAndWaitForChoice());

            return;
        }

        currentPageIndex = index;

        waitingForPagePracticeAnswer = false;

        pageWaitingForCapitalIndicator = true;

        pagePracticeMistakeCount = 0;

        currentPagePracticeTypedPatterns.Clear();

        if (logDebug)
        {
            Debug.Log(
                $"[LessonController11] Starting lesson page {index}: " +
                $"{lessonPages[index].title}"
            );
        }

        RunFlow(PlayLessonPage(lessonPages[index]));
    }

    private IEnumerator PlayLessonPage(LessonPage page)
    {
        if (page.informationBeats != null)
        {
            foreach (LessonInfoBeat beat in page.informationBeats)
            {
                if (beat == null)
                    continue;

                yield return PlayVoice(beat.audio);

                yield return new WaitForSeconds(delayAfterVoice);
            }
        }

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            if (page.GetTargetPatterns().Count == 0)
            {
                Debug.LogWarning(
                    $"[LessonController11] Page {currentPageIndex} has no valid practice word. Skipping practice."
                );

                StartLessonPage(currentPageIndex + 1);

                yield break;
            }

            yield return AskPagePracticeInput(page);
        }
        else
        {
            StartLessonPage(currentPageIndex + 1);
        }
    }

    private IEnumerator AskPagePracticeInput(LessonPage page)
    {
        yield return PlayVoice(page.promptAudio);

        currentPagePracticeTypedPatterns.Clear();

        pageWaitingForCapitalIndicator =
            page.requireCapitalFirstLetter;

        waitingForPagePracticeAnswer = true;
    }

    // -------------------------------------------------------------------------
    // Practice Input
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (!lessonRunning)
            return;

        if (awaitingSkipConfirmation)
            return;

        if (waitingForPagePracticeAnswer)
        {
            HandlePagePracticeLetterInput(submittedPattern);
        }
    }

    private void HandlePagePracticeLetterInput(string pattern)
    {
        if (!waitingForPagePracticeAnswer)
            return;

        LessonPage page = lessonPages[currentPageIndex];

        List<string> targetPatterns = page.GetTargetPatterns();

        if (pageWaitingForCapitalIndicator)
        {
            if (pattern != BrailleCodes11.CapitalIndicatorPattern)
            {
                waitingForPagePracticeAnswer = false;

                pagePracticeMistakeCount++;

                if (pagePracticeMistakeCount >= mistakesBeforeSupport)
                    RunFlow(HandlePagePracticeSupportThenRetry(page));
                else
                    RunFlow(HandlePagePracticeWrongAnswer(page));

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
            pagePracticeMistakeCount++;

            if (pagePracticeMistakeCount >= mistakesBeforeSupport)
                RunFlow(HandlePagePracticeSupportThenRetry(page));
            else
                RunFlow(HandlePagePracticeWrongAnswer(page));
        }
    }

    private IEnumerator HandlePagePracticeCorrectAnswer(LessonPage page)
    {
        yield return PlayVoice(
            page.successAudio != null
                ? page.successAudio
                : genericCorrectAudio
        );

        yield return new WaitForSeconds(delayAfterCorrect);

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(LessonPage page)
    {
        yield return PlayVoice(
            page.wrongAudio != null
                ? page.wrongAudio
                : genericTryAgainAudio
        );

        pageWaitingForCapitalIndicator = true;

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(LessonPage page)
    {
        yield return PlayVoice(page.supportAudio);

        if (resetMistakesAfterSupport)
            pagePracticeMistakeCount = 0;

        pageWaitingForCapitalIndicator = true;

        yield return AskPagePracticeInput(page);
    }

    // -------------------------------------------------------------------------
    // End of Lesson: Repeat or Next
    // -------------------------------------------------------------------------

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayVoice(lessonChoiceAudio);

        // Remain waiting until Repeat or Next is pressed.
        while (waitingForLessonChoice)
            yield return null;
    }

    // -------------------------------------------------------------------------
    // Repeat
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        if (!lessonRunning)
            return;

        // If skip confirmation is open, Repeat replays the question.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController11] Repeating skip confirmation question."
                );
            }

            RunFlow(AskSkipRoutine());

            return;
        }

        // Repeat the current practice prompt.
        if (waitingForPagePracticeAnswer)
        {
            LessonPage page = lessonPages[currentPageIndex];

            pagePracticeMistakeCount = 0;

            RunFlow(AskPagePracticeInput(page));

            return;
        }

        // Repeat the entire lesson from page zero.
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            StartLessonPage(0);

            return;
        }
    }

    // -------------------------------------------------------------------------
    // Next = YES
    // -------------------------------------------------------------------------

    private void HandleNext()
    {
        if (!lessonRunning)
            return;

        // Next confirms skipping the lesson.
        if (awaitingSkipConfirmation)
        {
            if (Time.frameCount == skipPromptFrame)
                return;

            ConfirmSkip();

            return;
        }

        // Next at the end of the lesson starts the quiz.
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            lessonRunning = false;

            StopFlow();

            if (logDebug)
            {
                Debug.Log(
                    "[LessonController11] Lesson completed - starting quiz."
                );
            }

            if (quizController != null)
            {
                quizController.BeginQuiz();
            }
            else
            {
                Debug.LogWarning(
                    "[LessonController11] No QuizController11 assigned - the quiz cannot start."
                );
            }
        }
    }

    // -------------------------------------------------------------------------
    // Backspace / Back = NO
    // -------------------------------------------------------------------------

    private void HandleNo()
    {
        if (!lessonRunning)
            return;

        if (!awaitingSkipConfirmation)
            return;

        if (Time.frameCount == skipPromptFrame)
            return;

        CancelSkip();
    }

    // -------------------------------------------------------------------------
    // Audio
    // -------------------------------------------------------------------------

    private IEnumerator PlayVoice(AudioClip clip)
    {
        if (clip == null || voiceAudioSource == null)
        {
            if (logDebug)
            {
                Debug.LogWarning(
                    "[LessonController11] Missing audio clip or AudioSource."
                );
            }

            yield return new WaitForSeconds(missingAudioDelay);

            yield break;
        }

        voiceAudioSource.Stop();

        voiceAudioSource.clip = clip;

        voiceAudioSource.Play();

        yield return new WaitForSeconds(clip.length);
    }
}
