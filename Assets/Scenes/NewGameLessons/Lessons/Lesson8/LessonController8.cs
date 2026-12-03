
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
/// Page types:
///   - InformationOnly      : plays its beats in order, then moves on.
///   - InteractivePractice  : plays its beats, then requires the learner
///                            to type the practice word correctly.
///
/// Skip feature:
///   Space twice -> Skip confirmation
///   Next/Enter  -> Confirm skip and start quiz
///   Repeat/R    -> Replay skip confirmation
///   Backspace/Delete -> Cancel skip and resume lesson
///
/// Cancellation resumes the interrupted practice prompt if practice
/// input was active. Otherwise, the current lesson page restarts.
///
/// Lesson practice is never scored.
/// </summary>
public class LessonController8 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // SHARED BRAILLE DATA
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
    // COMMUNICATION WITH QUIZ
    // -------------------------------------------------------------------------

    public event Action OnLessonPagesFinished;

    // -------------------------------------------------------------------------
    // LESSON PAGE DATA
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
        public LessonPageType pageType =
            LessonPageType.InformationOnly;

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
    // INSPECTOR
    // -------------------------------------------------------------------------

    [Header("Audio")]
    public AudioSource voiceAudioSource;

    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    public AudioClip lessonChoiceAudio;

    [Header("Skip Lesson")]
    public AudioClip skipPromptAudio;

    public KeyCode skipKey = KeyCode.Space;

    public float doublePressWindow = 0.4f;

    [Tooltip("Optional audio played when skipping is cancelled.")]
    public AudioClip skipCancelledAudio;

    [Header("Lesson Pages")]
    public List<LessonPage> lessonPages =
        new List<LessonPage>();

    [Header("Timing")]
    public float delayAfterVoice = 0.35f;

    public float noAudioTextDelay = 2f;

    public float delayAfterCorrect = 0.75f;

    [Header("Support Settings")]
    public int mistakesBeforeSupport = 3;

    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // PRIVATE STATE
    // -------------------------------------------------------------------------

    private int currentPageIndex = -1;

    private int pagePracticeMistakeCount = 0;

    private bool waitingForPagePracticeAnswer = false;

    private bool waitingForLessonChoice = false;

    private bool pageWaitingForCapitalIndicator = true;

    private readonly List<string> currentPagePracticeTypedPatterns =
        new List<string>();

    private Coroutine flowRoutine;

    private bool lessonFinished = false;

    // Skip state.
    private bool waitingForSkipConfirm = false;

    // Remembers what the learner was doing before the skip prompt.
    private bool wasWaitingForPractice = false;

    private float lastSkipKeyTime = -10f;

    private int lastSkipKeyFrame = -1;

    // -------------------------------------------------------------------------
    // UNITY EVENTS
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
                "[LessonController8] Started."
            );
        }

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        lessonFinished = false;

        StartLessonPage(0);
    }

    private void Update()
    {
        if (lessonFinished)
            return;

        // Double Space detection.
        if (Input.GetKeyDown(skipKey))
        {
            HandleSkipKeyPress();
        }

        // Backspace or Delete cancels skip confirmation.
        if (waitingForSkipConfirm)
        {
            if (Input.GetKeyDown(KeyCode.Backspace) ||
                Input.GetKeyDown(KeyCode.Delete))
            {
                CancelSkip();
            }
        }
    }

    // -------------------------------------------------------------------------
    // COROUTINE HELPERS
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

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

    private IEnumerator PlayVoice(
        float fallbackWait,
        params AudioClip[] clips)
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
        {
            yield return new WaitForSeconds(fallbackWait);
        }
    }

    // -------------------------------------------------------------------------
    // SKIP LESSON
    // -------------------------------------------------------------------------

    private void HandleSkipKeyPress()
    {
        if (lessonFinished || waitingForSkipConfirm)
            return;

        // Do not allow skip confirmation at the final lesson-choice prompt.
        if (waitingForLessonChoice)
            return;

        float now = Time.unscaledTime;

        if (now - lastSkipKeyTime <= doublePressWindow &&
            lastSkipKeyFrame != Time.frameCount)
        {
            lastSkipKeyTime = -10f;
            lastSkipKeyFrame = -1;

            RequestSkip();
        }
        else
        {
            lastSkipKeyTime = now;
            lastSkipKeyFrame = Time.frameCount;
        }
    }

    private void RequestSkip()
    {
        if (lessonFinished || waitingForSkipConfirm)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController8] Skip requested. " +
                "Waiting for confirmation."
            );
        }

        // Remember whether practice input was active.
        wasWaitingForPractice = waitingForPagePracticeAnswer;

        waitingForSkipConfirm = true;

        // Freeze normal lesson input.
        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        // Stop the interrupted lesson audio and play the skip prompt.
        RunFlow(PlaySkipPrompt());
    }

    private IEnumerator PlaySkipPrompt()
    {
        yield return PlayVoice(
            noAudioTextDelay,
            skipPromptAudio
        );
    }

    private void ConfirmSkip()
    {
        if (!waitingForSkipConfirm || lessonFinished)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController8] Skip confirmed. " +
                "Handing over to QuizController8."
            );
        }

        waitingForSkipConfirm = false;

        waitingForPagePracticeAnswer = false;
        waitingForLessonChoice = false;

        lessonFinished = true;

        StopFlow();

        if (voiceAudioSource != null)
            voiceAudioSource.Stop();

        // Notify QuizController8 that lesson pages are finished.
        OnLessonPagesFinished?.Invoke();
    }

    private void CancelSkip()
    {
        if (!waitingForSkipConfirm || lessonFinished)
            return;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController8] Skip cancelled. " +
                "Resuming interrupted lesson."
            );
        }

        waitingForSkipConfirm = false;

        RunFlow(ResumeInterruptedLesson());
    }

    private IEnumerator ResumeInterruptedLesson()
    {
        // Play optional cancellation audio first.
        if (skipCancelledAudio != null)
        {
            yield return PlayVoice(
                noAudioTextDelay,
                skipCancelledAudio
            );

            yield return new WaitForSeconds(delayAfterVoice);
        }

        // If practice input was active, replay only the practice prompt.
        if (wasWaitingForPractice &&
            currentPageIndex >= 0 &&
            currentPageIndex < lessonPages.Count)
        {
            LessonPage page = lessonPages[currentPageIndex];

            if (logDebug)
            {
                Debug.Log(
                    "[LessonController8] Resuming interactive practice: " +
                    page.title
                );
            }

            yield return AskPagePracticeInput(page);

            yield break;
        }

        // Otherwise restart the interrupted page from its beginning.
        int resumePage = currentPageIndex < 0
            ? 0
            : currentPageIndex;

        if (logDebug)
        {
            Debug.Log(
                "[LessonController8] Restarting lesson page " +
                resumePage
            );
        }

        StartLessonPage(resumePage);
    }

    // -------------------------------------------------------------------------
    // LESSON PAGES
    // -------------------------------------------------------------------------

    private void StartLessonPage(int index)
    {
        if (lessonFinished)
            return;

        if (lessonPages == null ||
            index < 0 ||
            index >= lessonPages.Count)
        {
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
                $"[LessonController8] Starting lesson page {index}: " +
                lessonPages[index].title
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

                yield return PlayVoice(
                    noAudioTextDelay,
                    beat.audio
                );

                yield return new WaitForSeconds(
                    delayAfterVoice
                );
            }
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
        waitingForPagePracticeAnswer = false;

        yield return PlayVoice(
            noAudioTextDelay,
            page.promptAudio
        );

        ResetPagePracticeInput(page);

        waitingForPagePracticeAnswer = true;
    }

    private void ResetPagePracticeInput(LessonPage page)
    {
        currentPagePracticeTypedPatterns.Clear();

        pageWaitingForCapitalIndicator =
            page.requireCapitalFirstLetter;
    }

    // -------------------------------------------------------------------------
    // PRACTICE INPUT HANDLING
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string submittedPattern)
    {
        if (waitingForSkipConfirm)
            return;

        if (lessonFinished)
            return;

        if (!waitingForPagePracticeAnswer)
            return;

        HandlePagePracticeLetterInput(submittedPattern);
    }

    private void HandlePagePracticeLetterInput(string pattern)
    {
        if (currentPageIndex < 0 ||
            currentPageIndex >= lessonPages.Count)
            return;

        LessonPage page = lessonPages[currentPageIndex];

        List<string> targetPatterns =
            page.GetTargetPatterns();

        // Capital indicator must be entered first when required.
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
            RegisterPagePracticeMistake(page);
        }
    }

    private void RegisterPagePracticeMistake(LessonPage page)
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

    // -------------------------------------------------------------------------
    // CORRECT / WRONG / SUPPORT
    // -------------------------------------------------------------------------

    private IEnumerator HandlePagePracticeCorrectAnswer(
        LessonPage page)
    {
        AudioClip clip =
            page.successAudio != null
                ? page.successAudio
                : genericCorrectAudio;

        yield return PlayVoice(
            noAudioTextDelay,
            clip
        );

        yield return new WaitForSeconds(
            delayAfterCorrect
        );

        StartLessonPage(currentPageIndex + 1);
    }

    private IEnumerator HandlePagePracticeWrongAnswer(
        LessonPage page)
    {
        AudioClip clip =
            page.wrongAudio != null
                ? page.wrongAudio
                : genericTryAgainAudio;

        yield return PlayVoice(
            noAudioTextDelay,
            clip
        );

        yield return AskPagePracticeInput(page);
    }

    private IEnumerator HandlePagePracticeSupportThenRetry(
        LessonPage page)
    {
        yield return PlayVoice(
            noAudioTextDelay,
            page.supportAudio
        );

        if (resetMistakesAfterSupport)
            pagePracticeMistakeCount = 0;

        yield return AskPagePracticeInput(page);
    }

    // -------------------------------------------------------------------------
    // END OF LESSON
    // -------------------------------------------------------------------------

    private IEnumerator FinishLessonPagesAndWaitForChoice()
    {
        waitingForLessonChoice = true;

        yield return PlayVoice(
            noAudioTextDelay,
            lessonChoiceAudio
        );
    }

    // -------------------------------------------------------------------------
    // REPEAT / NEXT HANDLERS
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        if (lessonFinished)
            return;

        // Repeat during skip confirmation replays the skip question.
        if (waitingForSkipConfirm)
        {
            if (logDebug)
            {
                Debug.Log(
                    "[LessonController8] Replaying skip prompt."
                );
            }

            RunFlow(PlaySkipPrompt());

            return;
        }

        // Repeat during interactive practice restarts its prompt.
        if (waitingForPagePracticeAnswer)
        {
            if (currentPageIndex < 0 ||
                currentPageIndex >= lessonPages.Count)
                return;

            LessonPage page = lessonPages[currentPageIndex];

            pagePracticeMistakeCount = 0;

            RunFlow(
                AskPagePracticeInput(page)
            );

            return;
        }

        // Repeat at the final lesson choice restarts the lesson.
        if (waitingForLessonChoice)
        {
            waitingForLessonChoice = false;

            StartLessonPage(0);
        }
    }

    private void HandleNext()
    {
        if (lessonFinished)
            return;

        // Next during skip confirmation confirms skipping.
        if (waitingForSkipConfirm)
        {
            ConfirmSkip();

            return;
        }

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
                "[LessonController8] Lesson pages finished. " +
                "Handing over to QuizController8."
            );
        }

        OnLessonPagesFinished?.Invoke();
    }
}
