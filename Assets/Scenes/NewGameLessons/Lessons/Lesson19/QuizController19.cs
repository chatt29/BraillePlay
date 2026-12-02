using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Lesson 19 quiz - "Miki and Nikki".
/// Owns the quiz side of the scene: Multiple Choice, True/False, the
/// "Typed Answer" question type (the learner types the answer in Braille) and
/// the "Sequence Quiz" (the learner types event numbers in story order),
/// wrong/support/repeat-story handling, scoring, high score, final
/// announcement, and the "play again or finish?" decision.
///
/// Typed Answer controls (all via the existing BrailleMapping events):
///   - Toggle dots, then Enter .... types a letter (BrailleMapping finalizes the chord).
///   - Punctuation chords ......... period / exclamation point / question mark (see settings).
///   - Space key .................. adds a space immediately (no Enter needed).
///   - Enter again (no dots) ...... asks "Do you want to submit your answer?"
///   - Enter (on the question) .... YES, submit the answer.
///   - Backspace / Back ........... NO, keep typing (while typing: erases the last character).
///   - Repeat (R) once ............ repeats the question.
///   - Repeat (R) twice ........... reads the currently typed answer aloud.
///   - Hold R for 2 seconds ....... replays the typing instructions.
///
/// Sequence Quiz controls:
///   - Number sign (dots 3,4,5,6), Enter ... turns on number input.
///   - a-i chords, Enter ................... type 1-9 (e.g. #abedc = 12543).
///   - Enter (no dots), then Enter ......... submit (only when every event is numbered).
///   - Backspace / Back .................... erases the last digit (or cancels an unused #).
///   - Repeat (R) .......................... repeats the question, then its jumbled events.
///
/// Audio-only: no UI and NO text-to-speech. Plays all audio through
/// LessonController19.PlayVoice so only one script touches the AudioSource.
/// </summary>
public class QuizController19 : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Data
    // -------------------------------------------------------------------------

    public enum AnswerChoice { A, B, C }            // Braille Dot1 / Dot2 / Dot3
    public enum TrueFalseChoice { True, False }     // Braille Dot1 / Dot2

    [Serializable]
    public class QuizQuestion
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=A, Dot2=B, Dot3=C)")]
        public AnswerChoice correctAnswer = AnswerChoice.A;

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class TrueFalseQuestion
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Correct Answer (Braille: Dot1=True, Dot2=False)")]
        public TrueFalseChoice correctAnswer = TrueFalseChoice.True;

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class TypedAnswerQuestion
    {
        [Tooltip("Optional note for authors / debug log only. e.g. How did Miki and Nikki greet their mother and father?")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Expected Answer (typed in Braille)")]
        [Tooltip("e.g. Good Morning!   Punctuation is ignored when checking unless 'Require Punctuation' is ON (see Typed Answer Settings).")]
        public string expectedAnswer;
        [Tooltip("Optional extra answers that are also accepted.")]
        public List<string> alternativeAnswers = new List<string>();

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class SequenceEvent
    {
        // Must stay the first field: Unity shows it as the list element's title ("Event 1" instead of "Element 0").
        [Tooltip("Filled in automatically.")]
        public string label;

        [Tooltip("Optional note for authors / debug log only. e.g. The girls woke up early.")]
        public string eventTranscript;
        [Tooltip("Recorded narration of this event. If 'Event Word Audio' is empty, record the number inside the clip, e.g. \"Event 1: The girls woke up early.\"")]
        public AudioClip eventAudio;
    }

    [Serializable]
    public class SequenceQuestion
    {
        [Tooltip("Optional note for authors / debug log only.")]
        [TextArea(2, 4)] public string questionTranscript;
        public AudioClip questionAudio;

        [Header("Optional sound effect played before the question")]
        public AudioClip soundEffectAudio;

        [Header("Events in JUMBLED (displayed) order: element 0 = Event 1. Use 2 to 9 events.")]
        public List<SequenceEvent> events = new List<SequenceEvent>();

        [Header("Correct chronological order as digits only, e.g. 12543")]
        public string correctOrder;

        [Header("Feedback")]
        public AudioClip successAudio;

        [Header("Support (falls back to the lesson's Support Audio if empty)")]
        public AudioClip supportAudio;
    }

    [Serializable]
    public class LessonQuiz
    {
        [Tooltip("For your own reference. Order MUST match LessonController19.lessons.")]
        public string lessonName;

        [Header("Multiple Choice (asked first)")]
        public List<QuizQuestion> questions = new List<QuizQuestion>();

        [Header("True or False (asked after Multiple Choice)")]
        public List<TrueFalseQuestion> trueFalseQuestions = new List<TrueFalseQuestion>();

        [Header("Typed Answer (asked after True or False)")]
        public List<TypedAnswerQuestion> typedQuestions = new List<TypedAnswerQuestion>();

        [Header("Sequence Quiz (asked last)")]
        public List<SequenceQuestion> sequenceQuestions = new List<SequenceQuestion>();

        [Header("Support After Mistakes (lesson-level fallback)")]
        public AudioClip supportAudio;
    }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("References")]
    public LessonController19 lessonController;
    public QuizResultReporter resultReporter;

    [Header("Quiz Data (one entry per lesson, same order as LessonController19.lessons)")]
    public List<LessonQuiz> lessonQuizzes = new List<LessonQuiz>();

    [Header("Score Settings")]
    public int fixedScore = 100;
    public int deductionPerMistake = 1;
    [Tooltip("Points are deducted once per this many total wrong answers.")]
    public int wrongAnswersPerDeduction = 3;
    public string highScoreKey = "Lesson19HighScore";

    [Header("Feedback Audio")]
    public AudioClip genericCorrectAudio;
    public AudioClip genericTryAgainAudio;

    [Header("Repeat-Story Prompt (after every wrong answer)")]
    [Tooltip("ON: after every wrong answer the learner is asked whether to hear the story again (Repeat = story, Next = try again). " +
             "OFF: for lessons WITHOUT a story - after a wrong answer the same question is simply asked again, and Repeat does not replay a story.")]
    public bool enableRepeatStoryPrompt = true;
    public AudioClip repeatStoryPromptAudio;

    [Header("Repeat-Story Confirmation (after the Repeat button replays the story)")]
    public AudioClip repeatQuestionConfirmAudio;

    [Header("Typed Answer Settings")]
    [Tooltip("Dot 6 alone. Must be typed before a letter to make it a capital (same rule as earlier lessons).")]
    public string capitalIndicatorChord = "000001";
    [Tooltip("OPTIONAL chord that also inserts a space. LEAVE EMPTY to use only the Space key. (A chord of 000000 can never be typed.)")]
    public string spaceChord = "";
    [Tooltip("Period (.) = dots 2,5,6. Pattern = Dot1..Dot6 as 0/1. Leave empty to disable.")]
    public string periodChord = "010011";
    [Tooltip("Exclamation point (!) = dots 2,3,5. Pattern = Dot1..Dot6 as 0/1. Leave empty to disable.")]
    public string exclamationChord = "011010";
    [Tooltip("Question mark (?) = dots 2,3,6. Pattern = Dot1..Dot6 as 0/1. Leave empty to disable.")]
    public string questionMarkChord = "011001";
    [Tooltip("ON: the typed . ! ? must match the expected answer. OFF: punctuation is ignored when checking.")]
    public bool requirePunctuation = false;
    [Tooltip("ON: capital letters must match (needs the capital indicator). OFF: case is ignored.")]
    public bool requireCapitalLetters = true;
    [Tooltip("Maximum characters the learner can type.")]
    public int maxAnswerLength = 40;
    [Tooltip("Speak each letter right after it is typed (recommended for blind learners).")]
    public bool speakLetterOnType = true;
    [Tooltip("Max seconds between two presses of R for them to count as a double press.")]
    public float doublePressWindow = 0.35f;
    [Tooltip("Pause between letters while reading the typed answer aloud.")]
    public float letterReadDelay = 0.12f;

    [Header("Submit Confirmation (Enter with no dots -> 'Submit your answer?' -> Enter = yes)")]
    [Tooltip("ON: the typed answer is read aloud before the 'Do you want to submit?' question.")]
    public bool readAnswerBeforeConfirm = true;
    [Tooltip("ON: Backspace also erases a letter while typing (outside the confirmation question). OFF: only Back (Esc) erases.")]
    public bool backspaceErasesWhileTyping = true;

    [Header("Replay Typing Instructions (hold R)")]
    [Tooltip("ON: holding the key for 'Instruction Hold Seconds' replays the typing instruction audio.")]
    public bool enableHoldToReplayInstructions = true;
    [Tooltip("The key to hold. Should match the key BrailleMapping uses for Repeat.")]
    public KeyCode instructionHoldKey = KeyCode.R;
    [Tooltip("How long the key must be held, in seconds.")]
    public float instructionHoldSeconds = 2f;
    [Tooltip("ON: also works during Multiple Choice / True-False questions. OFF: only during Typed Answer questions.")]
    public bool allowInstructionsOnChoiceQuestions = true;

    [Header("Typed Answer Audio (recorded clips only - no TTS)")]
    [Tooltip("Index 0 = a ... index 25 = z. Needs 26 entries.")]
    public List<AudioClip> letterAudios = new List<AudioClip>();
    [Tooltip("Said when the capital indicator is typed, and before a capital letter when reading back. e.g. \"capital\"")]
    public AudioClip capitalAudio;
    [Tooltip("Said when the Space key adds a space. Leave empty if BrailleMapping's own space sound is enough.")]
    public AudioClip spaceAudio;
    [Tooltip("Said when a period is typed and when reading back. e.g. \"period\"")]
    public AudioClip periodAudio;
    [Tooltip("Said when an exclamation point is typed and when reading back. e.g. \"exclamation point\"")]
    public AudioClip exclamationAudio;
    [Tooltip("Said when a question mark is typed and when reading back. e.g. \"question mark\"")]
    public AudioClip questionMarkAudio;
    [Tooltip("Said when Back erases a character. e.g. \"erased\"")]
    public AudioClip eraseAudio;
    [Tooltip("Said when the learner tries to submit with nothing typed. e.g. \"You have not typed anything yet.\"")]
    public AudioClip emptyAnswerAudio;
    [Tooltip("Said before reading the typed answer. e.g. \"Your answer is\"")]
    public AudioClip yourAnswerIsAudio;
    [Tooltip("Played once, after the first typed question (and again when R is held). e.g. \"Type each letter, then press Enter. Press Space for a space. Press Enter again when you are done. Press R twice to hear what you typed.\"")]
    public AudioClip typingInstructionAudio;
    [Tooltip("Asked after Enter is pressed with no dots. e.g. \"Do you want to submit your answer? Press Enter to submit, or Backspace to keep typing.\"")]
    public AudioClip confirmSubmitAudio;
    [Tooltip("Said when the learner answers No to the submit question. e.g. \"Okay, keep typing.\" (optional)")]
    public AudioClip keepTypingAudio;

    [Header("Sequence Quiz Settings")]
    [Tooltip("Number sign (#) = dots 3,4,5,6. Pattern = Dot1..Dot6 as 0/1.")]
    public string numberSignChord = "001111";
    [Tooltip("ON: the jumbled events are read automatically after each sequence question.")]
    public bool readEventsAfterQuestion = true;
    [Tooltip("ON: after a wrong sequence answer, offer the story again (same as other quiz types; needs 'Enable Repeat Story Prompt'). OFF: just ask the sequence question again.")]
    public bool sequenceUsesStoryPrompt = true;
    [Tooltip("Pause between events while they are read.")]
    public float eventReadDelay = 0.5f;

    [Header("Sequence Quiz Audio (recorded clips only - no TTS)")]
    [Tooltip("Plays before the first sequence question. Input is locked until it ends. e.g. \"Listen to the events. Type their numbers in the order they happened in the story. First type the number sign, dots 3 4 5 6, and press Enter. Then type A for 1, B for 2, C for 3, D for 4, E for 5, pressing Enter after each. Do not use spaces. Press R to hear the question and events again. When you are done, press Enter again, then Enter to submit.\"")]
    public AudioClip sequenceInstructionAudio;
    [Tooltip("Optional. \"Event\", played before the number and the event clip. Leave empty if each event clip already says \"Event 1: ...\".")]
    public AudioClip eventWordAudio;
    [Tooltip("Said when the number sign is typed. e.g. \"number sign\"")]
    public AudioClip numberSignAudio;
    [Tooltip("e.g. \"Type the number sign first.\"")]
    public AudioClip needNumberSignAudio;
    [Tooltip("e.g. \"That is not one of the event numbers.\"")]
    public AudioClip invalidNumberAudio;
    [Tooltip("e.g. \"You already used that number.\"")]
    public AudioClip repeatedNumberAudio;
    [Tooltip("e.g. \"Do not use spaces.\"")]
    public AudioClip noSpaceAudio;
    [Tooltip("e.g. \"Your sequence is not complete. Type a number for every event.\"")]
    public AudioClip incompleteSequenceAudio;

    [Header("Final Score Audio")]
    public AudioClip genericCompletedAudio;
    public AudioClip yourScoreIsAudio;
    public AudioClip whileYourHighestScoreIsAudio;
    [Tooltip("Index = number. Needs entries 0-100.")]
    public List<AudioClip> numberAudios = new List<AudioClip>();

    [Header("Play Again? (played after the high score announcement)")]
    [Tooltip("e.g. \"Do you want to repeat again? Press Repeat to play again or Next to finish.\"")]
    public AudioClip repeatQuestionAudio;

    [Header("Back To Main Menu")]
    [Tooltip("Only used if no QuizResultReporter is assigned. Must be added in File > Build Settings.")]
    public string mainMenuSceneName = "GameMenu";
    [Tooltip("Optional cue, e.g. 'Going back to the main menu.' Played only when Back is pressed at the end.")]
    public AudioClip backToMenuAudio;

    [Header("Flow Settings")]
    public float delayAfterCorrect = 0.75f;
    [Tooltip("Consecutive wrong answers on the same question before the Support audio plays. The repeat-story prompt still plays after EVERY wrong answer.")]
    public int mistakesBeforeSupport = 3;
    public bool resetMistakesAfterSupport = true;

    [Header("Debug")]
    public bool logDebug = true;

    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private enum QuizState
    {
        Inactive,                   // lesson phase, or between lessons
        SequenceInstructions,       // Sequence Quiz instructions playing: all input is ignored
        AwaitingAnswer,             // Multiple Choice / True-False: question playing / listening for Dot1-3
        AwaitingTypedAnswer,        // Typed Answer: learner is typing in Braille
        AwaitingSubmitConfirmation, // Typed Answer: "Submit your answer?" Enter = yes, Backspace/Back = no
        CorrectFeedback,            // success audio playing (Repeat ignored)
        WrongFeedback,              // wrong / support / repeat-story prompt playing
        AwaitingRepeatConfirmation, // Next re-asks the question, Repeat replays the story
        AwaitingEndDecision         // final prompt: Repeat = play again, Next/Back = finish
    }

    private enum QuestionKind { MultipleChoice, TrueFalse, Typed, Sequence }

    private QuizState state = QuizState.Inactive;

    private int currentLessonIndex = -1;
    private int currentQuestionIndex = -1;
    private int currentMistakeCount = 0;
    private int totalWrongCount = 0;
    private int totalScore = 100;
    private int highScore = 0;

    private bool returningToMenu = false;
    private bool typingInstructionPlayed = false;
    private bool sequenceInstructionPlayed = false;   // reset for each lesson

    // Typed answer buffer
    private readonly StringBuilder typedAnswer = new StringBuilder();
    private bool pendingCapital = false;
    private bool numberMode = false;                  // Sequence Quiz: number sign is active

    // Single / double press of R (typed questions only)
    private int repeatTapCount = 0;
    private Coroutine repeatTapRoutine;

    // Hold-R tracking (replays the typing instructions)
    private float repeatHoldStartTime = -1f;
    private bool repeatHoldTriggered = false;

    private Coroutine flowRoutine;

    private struct ActiveQuestionData
    {
        public QuestionKind kind;
        public string questionTranscript;
        public AudioClip questionAudio;
        public AudioClip soundEffectAudio;
        public AudioClip successAudio;
        public AudioClip supportAudio;
        public List<string> acceptedAnswers;   // typed questions only
        public List<SequenceEvent> events;     // sequence questions only
        public string correctOrder;            // sequence questions only
    }

    // Standard (Grade 1) Braille letters. Pattern = Dot1..Dot6 left to right, 1 = raised.
    private static readonly Dictionary<string, char> BrailleLetters = new Dictionary<string, char>
    {
        { "100000", 'a' }, { "110000", 'b' }, { "100100", 'c' }, { "100110", 'd' }, { "100010", 'e' },
        { "110100", 'f' }, { "110110", 'g' }, { "110010", 'h' }, { "010100", 'i' }, { "010110", 'j' },
        { "101000", 'k' }, { "111000", 'l' }, { "101100", 'm' }, { "101110", 'n' }, { "101010", 'o' },
        { "111100", 'p' }, { "111110", 'q' }, { "111010", 'r' }, { "011100", 's' }, { "011110", 't' },
        { "101001", 'u' }, { "111001", 'v' }, { "010111", 'w' }, { "101101", 'x' }, { "101111", 'y' },
        { "101011", 'z' }
    };

    // -------------------------------------------------------------------------
    // Unity Events
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        BrailleMapping.OnBrailleChordSubmitted += HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat += HandleRepeat;
        BrailleMapping.OnYesOrNext += HandleNext;
        BrailleMapping.OnBack += HandleBack;
        BrailleMapping.OnSubmit += HandleSubmit;          // Enter pressed with NO dots pending
        BrailleMapping.OnDeleteOrNo += HandleDeleteOrNo;  // Backspace
        BrailleMapping.OnSpace += HandleSpace;            // Space key
    }

    private void OnDisable()
    {
        BrailleMapping.OnBrailleChordSubmitted -= HandleBrailleChordSubmitted;
        BrailleMapping.OnRepeat -= HandleRepeat;
        BrailleMapping.OnYesOrNext -= HandleNext;
        BrailleMapping.OnBack -= HandleBack;
        BrailleMapping.OnSubmit -= HandleSubmit;
        BrailleMapping.OnDeleteOrNo -= HandleDeleteOrNo;
        BrailleMapping.OnSpace -= HandleSpace;

        CancelRepeatTaps();
        ResetHoldTracking();
    }

    private void Start()
    {
        if (lessonController == null)
            Debug.LogError("[QuizController19] lessonController is not assigned.");
        else if (lessonQuizzes.Count != lessonController.LessonCount)
            Debug.LogWarning($"[QuizController19] lessonQuizzes ({lessonQuizzes.Count}) and lessons ({lessonController.LessonCount}) have different counts. They must match by index.");

        if (letterAudios == null || letterAudios.Count < 26)
            Debug.LogWarning("[QuizController19] letterAudios needs 26 clips (a-z) so typed letters can be spoken.");

        ValidateSequenceQuestions();

        ResetQuizScore();
    }

    // -------------------------------------------------------------------------
    // Inspector helpers (Sequence Quiz)
    // -------------------------------------------------------------------------

    private void OnValidate()
    {
        if (lessonQuizzes == null) return;

        foreach (LessonQuiz quiz in lessonQuizzes)
        {
            if (quiz?.sequenceQuestions == null) continue;

            foreach (SequenceQuestion question in quiz.sequenceQuestions)
            {
                if (question?.events == null) continue;

                for (int i = 0; i < question.events.Count; i++)
                {
                    if (question.events[i] != null)
                        question.events[i].label = $"Event {i + 1}";
                }
            }
        }
    }

    /// <summary>Right-click the component title (or use its three-dot menu) to run this.
    /// Fills the first sequence question of the first lesson. Assigned audio clips are kept.</summary>
    [ContextMenu("Fill Finn Sequence Quiz")]
    private void FillFinnSequenceQuiz()
    {
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObject(this, "Fill Finn Sequence Quiz");
#endif
        string[] transcripts =
        {
            "Finn was swimming happily in the sea.",
            "Brutus chased Finn.",
            "Finn hid behind a rock.",
            "Brutus, the big fish, was looking for food.",
            "Finn and his friends formed a giant fish."
        };

        if (lessonQuizzes.Count == 0) lessonQuizzes.Add(new LessonQuiz());
        LessonQuiz quiz = lessonQuizzes[0];
        if (quiz.sequenceQuestions.Count == 0) quiz.sequenceQuestions.Add(new SequenceQuestion());
        SequenceQuestion question = quiz.sequenceQuestions[0];

        question.questionTranscript = "Arrange the events in the order they happened in the story Finn and the Big Fish.";
        question.correctOrder = "14235";   // the learner types #14235

        while (question.events.Count < transcripts.Length) question.events.Add(new SequenceEvent());
        while (question.events.Count > transcripts.Length) question.events.RemoveAt(question.events.Count - 1);

        for (int i = 0; i < transcripts.Length; i++)
        {
            if (question.events[i] == null) question.events[i] = new SequenceEvent();
            question.events[i].eventTranscript = transcripts[i];
        }

        OnValidate();
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    // -------------------------------------------------------------------------
    // Public API (used by LessonController19)
    // -------------------------------------------------------------------------

    /// <summary>Called by the lesson once its prompt + story are finished.</summary>
    public void BeginQuestions(int lessonIndex)
    {
        currentLessonIndex = lessonIndex;
        currentQuestionIndex = 0;
        currentMistakeCount = 0;
        sequenceInstructionPlayed = false;

        if (logDebug)
            Debug.Log($"[Quiz] Starting questions for lesson {lessonIndex}");

        RunFlow(AskQuestion(currentQuestionIndex));
    }

    /// <summary>Called by the lesson after the last lesson has finished.</summary>
    public void BeginFinalResults()
    {
        RunFlow(FinalizeQuiz());
    }

    // -------------------------------------------------------------------------
    // Flow helper
    // -------------------------------------------------------------------------

    private void RunFlow(IEnumerator routine)
    {
        StopFlow();
        lessonController.StopVoice();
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

    // -------------------------------------------------------------------------
    // Score
    // -------------------------------------------------------------------------

    private void ResetQuizScore()
    {
        totalWrongCount = 0;
        totalScore = fixedScore;
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
        typingInstructionPlayed = false;
    }

    private void AddMistake()
    {
        totalWrongCount++;

        int deductions = totalWrongCount / Mathf.Max(1, wrongAnswersPerDeduction);
        totalScore = Mathf.Max(0, fixedScore - (deductions * deductionPerMistake));

        if (logDebug)
            Debug.Log($"[AddMistake] totalWrongCount={totalWrongCount}, deductions={deductions}, totalScore={totalScore}");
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

    // -------------------------------------------------------------------------
    // Question lookup (Multiple Choice -> True/False -> Typed Answer -> Sequence)
    // -------------------------------------------------------------------------

    private LessonQuiz GetLessonQuiz(int lessonIndex)
    {
        if (lessonQuizzes == null || lessonIndex < 0 || lessonIndex >= lessonQuizzes.Count)
            return null;
        return lessonQuizzes[lessonIndex];
    }

    private int GetTotalQuestionCount(LessonQuiz quiz)
    {
        if (quiz == null) return 0;
        return (quiz.questions?.Count ?? 0)
             + (quiz.trueFalseQuestions?.Count ?? 0)
             + (quiz.typedQuestions?.Count ?? 0)
             + (quiz.sequenceQuestions?.Count ?? 0);
    }

    private ActiveQuestionData GetActiveQuestionData(LessonQuiz quiz, int index)
    {
        int mcCount = quiz.questions?.Count ?? 0;
        int tfCount = quiz.trueFalseQuestions?.Count ?? 0;

        if (index < mcCount)
        {
            QuizQuestion q = quiz.questions[index];
            return new ActiveQuestionData
            {
                kind = QuestionKind.MultipleChoice,
                questionTranscript = q.questionTranscript,
                questionAudio = q.questionAudio,
                soundEffectAudio = q.soundEffectAudio,
                successAudio = q.successAudio,
                supportAudio = q.supportAudio
            };
        }

        if (index < mcCount + tfCount)
        {
            TrueFalseQuestion tf = quiz.trueFalseQuestions[index - mcCount];
            return new ActiveQuestionData
            {
                kind = QuestionKind.TrueFalse,
                questionTranscript = tf.questionTranscript,
                questionAudio = tf.questionAudio,
                soundEffectAudio = tf.soundEffectAudio,
                successAudio = tf.successAudio,
                supportAudio = tf.supportAudio
            };
        }

        int typedCount = quiz.typedQuestions?.Count ?? 0;

        if (index >= mcCount + tfCount + typedCount)
        {
            SequenceQuestion sq = quiz.sequenceQuestions[index - mcCount - tfCount - typedCount];
            return new ActiveQuestionData
            {
                kind = QuestionKind.Sequence,
                questionTranscript = sq.questionTranscript,
                questionAudio = sq.questionAudio,
                soundEffectAudio = sq.soundEffectAudio,
                successAudio = sq.successAudio,
                supportAudio = sq.supportAudio,
                events = sq.events ?? new List<SequenceEvent>(),
                correctOrder = (sq.correctOrder ?? string.Empty).Trim()
            };
        }

        TypedAnswerQuestion tq = quiz.typedQuestions[index - mcCount - tfCount];
        List<string> accepted = new List<string>();
        if (!string.IsNullOrWhiteSpace(tq.expectedAnswer)) accepted.Add(tq.expectedAnswer);
        if (tq.alternativeAnswers != null) accepted.AddRange(tq.alternativeAnswers);

        return new ActiveQuestionData
        {
            kind = QuestionKind.Typed,
            questionTranscript = tq.questionTranscript,
            questionAudio = tq.questionAudio,
            soundEffectAudio = tq.soundEffectAudio,
            successAudio = tq.successAudio,
            supportAudio = tq.supportAudio,
            acceptedAnswers = accepted
        };
    }

    // -------------------------------------------------------------------------
    // Asking a question
    // -------------------------------------------------------------------------

    private IEnumerator AskQuestion(int questionIndex)
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);

        if (questionIndex < 0 || questionIndex >= GetTotalQuestionCount(quiz))
        {
            // No (more) questions -> lesson complete.
            CompleteCurrentLesson();
            yield break;
        }

        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        // Fresh question -> fresh typing buffer. (Repeating a question does NOT come through here.)
        ClearTypedAnswer();
        CancelRepeatTaps();

        // Sequence Quiz: the instructions must finish before the first sequence
        // question is presented. All input is ignored while they play.
        if (data.kind == QuestionKind.Sequence && !sequenceInstructionPlayed)
        {
            state = QuizState.SequenceInstructions;

            if (sequenceInstructionAudio != null)
            {
                yield return lessonController.PlayVoice(sequenceInstructionAudio);
                yield return new WaitForSeconds(lessonController.DelayAfterVoice);
            }

            sequenceInstructionPlayed = true;
        }

        // The learner may start answering while the question is still playing.
        // Sequence answers are typed, so they share the typed-answer states.
        state = data.kind == QuestionKind.Typed || data.kind == QuestionKind.Sequence
            ? QuizState.AwaitingTypedAnswer
            : QuizState.AwaitingAnswer;

        if (data.soundEffectAudio != null)
        {
            yield return lessonController.PlayVoice(data.soundEffectAudio);
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        }

        yield return lessonController.PlayVoice(data.questionAudio, data.questionTranscript);

        // Explain how typing works, the first time a typed question is asked.
        if (data.kind == QuestionKind.Typed && !typingInstructionPlayed)
        {
            typingInstructionPlayed = true;

            if (typingInstructionAudio != null)
            {
                yield return new WaitForSeconds(lessonController.DelayAfterVoice);
                yield return lessonController.PlayVoice(typingInstructionAudio);
            }
        }

        if (data.kind == QuestionKind.Sequence && readEventsAfterQuestion)
        {
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
            yield return ReadSequenceEvents();
        }
    }

    private void CompleteCurrentLesson()
    {
        state = QuizState.Inactive;
        lessonController.AdvanceToNextLesson();
    }

    // -------------------------------------------------------------------------
    // Input: Braille chords (BrailleMapping fires this when Enter is pressed WITH dots toggled)
    // -------------------------------------------------------------------------

    private void HandleBrailleChordSubmitted(string pattern)
    {
        switch (state)
        {
            case QuizState.AwaitingAnswer:
                HandleChoiceChord(pattern);
                break;

            case QuizState.AwaitingTypedAnswer:
                if (IsSequenceQuestion()) HandleSequenceChord(pattern);
                else HandleTypingChord(pattern);
                break;

            case QuizState.AwaitingSubmitConfirmation:
                // The learner typed another letter instead of answering the question:
                // treat it as "keep typing" and add the letter.
                state = QuizState.AwaitingTypedAnswer;
                if (IsSequenceQuestion()) HandleSequenceChord(pattern);
                else HandleTypingChord(pattern);
                break;
        }
    }

    /// <summary>Multiple Choice (Dot1/2/3) and True/False (Dot1/2).</summary>
    private void HandleChoiceChord(string pattern)
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        if (quiz == null) return;

        int mcCount = quiz.questions?.Count ?? 0;
        bool isCorrect;

        if (currentQuestionIndex < mcCount)
        {
            AnswerChoice userAnswer;

            if (pattern == "100000") userAnswer = AnswerChoice.A;
            else if (pattern == "010000") userAnswer = AnswerChoice.B;
            else if (pattern == "001000") userAnswer = AnswerChoice.C;
            else return;

            isCorrect = userAnswer == quiz.questions[currentQuestionIndex].correctAnswer;
        }
        else
        {
            TrueFalseChoice userAnswer;

            if (pattern == "100000") userAnswer = TrueFalseChoice.True;
            else if (pattern == "010000") userAnswer = TrueFalseChoice.False;
            else return;

            isCorrect = userAnswer == quiz.trueFalseQuestions[currentQuestionIndex - mcCount].correctAnswer;
        }

        ResolveAnswer(isCorrect);
    }

    /// <summary>Typed Answer: capital indicator, optional space chord, punctuation, or a letter.</summary>
    private void HandleTypingChord(string pattern)
    {
        // Capital indicator (Dot 6): the NEXT letter becomes a capital.
        if (pattern == capitalIndicatorChord)
        {
            pendingCapital = true;
            if (speakLetterOnType && capitalAudio != null)
                RunFlow(PlayClipOnly(capitalAudio));
            return;
        }

        // Optional space chord (leave Space Chord empty in the Inspector to use only the Space key).
        if (!string.IsNullOrEmpty(spaceChord) && pattern == spaceChord)
        {
            AddSpace();
            return;
        }

        // Punctuation: period, exclamation point, question mark.
        if (!string.IsNullOrEmpty(periodChord) && pattern == periodChord)
        {
            AddPunctuation('.');
            return;
        }

        if (!string.IsNullOrEmpty(exclamationChord) && pattern == exclamationChord)
        {
            AddPunctuation('!');
            return;
        }

        if (!string.IsNullOrEmpty(questionMarkChord) && pattern == questionMarkChord)
        {
            AddPunctuation('?');
            return;
        }

        if (typedAnswer.Length >= maxAnswerLength) return;

        // Letter.
        if (!BrailleLetters.TryGetValue(pattern, out char letter))
            return;   // not a letter chord: ignore

        if (pendingCapital)
        {
            letter = char.ToUpperInvariant(letter);
            pendingCapital = false;
        }

        typedAnswer.Append(letter);

        if (logDebug)
            Debug.Log($"[Typed] \"{typedAnswer}\"");

        if (speakLetterOnType)
            RunFlow(PlayClipOnly(GetLetterAudio(letter)));
    }

    /// <summary>Adds . ! or ? to the typed answer. Ignored at the very start of the answer.</summary>
    private void AddPunctuation(char mark)
    {
        pendingCapital = false;

        if (typedAnswer.Length >= maxAnswerLength) return;

        // Nothing to punctuate yet.
        if (typedAnswer.Length == 0) return;

        typedAnswer.Append(mark);

        if (logDebug)
            Debug.Log($"[Typed] \"{typedAnswer}\"");

        if (speakLetterOnType)
            RunFlow(PlayClipOnly(GetPunctuationAudio(mark)));
    }

    private AudioClip GetPunctuationAudio(char mark)
    {
        switch (mark)
        {
            case '.': return periodAudio;
            case '!': return exclamationAudio;
            case '?': return questionMarkAudio;
            default: return null;
        }
    }

    private static bool IsSupportedPunctuation(char c)
    {
        return c == '.' || c == '!' || c == '?';
    }

    // -------------------------------------------------------------------------
    // Sequence Quiz
    // -------------------------------------------------------------------------

    private bool IsSequenceQuestion()
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        if (quiz == null) return false;

        int firstSequenceIndex = GetTotalQuestionCount(quiz) - (quiz.sequenceQuestions?.Count ?? 0);
        return currentQuestionIndex >= firstSequenceIndex
            && currentQuestionIndex < GetTotalQuestionCount(quiz);
    }

    private ActiveQuestionData GetCurrentQuestionData()
    {
        return GetActiveQuestionData(GetLessonQuiz(currentLessonIndex), currentQuestionIndex);
    }

    /// <summary>Number sign turns number input on; after it, a-i become 1-9 (j = 0).
    /// Number input stays on for the whole sequence. Typing the sign again is harmless,
    /// so both "#abc" and "#a #b #c" work. Rejected input is never added to the answer.</summary>
    private void HandleSequenceChord(string pattern)
    {
        if (pattern == numberSignChord)
        {
            numberMode = true;
            PlayCue(numberSignAudio);
            return;
        }

        if (!BrailleLetters.TryGetValue(pattern, out char letter) || letter > 'j')
        {
            PlayCue(invalidNumberAudio);
            return;
        }

        if (!numberMode)
        {
            PlayCue(needNumberSignAudio);
            return;
        }

        char digit = letter == 'j' ? '0' : (char)('1' + (letter - 'a'));
        int eventCount = GetCurrentQuestionData().events.Count;
        int number = digit - '0';

        if (number < 1 || number > eventCount)
        {
            PlayCue(invalidNumberAudio);
            return;
        }

        // This also stops the answer from growing past the number of events.
        if (typedAnswer.ToString().IndexOf(digit) >= 0)
        {
            PlayCue(repeatedNumberAudio);
            return;
        }

        typedAnswer.Append(digit);

        if (logDebug)
            Debug.Log($"[Sequence] \"{typedAnswer}\"");

        if (speakLetterOnType)
            PlayCue(GetNumberAudio(number));
    }

    /// <summary>True only if every event number 1..eventCount appears exactly once, with nothing else.</summary>
    private static bool IsCompleteSequence(string answer, int eventCount)
    {
        if (eventCount < 2 || eventCount > 9) return false;
        if (answer == null || answer.Length != eventCount) return false;

        for (int n = 1; n <= eventCount; n++)
        {
            if (answer.IndexOf((char)('0' + n)) < 0) return false;
        }

        return true;
    }

    /// <summary>R: the current question followed by its jumbled events.</summary>
    private IEnumerator RepeatSequenceQuestion()
    {
        yield return RepeatCurrentQuestion();
        yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        yield return ReadSequenceEvents();
    }

    /// <summary>Reads the current question's events in displayed order, with their numbers.</summary>
    private IEnumerator ReadSequenceEvents()
    {
        if (!IsSequenceQuestion()) yield break;

        List<SequenceEvent> events = GetCurrentQuestionData().events;

        for (int i = 0; i < events.Count; i++)
        {
            if (logDebug)
                Debug.Log($"[Sequence] Event {i + 1}: {events[i].eventTranscript}");

            if (eventWordAudio != null)
            {
                yield return lessonController.PlayVoice(eventWordAudio);

                AudioClip numberClip = GetNumberAudio(i + 1);
                if (numberClip != null)
                    yield return lessonController.PlayVoice(numberClip);
            }

            if (events[i].eventAudio != null)
                yield return lessonController.PlayVoice(events[i].eventAudio, events[i].eventTranscript);

            yield return new WaitForSeconds(eventReadDelay);
        }
    }

    private void PlayCue(AudioClip clip)
    {
        if (clip != null)
            RunFlow(PlayClipOnly(clip));
    }

    private bool IsStoryPromptEnabled()
    {
        return enableRepeatStoryPrompt && (sequenceUsesStoryPrompt || !IsSequenceQuestion());
    }

    private void ValidateSequenceQuestions()
    {
        bool any = false;

        for (int l = 0; l < lessonQuizzes.Count; l++)
        {
            List<SequenceQuestion> list = lessonQuizzes[l]?.sequenceQuestions;
            if (list == null) continue;

            for (int i = 0; i < list.Count; i++)
            {
                any = true;
                SequenceQuestion q = list[i];
                string where = $"[QuizController19] Lesson {l}, sequence question {i + 1}";
                int count = q.events?.Count ?? 0;

                if (!IsCompleteSequence((q.correctOrder ?? string.Empty).Trim(), count))
                    Debug.LogError($"{where}: needs 2-9 events, and 'correctOrder' must use each number 1-{count} exactly once.");

                if (q.events != null && q.events.Exists(e => e == null || e.eventAudio == null))
                    Debug.LogWarning($"{where}: an event has no audio clip.");
            }
        }

        if (any && sequenceInstructionAudio == null)
            Debug.LogWarning("[QuizController19] sequenceInstructionAudio is not assigned.");

        if (any && (numberAudios == null || numberAudios.Count < 10))
            Debug.LogWarning("[QuizController19] numberAudios needs clips for 1-9 for the Sequence Quiz.");
    }

    // -------------------------------------------------------------------------
    // Input: Space key (BrailleMapping.OnSpace) -> adds a space immediately
    // -------------------------------------------------------------------------

    /// <summary>The Space key adds a space right away (no Enter needed).</summary>
    private void HandleSpace()
    {
        if (returningToMenu) return;

        // Sequences are continuous digits: never add a space.
        if ((state == QuizState.AwaitingTypedAnswer || state == QuizState.AwaitingSubmitConfirmation)
            && IsSequenceQuestion())
        {
            if (state == QuizState.AwaitingTypedAnswer) PlayCue(noSpaceAudio);
            return;
        }

        // Space while the submit question is open = keep typing.
        if (state == QuizState.AwaitingSubmitConfirmation)
            state = QuizState.AwaitingTypedAnswer;

        if (state != QuizState.AwaitingTypedAnswer) return;

        AddSpace();
    }

    private void AddSpace()
    {
        pendingCapital = false;

        if (typedAnswer.Length >= maxAnswerLength) return;

        // Ignore leading / double spaces.
        if (typedAnswer.Length == 0 || typedAnswer[typedAnswer.Length - 1] == ' ')
            return;

        typedAnswer.Append(' ');

        if (logDebug)
            Debug.Log($"[Typed] \"{typedAnswer}\"");

        if (speakLetterOnType && spaceAudio != null)
            RunFlow(PlayClipOnly(spaceAudio));
    }

    private IEnumerator PlayClipOnly(AudioClip clip)
    {
        yield return lessonController.PlayVoice(clip);
    }

    private void ClearTypedAnswer()
    {
        typedAnswer.Length = 0;
        pendingCapital = false;
        numberMode = false;
    }

    // -------------------------------------------------------------------------
    // Input: Enter with no dots (OnSubmit) -> ask / confirm submit
    // -------------------------------------------------------------------------

    /// <summary>
    /// BrailleMapping fires OnSubmit only when Enter is pressed with NO dots toggled
    /// (Enter with dots toggled types a letter instead).
    ///   - While typing: asks "Do you want to submit your answer?"
    ///   - While that question is open: Enter = Yes, submits the answer.
    /// </summary>
    private void HandleSubmit()
    {
        if (returningToMenu) return;

        switch (state)
        {
            case QuizState.AwaitingTypedAnswer:
                RequestSubmitConfirmation();
                return;

            case QuizState.AwaitingSubmitConfirmation:
                // Enter again = Yes.
                SubmitTypedAnswer();
                return;
        }
    }

    private void RequestSubmitConfirmation()
    {
        CancelRepeatTaps();

        if (typedAnswer.Length == 0)
        {
            // Nothing to submit: tell the learner, stay in typing mode.
            RunFlow(PlayClipOnly(emptyAnswerAudio));
            return;
        }

        // An incomplete or badly formed sequence cannot be submitted (and is not a mistake).
        if (IsSequenceQuestion()
            && !IsCompleteSequence(typedAnswer.ToString(), GetCurrentQuestionData().events.Count))
        {
            PlayCue(incompleteSequenceAudio);
            return;
        }

        // A capital indicator that was never followed by a letter is dropped.
        pendingCapital = false;

        state = QuizState.AwaitingSubmitConfirmation;

        if (logDebug)
            Debug.Log($"[Typed] Asking to submit \"{typedAnswer}\" - Enter = yes, Backspace/Back = no");

        RunFlow(AskSubmitConfirmation());
    }

    private IEnumerator AskSubmitConfirmation()
    {
        // The learner may answer while this is still playing.
        if (readAnswerBeforeConfirm)
        {
            yield return ReadTypedAnswer();
            yield return new WaitForSeconds(lessonController.DelayAfterVoice);
        }

        yield return lessonController.PlayVoice(confirmSubmitAudio);

        // Stays here until Enter (yes), Backspace / Back (no) or another letter.
    }

    private void CancelSubmitConfirmation()
    {
        state = QuizState.AwaitingTypedAnswer;

        if (logDebug)
            Debug.Log("[Typed] Submit cancelled - keep typing");

        RunFlow(PlayClipOnly(keepTypingAudio));
    }

    // -------------------------------------------------------------------------
    // Submitting / checking answers
    // -------------------------------------------------------------------------

    /// <summary>Shared by Multiple Choice, True/False and Typed answers.</summary>
    private void ResolveAnswer(bool isCorrect)
    {
        CancelRepeatTaps();

        if (isCorrect)
        {
            currentMistakeCount = 0;
            state = QuizState.CorrectFeedback;
            RunFlow(HandleCorrectAnswer(currentQuestionIndex));
        }
        else
        {
            currentMistakeCount++;
            AddMistake();
            state = QuizState.WrongFeedback;
            RunFlow(HandleWrongAnswer(currentQuestionIndex));
        }
    }

    private void SubmitTypedAnswer()
    {
        string typed = typedAnswer.ToString();

        if (string.IsNullOrWhiteSpace(typed))
        {
            state = QuizState.AwaitingTypedAnswer;
            RunFlow(PlayClipOnly(emptyAnswerAudio));
            return;
        }

        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        if (quiz == null) return;

        ActiveQuestionData data = GetActiveQuestionData(quiz, currentQuestionIndex);
        bool isCorrect;

        if (data.kind == QuestionKind.Sequence)
        {
            if (!IsCompleteSequence(typed, data.events.Count))
            {
                state = QuizState.AwaitingTypedAnswer;
                PlayCue(incompleteSequenceAudio);
                return;
            }

            isCorrect = typed == data.correctOrder;
        }
        else
        {
            isCorrect = IsTypedAnswerCorrect(typed, data.acceptedAnswers);
        }

        if (logDebug)
            Debug.Log($"[Typed] Submitted \"{typed}\" -> {(isCorrect ? "correct" : "wrong")}");

        ResolveAnswer(isCorrect);
    }

    private bool IsTypedAnswerCorrect(string typed, List<string> accepted)
    {
        if (accepted == null || accepted.Count == 0) return false;

        string normalizedTyped = NormalizeAnswer(typed);

        foreach (string answer in accepted)
        {
            if (string.IsNullOrWhiteSpace(answer)) continue;
            if (normalizedTyped == NormalizeAnswer(answer)) return true;
        }

        return false;
    }

    /// <summary>Keeps letters, digits and single spaces (so "Good Morning!" == "Good Morning").
    /// If requirePunctuation is ON, . ! ? are kept too and must match.
    /// Lower-cases everything unless requireCapitalLetters is on.</summary>
    private string NormalizeAnswer(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        StringBuilder sb = new StringBuilder(text.Length);
        bool lastWasSpace = true;   // also trims leading spaces

        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(requireCapitalLetters ? c : char.ToLowerInvariant(c));
                lastWasSpace = false;
            }
            else if (requirePunctuation && IsSupportedPunctuation(c))
            {
                // "Good morning !" is treated the same as "Good morning!"
                if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                    sb.Length--;

                sb.Append(c);
                lastWasSpace = false;
            }
            else if (char.IsWhiteSpace(c) && !lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
            // anything else is ignored
        }

        return sb.ToString().TrimEnd();
    }

    // -------------------------------------------------------------------------
    // Correct / Wrong / Support
    // -------------------------------------------------------------------------

    private IEnumerator HandleCorrectAnswer(int questionIndex)
    {
        SaveHighScoreIfNeeded();

        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        AudioClip clip = data.successAudio != null ? data.successAudio : genericCorrectAudio;

        yield return lessonController.PlayVoice(clip);
        yield return new WaitForSeconds(delayAfterCorrect);

        currentQuestionIndex++;

        if (currentQuestionIndex >= GetTotalQuestionCount(quiz))
            CompleteCurrentLesson();
        else
            RunFlow(AskQuestion(currentQuestionIndex));
    }

    private IEnumerator HandleWrongAnswer(int questionIndex)
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        ActiveQuestionData data = GetActiveQuestionData(quiz, questionIndex);

        // A wrong typed answer is cleared so the learner starts clean on the retry.
        ClearTypedAnswer();

        yield return lessonController.PlayVoice(genericTryAgainAudio);
        yield return new WaitForSeconds(lessonController.DelayAfterVoice);

        if (currentMistakeCount >= mistakesBeforeSupport)
        {
            AudioClip supportClip = data.supportAudio != null ? data.supportAudio : quiz.supportAudio;

            if (supportClip != null)
            {
                yield return lessonController.PlayVoice(supportClip);
                yield return new WaitForSeconds(lessonController.DelayAfterVoice);
            }

            if (resetMistakesAfterSupport)
                currentMistakeCount = 0;
        }

        // Lesson without a story: skip the prompt and ask the same question again.
        if (!IsStoryPromptEnabled())
        {
            RunFlow(AskQuestion(questionIndex));
            yield break;
        }

        // Ask whether to hear the story again, after EVERY wrong answer.
        state = QuizState.AwaitingRepeatConfirmation;
        yield return lessonController.PlayVoice(repeatStoryPromptAudio);

        // Stays here until the player presses Repeat or Next.
    }

    // -------------------------------------------------------------------------
    // Input: Repeat (R) / Next / Back / Backspace
    // -------------------------------------------------------------------------

    private void HandleRepeat()
    {
        if (returningToMenu) return;

        switch (state)
        {
            case QuizState.AwaitingEndDecision:
                // Player wants to play again: reset score, restart at lesson 0.
                StopFlow();
                lessonController.StopVoice();
                ResetQuizScore();
                state = QuizState.Inactive;
                lessonController.RestartFromFirstLesson();
                return;

            case QuizState.AwaitingTypedAnswer:
                // Sequence Quiz: every press repeats the question and the jumbled events.
                if (IsSequenceQuestion())
                {
                    RunFlow(RepeatSequenceQuestion());
                    return;
                }

                // 1 press = repeat the question, 2 presses = read the typed answer.
                RegisterRepeatTap();
                return;

            case QuizState.AwaitingSubmitConfirmation:
                // Sequence Quiz: R repeats the question and events. The submit question stays open.
                if (IsSequenceQuestion())
                {
                    RunFlow(RepeatSequenceQuestion());
                    return;
                }

                // R while the submit question is open: hear the answer + question again.
                RunFlow(AskSubmitConfirmation());
                return;

            case QuizState.AwaitingAnswer:
                // Multiple Choice / True-False: R repeats the question.
                RunFlow(RepeatCurrentQuestion());
                return;

            case QuizState.WrongFeedback:
            case QuizState.AwaitingRepeatConfirmation:
                // No story in this lesson: nothing to replay.
                if (!IsStoryPromptEnabled()) return;

                // After a wrong answer: replay the story only. Question index, score, and mistake count are untouched.
                state = QuizState.AwaitingRepeatConfirmation;
                RunFlow(RepeatStorySection());
                return;
        }
    }

    // ---- hold R to replay the typing instructions ------------------------------

    private void Update()
    {
        if (!enableHoldToReplayInstructions || returningToMenu) return;

        if (Input.GetKeyDown(instructionHoldKey))
        {
            repeatHoldStartTime = Time.unscaledTime;
            repeatHoldTriggered = false;
        }
        else if (Input.GetKeyUp(instructionHoldKey))
        {
            ResetHoldTracking();
        }
        else if (repeatHoldStartTime >= 0f
                 && !repeatHoldTriggered
                 && Input.GetKey(instructionHoldKey)
                 && Time.unscaledTime - repeatHoldStartTime >= instructionHoldSeconds)
        {
            repeatHoldTriggered = true;   // fire once per hold
            TryReplayTypingInstructions();
        }
    }

    private void ResetHoldTracking()
    {
        repeatHoldStartTime = -1f;
        repeatHoldTriggered = false;
    }

    private void TryReplayTypingInstructions()
    {
        // The Sequence Quiz never replays instructions with R.
        if (typingInstructionAudio == null || IsSequenceQuestion()) return;

        bool allowed =
            state == QuizState.AwaitingTypedAnswer ||
            state == QuizState.AwaitingSubmitConfirmation ||
            (allowInstructionsOnChoiceQuestions && state == QuizState.AwaitingAnswer);

        if (!allowed) return;

        // Drop any pending single/double-tap decision so it can't fire on top of the instructions.
        CancelRepeatTaps();

        if (logDebug)
            Debug.Log("[Quiz] R held - replaying typing instructions");

        // The state is left unchanged, so the learner stays in the same
        // question / confirmation and can keep answering while it plays.
        RunFlow(PlayClipOnly(typingInstructionAudio));
    }

    // ---- single vs. double press of R -----------------------------------------

    private void RegisterRepeatTap()
    {
        repeatTapCount++;

        if (repeatTapRoutine == null)
            repeatTapRoutine = StartCoroutine(ResolveRepeatTaps());
    }

    private IEnumerator ResolveRepeatTaps()
    {
        // Wait for a possible second press, then decide what the taps meant.
        yield return new WaitForSecondsRealtime(doublePressWindow);

        int taps = repeatTapCount;
        repeatTapCount = 0;
        repeatTapRoutine = null;

        if (state != QuizState.AwaitingTypedAnswer) yield break;

        if (taps >= 2)
            RunFlow(ReadTypedAnswer());
        else
            RunFlow(RepeatCurrentQuestion());
    }

    private void CancelRepeatTaps()
    {
        if (repeatTapRoutine != null)
        {
            StopCoroutine(repeatTapRoutine);
            repeatTapRoutine = null;
        }
        repeatTapCount = 0;
    }

    // ---- what R does ----------------------------------------------------------

    /// <summary>R once: repeats the question audio. Does not touch the typed answer,
    /// the score, or the mistake count.</summary>
    private IEnumerator RepeatCurrentQuestion()
    {
        LessonQuiz quiz = GetLessonQuiz(currentLessonIndex);
        if (quiz == null || currentQuestionIndex < 0 || currentQuestionIndex >= GetTotalQuestionCount(quiz))
            yield break;

        ActiveQuestionData data = GetActiveQuestionData(quiz, currentQuestionIndex);
        yield return lessonController.PlayVoice(data.questionAudio, data.questionTranscript);
    }

    /// <summary>Reads the currently typed answer letter by letter using recorded clips.
    /// Used by R twice and by the submit confirmation.</summary>
    private IEnumerator ReadTypedAnswer()
    {
        string snapshot = typedAnswer.ToString();

        if (string.IsNullOrEmpty(snapshot))
        {
            yield return lessonController.PlayVoice(emptyAnswerAudio);
            yield break;
        }

        if (logDebug)
            Debug.Log($"[Typed] Reading back \"{snapshot}\"");

        yield return lessonController.PlayVoice(yourAnswerIsAudio);
        yield return new WaitForSeconds(lessonController.DelayAfterVoice);

        foreach (char c in snapshot)
        {
            if (c == ' ')
            {
                yield return lessonController.PlayVoice(spaceAudio);
            }
            else if (IsSupportedPunctuation(c))
            {
                yield return lessonController.PlayVoice(GetPunctuationAudio(c));
            }
            else if (char.IsDigit(c))
            {
                yield return lessonController.PlayVoice(GetNumberAudio(c - '0'));
            }
            else
            {
                if (char.IsUpper(c))
                    yield return lessonController.PlayVoice(capitalAudio);

                yield return lessonController.PlayVoice(GetLetterAudio(c));
            }

            yield return new WaitForSeconds(letterReadDelay);
        }
    }

    private AudioClip GetLetterAudio(char letter)
    {
        int index = char.ToLowerInvariant(letter) - 'a';

        if (letterAudios == null || index < 0 || index >= letterAudios.Count)
            return null;

        return letterAudios[index];
    }

    private IEnumerator RepeatStorySection()
    {
        yield return lessonController.PlayStory(currentLessonIndex);
        yield return new WaitForSeconds(lessonController.DelayAfterVoice);

        yield return lessonController.PlayVoice(repeatQuestionConfirmAudio);

        // Stays here until the player presses Next.
    }

    // ---- Next / Back / Backspace ------------------------------------------------

    private void HandleNext()
    {
        if (returningToMenu) return;

        switch (state)
        {
            // NOTE: Next (Space) does nothing while typing. Spaces are added by HandleSpace,
            // and typed answers are submitted with Enter (no dots) -> Enter, see HandleSubmit.

            case QuizState.AwaitingRepeatConfirmation:
                RunFlow(AskQuestion(currentQuestionIndex));
                return;

            case QuizState.AwaitingEndDecision:
                FinishAndReturn();
                return;
        }
    }

    private void HandleBack()
    {
        if (returningToMenu) return;

        // Submit question open: Back = No.
        if (state == QuizState.AwaitingSubmitConfirmation)
        {
            CancelSubmitConfirmation();
            return;
        }

        // While typing, Back erases the last character.
        if (state == QuizState.AwaitingTypedAnswer)
        {
            EraseLastCharacter();
            return;
        }

        // Otherwise Back only works at the very end of the quiz (after the score is announced).
        if (state != QuizState.AwaitingEndDecision) return;

        returningToMenu = true;
        state = QuizState.Inactive;
        RunFlow(BackToMenuFlow());
    }

    /// <summary>Backspace: "No" to the submit question; otherwise erases a letter while typing.</summary>
    private void HandleDeleteOrNo()
    {
        if (returningToMenu) return;

        if (state == QuizState.AwaitingSubmitConfirmation)
        {
            CancelSubmitConfirmation();
            return;
        }

        if (state == QuizState.AwaitingTypedAnswer && backspaceErasesWhileTyping)
            EraseLastCharacter();
    }

    private void EraseLastCharacter()
    {
        // First cancel a capital indicator that has not been used yet.
        if (pendingCapital)
            pendingCapital = false;
        else if (typedAnswer.Length > 0)
            typedAnswer.Length--;
        else
            numberMode = false;   // nothing typed: cancel an unused number sign

        // Erasing the last digit also ends number input, so # is needed again.
        if (typedAnswer.Length == 0)
            numberMode = false;

        if (logDebug)
            Debug.Log($"[Typed] Erased -> \"{typedAnswer}\"");

        RunFlow(PlayClipOnly(eraseAudio));
    }

    // -------------------------------------------------------------------------
    // Final results
    // -------------------------------------------------------------------------

    private IEnumerator FinalizeQuiz()
    {
        state = QuizState.Inactive;
        returningToMenu = false;

        SaveHighScoreIfNeeded();

        if (logDebug)
            Debug.Log($"[Quiz] Your score is {totalScore}, while your highest score is {highScore}.");

        yield return lessonController.PlayVoice(genericCompletedAudio);
        yield return PlayFinalScoreAudio();
        yield return new WaitForSeconds(lessonController.DelayAfterVoice);

        // After the high score: ask whether to play again. The player can answer
        // while this prompt is still playing.
        state = QuizState.AwaitingEndDecision;
        yield return lessonController.PlayVoice(repeatQuestionAudio);

        // Stays here until the player presses Repeat (play again), Next (finish) or Back (menu).
    }

    private IEnumerator PlayFinalScoreAudio()
    {
        AudioClip[] sequence =
        {
            yourScoreIsAudio,
            GetNumberAudio(totalScore),
            whileYourHighestScoreIsAudio,
            GetNumberAudio(highScore)
        };

        foreach (AudioClip clip in sequence)
        {
            if (clip != null)
                yield return lessonController.PlayVoice(clip);
        }
    }

    private AudioClip GetNumberAudio(int number)
    {
        if (numberAudios == null || numberAudios.Count == 0) return null;
        if (number < 0 || number >= numberAudios.Count) return null;
        return numberAudios[number];
    }

    private void FinishAndReturn()
    {
        returningToMenu = true;
        state = QuizState.Inactive;
        StopFlow();
        lessonController.StopVoice();

        ReturnToMenu();
    }

    private IEnumerator BackToMenuFlow()
    {
        // RunFlow already stopped the repeat-question audio before this started.
        if (backToMenuAudio != null)
            yield return lessonController.PlayVoice(backToMenuAudio);

        ReturnToMenu();
    }

    private void ReturnToMenu()
    {
        SaveHighScoreIfNeeded();

        if (resultReporter != null)
        {
            resultReporter.ReportScoreAndReturn(totalScore);   // saves score + returns to GameMenu
        }
        else
        {
            Debug.LogWarning("[QuizController19] No QuizResultReporter assigned - loading menu directly.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuSceneName);
        }
    }
}