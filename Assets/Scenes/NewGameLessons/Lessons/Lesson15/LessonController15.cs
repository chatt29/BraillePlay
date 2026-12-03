
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lesson 15 – lesson pages (information beats + interactive practice).
///
/// Audio + Braille input only.
///
/// Normal flow:
/// Lesson pages -> Repeat or Next -> Quiz
///
/// Skip flow:
/// Press Space twice -> Skip confirmation
/// Next / Enter -> Skip lesson and proceed to quiz
/// Repeat -> Replay skip confirmation
/// Backspace -> Cancel skipping and replay current lesson page
/// </summary>
public class LessonController15 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Shared Braille data (QuizController15 reads these too)
    // -------------------------------------------------------------------------

    public static readonly Dictionary<char, string> BrailleAlphabetPatterns =
        new Dictionary<char, string>
    {
        { 'A', "100000" }, { 'B', "110000" },
        { 'C', "100100" }, { 'D', "100110" },
        { 'E', "100010" }, { 'F', "110100" },
        { 'G', "110110" }, { 'H', "110010" },
        { 'I', "010100" }, { 'J', "010110" },
        { 'K', "101000" }, { 'L', "111000" },
        { 'M', "101100" }, { 'N', "101110" },
        { 'O', "101010" }, { 'P', "111100" },
        { 'Q', "111110" }, { 'R', "111010" },
        { 'S', "011100" }, { 'T', "011110" },
        { 'U', "101001" }, { 'V', "111001" },
        { 'W', "010111" }, { 'X', "101101" },
        { 'Y', "101111" }, { 'Z', "101011" },
    };

    public const string BrailleCapitalIndicatorPattern = "000001";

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
        [Tooltip("Transcript of the audio (debug log only).")]
        [TextArea(2, 4)]
        public string message;

        public AudioClip audio;
    }

    [Serializable]
    public class LessonPage
    {
        [Header("Identity")]
        public string title;

        [Header("Page Type")]
        [Tooltip("Information Only: plays the beats, then moves on automatically.\nInteractive Practice: plays the beats, then requires the learner to type the practice word.")]
        public LessonPageType pageType =
            LessonPageType.InformationOnly;

        [Header("Information Beats")]
        public List<LessonInfoBeat> informationBeats =
            new List<LessonInfoBeat>();

        [Header("Interactive Practice")]
        [Tooltip("The word the learner must type, e.g. Hit.")]
        public string practiceWord = "";

        [Tooltip("If true, the first letter must be preceded by the Braille capital indicator.")]
        public bool requireCapitalFirstLetter = true;

        [TextArea(2, 4)]
        public string promptMessage;

        public AudioClip promptAudio;

        [TextArea(2, 4)]
        public string successMessage;

        public AudioClip successAudio;

        [TextArea(2, 4)]
        public string wrongMessage;

        public AudioClip wrongAudio;

        [TextArea(2, 4)]
        public string supportMessage;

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
                        BrailleCapitalIndicatorPattern
                    );
                }

                char upper = char.ToUpperInvariant(c);

                patterns.Add(
                    BrailleAlphabetPatterns.TryGetValue(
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
    // Events
    // -------------------------------------------------------------------------

    /// <summary>
    /// Fired when the learner chooses NEXT after the lesson pages
    /// or confirms skipping the lesson.
    /// </summary>
    public event Action OnLessonCompleted;

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("Audio")]
    public AudioSource voiceAudioSource;

    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Lesson Choice Prompt")]
    [TextArea(2, 5)]
    public string lessonChoiceMessage =
        "You have finished the lesson pages. Press repeat to repeat them or press next to begin the quiz.";

    public AudioClip lessonChoiceAudio;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages =
        new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    [Tooltip("Wait time used when a message has no audio clip.")]
    public float noAudioTextDelay = 2f;

    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;

    public bool resetMistakesAfterSupport = true;

    // -------------------------------------------------------------------------
    // Skip lesson settings
    // -------------------------------------------------------------------------

    [Header("Skip Lesson - Press Space Twice")]

    [Tooltip("Played after double Space is detected.")]
    public AudioClip skipPromptAudio;

    [TextArea(2, 4)]
    public string skipPromptMessage =
        "Do you want to skip the lesson? Press next to skip, or repeat to hear this question again. Press backspace to continue the lesson.";

    [Tooltip("Optional audio played when the learner cancels skipping.")]
    public AudioClip skipCancelledAudio;

    [Tooltip("Maximum seconds between the two Space presses.")]
    public float doubleSpaceWindow = 0.4f;

    // -------------------------------------------------------------------------
    // Startup
    // -------------------------------------------------------------------------

    [Header("Startup")]
    [Tooltip("Start the lesson automatically in Start().")]
    public bool autoStart = true;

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

    private int lastSpaceFrame = -1;

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted +=
            HandleBrailleChordSubmitted;

        BrailleMapping.OnRepeat += HandleRepeat;

        BrailleMapping.OnYesOrNext += HandleNext;
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -=
            HandleBrailleChordSubmitted;

        BrailleMapping.OnRepeat -= HandleRepeat;

        BrailleMapping.OnYesOrNext -= HandleNext;
    }

    private void Start()
    {
        if (logDebug)
        {
            Debug.Log(
                "[Lesson15] LessonController15 started."
            );
        }

        if (autoStart)
            BeginLesson();
    }

    private void Update()
    {
        // Double Space detection.
        if (Input.GetKeyDown(KeyCode.Space))
        {
            HandleSpacePress();
        }

        // Backspace cancels the skip confirmation.
        if (Input.GetKeyDown(KeyCode.Backspace))
        {
            if (awaitingSkipConfirmation)
            {
                CancelSkip();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Public API
    // -------------------------------------------------------------------------

    public void BeginLesson()
    {
        StopFlow();
        StopVoice();

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        awaitingSkipConfirmation = false;
        lessonFinished = false;

        pageWaitingForCapitalIndicator = true;

        lastSpaceTime = -10f;
        lastSpaceFrame = -1;

        currentPageIndex = -1;

        pagePracticeMistakeCount = 0;
        currentPagePracticeTypedPatterns.Clear();

        StartLessonPage(0);
    }

    // -------------------------------------------------------------------------
    // Flow helpers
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
        {
            voiceAudioSource.Stop();
        }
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

        waitingForPagePracticeAnswer = false;

        pagePracticeMistakeCount = 0;

        pageWaitingForCapitalIndicator = true;

        currentPagePracticeTypedPatterns.Clear();

        if (logDebug)
        {
            Debug.Log(
                $"[Lesson15] Starting lesson page {index}: " +
                lessonPages[index].title
            );
        }

        RunFlow(PlayLessonPage(lessonPages[index]));
    }

    private IEnumerator PlayLessonPage(LessonPage page)
    {
        foreach (LessonInfoBeat beat in page.informationBeats)
        {
            yield return PlaySpeech(
                beat.audio,
                beat.message,
                noAudioTextDelay
            );

            yield return new WaitForSeconds(
                delayAfterVoice
            );
        }

        if (page.pageType == LessonPageType.InteractivePractice)
        {
            if (page.GetTargetPatterns().Count == 0)
            {
                Debug.LogWarning(
                    $"[Lesson15] Page {currentPageIndex} " +
                    "has no valid practice word. Skipping practice."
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

    // -------------------------------------------------------------------------
    // Skip lesson - double Space
    // -------------------------------------------------------------------------

    private void HandleSpacePress()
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
        if (awaitingSkipConfirmation)
            return;

        if (lessonFinished || waitingForLessonChoice)
            return;

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
        {
            return;
        }

        awaitingSkipConfirmation = true;

        // Ignore Braille practice input while the skip prompt is active.
        waitingForPagePracticeAnswer = false;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[Lesson15] Double Space detected. " +
                "Asking learner whether to skip."
            );
        }

        RunFlow(AskSkipRoutine());
    }

    private IEnumerator AskSkipRoutine()
    {
        yield return PlaySpeech(
            skipPromptAudio,
            skipPromptMessage,
            noAudioTextDelay
        );
    }

    // -------------------------------------------------------------------------
    // Confirm skip
    // -------------------------------------------------------------------------

    private void ConfirmSkip()
    {
        if (!awaitingSkipConfirmation)
            return;

        awaitingSkipConfirmation = false;

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        lessonFinished = true;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[Lesson15] Skip confirmed. " +
                "Handing over to QuizController15."
            );
        }

        // Notify QuizController15 that the lesson is completed.
        OnLessonCompleted?.Invoke();
    }

    // -------------------------------------------------------------------------
    // Cancel skip
    // -------------------------------------------------------------------------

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
                "[Lesson15] Skip cancelled. " +
                "Replaying the current lesson page."
            );
        }

        RunFlow(CancelSkipRoutine());
    }

    private IEnumerator CancelSkipRoutine()
    {
        if (skipCancelledAudio != null)
        {
            yield return PlaySpeech(
                skipCancelledAudio,
                null,
                0f
            );

            yield return new WaitForSeconds(
                delayAfterVoice
            );
        }

        // Restart the current page from its beginning.
        StartLessonPage(currentPageIndex);
    }

    // -------------------------------------------------------------------------
    // Braille input - practice pages
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        // Ignore Braille input while asking the skip question.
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

        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
        {
            return;
        }

        LessonPage page = lessonPages[currentPageIndex];

        List<string> targetPatterns =
            page.GetTargetPatterns();

        if (pageWaitingForCapitalIndicator)
        {
            if (pattern != BrailleCapitalIndicatorPattern)
            {
                waitingForPagePracticeAnswer = false;

                pagePracticeMistakeCount++;

                if (pagePracticeMistakeCount >= mistakesBeforeSupport)
                {
                    RunFlow(
                        HandlePagePracticeSupportThenRetry(page)
                    );
                }
                else
                {
                    RunFlow(
                        HandlePagePracticeWrongAnswer(page)
                    );
                }

                return;
            }

            pageWaitingForCapitalIndicator = false;

            currentPagePracticeTypedPatterns.Add(pattern);

            return;
        }

        currentPagePracticeTypedPatterns.Add(pattern);

        if (currentPagePracticeTypedPatterns.Count <
            targetPatterns.Count)
        {
            return;
        }

        waitingForPagePracticeAnswer = false;

        bool isCorrect = true;

        for (int i = 0; i < targetPatterns.Count; i++)
        {
            if (currentPagePracticeTypedPatterns[i] !=
                targetPatterns[i])
            {
                isCorrect = false;
                break;
            }
        }

        if (isCorrect)
        {
            pagePracticeMistakeCount = 0;

            RunFlow(
                HandlePagePracticeCorrectAnswer(page)
            );
        }
        else
        {
            pagePracticeMistakeCount++;

            if (pagePracticeMistakeCount >= mistakesBeforeSupport)
            {
                RunFlow(
                    HandlePagePracticeSupportThenRetry(page)
                );
            }
            else
            {
                RunFlow(
                    HandlePagePracticeWrongAnswer(page)
                );
            }
        }
    }

    // -------------------------------------------------------------------------
    // Practice answer feedback
    // -------------------------------------------------------------------------

    private IEnumerator AskPagePracticeInput(LessonPage page)
    {
        string prompt = !string.IsNullOrWhiteSpace(
            page.promptMessage
        )
            ? page.promptMessage
            : $"Now it's your turn. Can you type the word {page.practiceWord}?";

        // Do not accept answers while the prompt is playing.
        waitingForPagePracticeAnswer = false;

        yield return PlaySpeech(
            page.promptAudio,
            prompt,
            noAudioTextDelay
        );

        currentPagePracticeTypedPatterns.Clear();

        pageWaitingForCapitalIndicator =
            page.requireCapitalFirstLetter;

        waitingForPagePracticeAnswer = true;
    }

    private IEnumerator HandlePagePracticeCorrectAnswer(
        LessonPage page)
    {
        string message = !string.IsNullOrWhiteSpace(
            page.successMessage
        )
            ? page.successMessage
            : $"Correct! That is {page.practiceWord}.";

        AudioClip clip = page.successAudio != null
            ? page.successAudio
            : genericCorrectAudio;

        yield return PlaySpeech(
            clip,
            message,
            noAudioTextDelay
        );

        yield return new WaitForSeconds(
            delayAfterCorrect
        );

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(
        LessonPage page)
    {
        string message = !string.IsNullOrWhiteSpace(
            page.wrongMessage
        )
            ? page.wrongMessage
            : "That's not correct. Try again.";

        AudioClip clip = page.wrongAudio != null
            ? page.wrongAudio
            : genericTryAgainAudio;

        yield return PlaySpeech(
            clip,
            message,
            noAudioTextDelay
        );

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(
        LessonPage page)
    {
        string message;

        if (!string.IsNullOrWhiteSpace(page.supportMessage))
        {
            message = page.supportMessage;
        }
        else
        {
            message = page.requireCapitalFirstLetter
                ? $"Here is some help. Remember to spell {page.practiceWord}, starting with a capital letter."
                : $"Here is some help. Remember to spell {page.practiceWord}.";
        }

        yield return PlaySpeech(
            page.supportAudio,
            message,
            noAudioTextDelay
        );

        if (resetMistakesAfterSupport)
        {
            pagePracticeMistakeCount = 0;
        }

        yield return AskPagePracticeInput(page);
    }

    // -------------------------------------------------------------------------
    // End of lesson: Repeat or Next
    // -------------------------------------------------------------------------

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlaySpeech(
            lessonChoiceAudio,
            lessonChoiceMessage,
            noAudioTextDelay
        );

        while (waitingForLessonChoice)
        {
            yield return null;
        }
    }

    // -------------------------------------------------------------------------
    // Input handling
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        // While the skip question is active, Repeat replays that question.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[Lesson15] Repeat pressed. Replaying skip question."
                );
            }

            StopFlow();
            StopVoice();

            RunFlow(AskSkipRoutine());

            return;
        }

        // Repeat the current practice prompt.
        if (waitingForPagePracticeAnswer)
        {
            if (currentPageIndex < 0 ||
                currentPageIndex >= lessonPages.Count)
            {
                return;
            }

            LessonPage page = lessonPages[currentPageIndex];

            pagePracticeMistakeCount = 0;

            RunFlow(AskPagePracticeInput(page));

            return;
        }

        // Repeat all lesson pages after the lesson choice prompt.
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            StopVoice();

            StartLessonPage(0);
        }
    }

    private void HandleNext()
    {
        // Next / Enter confirms skipping.
        if (awaitingSkipConfirmation)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[Lesson15] Next pressed. Confirming lesson skip."
                );
            }

            ConfirmSkip();

            return;
        }

        // Next only proceeds to the quiz after all pages are completed.
        if (!waitingForLessonChoice)
            return;

        waitingForLessonChoice = false;

        lessonFinished = true;

        StopFlow();
        StopVoice();

        if (logDebug)
        {
            Debug.Log(
                "[Lesson15] Lesson finished. " +
                "Handing over to QuizController15."
            );
        }

        OnLessonCompleted?.Invoke();
    }

    // -------------------------------------------------------------------------
    // Audio
    // -------------------------------------------------------------------------

    private IEnumerator PlaySpeech(
        AudioClip clip,
        string transcript,
        float fallbackWait)
    {
        if (logDebug &&
            !string.IsNullOrWhiteSpace(transcript))
        {
            Debug.Log($"[Lesson15] {transcript}");
        }

        if (clip != null && voiceAudioSource != null)
        {
            voiceAudioSource.Stop();

            voiceAudioSource.clip = clip;

            voiceAudioSource.Play();

            yield return new WaitForSeconds(clip.length);
        }
        else
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }
}
